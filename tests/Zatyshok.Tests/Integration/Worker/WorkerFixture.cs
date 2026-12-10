using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Zatyshok.Infrastructure;
using Zatyshok.Infrastructure.Modules.Notifications.Sending;

namespace Zatyshok.Tests.Integration.Worker;

/// <summary>
/// The services of the Worker (Program of Zatyshok.Worker registers the same infrastructure) on a temporary
/// database with migrations, without the Development seed. Letters go to <see cref="Sender"/> instead of a mail
/// server. <see cref="BuildServices"/> makes another set with other settings on the same database.
/// </summary>
public sealed class WorkerFixture : PostgresDatabaseFixture
{
    public FakeLetterSender Sender { get; } = new();

    public ServiceProvider Services { get; private set; } = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        Services = BuildServices();
    }

    /// <param name="clock">Replaces the clock, e.g. to run the jobs a few days later.</param>
    /// <param name="configure">Further changes of the services, e.g. a test job.</param>
    public ServiceProvider BuildServices(
        IDictionary<string, string?>? settings = null,
        TimeProvider? clock = null,
        Action<IServiceCollection>? configure = null)
    {
        var values = new Dictionary<string, string?> { ["ConnectionStrings:Default"] = ConnectionString };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            values[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddZatyshokInfrastructure(configuration);
        services.Replace(ServiceDescriptor.Scoped<ILetterSender>(_ => Sender));
        if (clock is not null)
        {
            services.Replace(ServiceDescriptor.Singleton(clock));
        }

        configure?.Invoke(services);

        // As the host of the Worker in Development: every registered service must be resolvable.
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>Runs <paramref name="action"/> in a scope of its own, as the Worker runs each pass.</summary>
    public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> action, ServiceProvider? services = null)
    {
        await using var scope = (services ?? Services).CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }

    public override async Task DisposeAsync()
    {
        await Services.DisposeAsync();
        await base.DisposeAsync();
    }
}

/// <summary>The real clock moved by <paramref name="shift"/>: «today» of every hotel moves with it.</summary>
public sealed class ShiftedClock(TimeSpan shift) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
}

/// <summary>Records the letters instead of sending them; fails for the recipients in <see cref="FailFor"/>.</summary>
public sealed class FakeLetterSender : ILetterSender
{
    private readonly ConcurrentQueue<OutgoingLetter> _attempts = new();

    public ConcurrentDictionary<string, bool> FailFor { get; } = new();

    /// <summary>Time a send takes, for the tests of two Workers at once.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    public IReadOnlyList<OutgoingLetter> Attempts => _attempts.ToArray();

    public async Task SendAsync(OutgoingLetter letter, CancellationToken cancellationToken)
    {
        _attempts.Enqueue(letter);
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (FailFor.ContainsKey(letter.Recipient))
        {
            throw new IOException("Поштовий сервер недоступний.");
        }
    }

    public void Reset()
    {
        _attempts.Clear();
        FailFor.Clear();
        Delay = TimeSpan.Zero;
    }
}
