using Zatyshok.Infrastructure;
using Zatyshok.Worker;

// The background process of 9.3: the same module code as the API, without HTTP. It sends the letters of the
// outbox (FR-39) and runs the scheduled jobs; several Workers may run at once (10.4, decision 2).
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddZatyshokInfrastructure(builder.Configuration);
builder.Services.AddHostedService<OutboxWorker>();
builder.Services.AddHostedService<ScheduledJobsWorker>();

var host = builder.Build();

host.Services.GetRequiredService<ILogger<Program>>()
    .LogInformation("Zatyshok Worker {Version}, environment {Environment}", ReleaseInfo.Version, builder.Environment.EnvironmentName);

host.Run();
