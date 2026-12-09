using System.Net;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Api.Modules.Guests;
using Zatyshok.Domain.Modules.Guests;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>/api/v1/guests (FR-23, FR-24, UC-05 step 2, UC-09): profiles created by an operator and the guest search.</summary>
[Trait("Category", "Integration")]
public class GuestsApiTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    private const string Url = "/api/v1/guests";

    [Fact]
    public async Task CreatedProfileHasNormalizedContactsAndNoAccount()
    {
        var lastName = UniqueLastName();

        var response = await api.Client.PostJsonAsync(Url, new
        {
            lastName = $" {lastName} ",
            firstName = "Марія",
            phone = "+380 (67) 765-43-21",
            email = " Maria.Boiko@Example.com ",
            citizenship = "ua",
            documentType = "IdCard",
            documentNumber = "004512345",
        });

        var guest = await response.ReadAsync<GuestResponse>(HttpStatusCode.Created);
        Assert.Equal($"{Url}/{guest.Id}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(lastName, guest.LastName);
        Assert.Equal($"{lastName} Марія", guest.FullName);
        Assert.Equal("+380677654321", guest.Phone);
        Assert.Equal("maria.boiko@example.com", guest.Email);
        Assert.Equal("UA", guest.Citizenship);
        Assert.Equal(DocumentType.IdCard, guest.DocumentType);
        Assert.True(guest.HasDocument);
        Assert.False(guest.HasAccount);

        var read = await (await api.Client.GetAsync($"{Url}/{guest.Id}")).ReadAsync<GuestResponse>();
        Assert.Equal(guest.Phone, read.Phone);
    }

    [Fact]
    public async Task ProfileNeedsANameAndAPhoneOrEmail()
    {
        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Url, new { lastName = "", firstName = "Марія" }), HttpStatusCode.BadRequest);

        Assert.Equal("Вкажіть прізвище гостя.", Assert.Single(problem.Errors!["lastName"]));
        Assert.Equal("Вкажіть телефон або електронну пошту гостя.", Assert.Single(problem.Errors!["phone"]));
    }

    [Theory]
    [InlineData("phone", "12-34", "Телефон — від 7 до 15 цифр, можна з «+» на початку, наприклад +380671234567.")]
    [InlineData("email", "not-an-email", "Вкажіть коректну електронну пошту.")]
    [InlineData("citizenship", "UKR", "Громадянство — дволітерний код країни ISO 3166-1, наприклад UA.")]
    [InlineData("birthDate", "2999-01-01", "Дата народження має бути раніше за сьогодні.")]
    public async Task WrongFormatGivesValidationProblem(string field, string value, string message)
    {
        var body = new Dictionary<string, object?>
        {
            ["lastName"] = "Бойко",
            ["firstName"] = "Марія",
            ["phone"] = "+380677654321",
            [field] = value,
        };

        var problem = await Problem.ReadAsync(await api.Client.PostJsonAsync(Url, body), HttpStatusCode.BadRequest);

        Assert.Equal(message, Assert.Single(problem.Errors![field]));
    }

    [Fact]
    public async Task DocumentTypeAndNumberComeTogether()
    {
        var problem = await Problem.ReadAsync(
            await api.Client.PostJsonAsync(Url, new { lastName = "Бойко", firstName = "Марія", phone = "+380677654321", documentNumber = "004512345" }),
            HttpStatusCode.BadRequest);

        Assert.Equal("Вкажіть тип документа разом з його номером.", Assert.Single(problem.Errors!["documentType"]));
    }

    [Fact]
    public async Task SearchFindsByLastNamePrefixIgnoringCase()
    {
        var lastName = UniqueLastName();
        var first = await CreateAsync(lastName, "Марія");
        var second = await CreateAsync(lastName + "ко", "Андрій");

        var page = await (await api.Client.GetAsync($"{Url}?lastName={lastName.ToLowerInvariant()}")).ReadAsync<PagedResponse<GuestResponse>>();

        Assert.Equal([first.Id, second.Id], page.Items.Select(g => g.Id));
    }

    [Fact]
    public async Task SearchFindsByPhoneInAnyNotationAndByEmailIgnoringCase()
    {
        var guest = await CreateAsync(UniqueLastName(), "Марія", phone: $"+38050{Random.Shared.Next(1_000_000, 9_999_999)}", email: $"{Guid.NewGuid():N}@example.com");
        var phone = $"{guest.Phone![..3]} ({guest.Phone[3..6]}) {guest.Phone[6..9]}-{guest.Phone[9..]}";

        var byPhone = await (await api.Client.GetAsync($"{Url}?phone={Uri.EscapeDataString(phone)}")).ReadAsync<PagedResponse<GuestResponse>>();
        var byEmail = await (await api.Client.GetAsync($"{Url}?email={guest.Email!.ToUpperInvariant()}")).ReadAsync<PagedResponse<GuestResponse>>();

        Assert.Equal(guest.Id, Assert.Single(byPhone.Items).Id);
        Assert.Equal(guest.Id, Assert.Single(byEmail.Items).Id);
    }

    [Fact]
    public async Task SearchFindsTheSeededGuestByDocumentNumber()
    {
        var page = await (await api.Client.GetAsync($"{Url}?documentNumber=МК123456")).ReadAsync<PagedResponse<GuestResponse>>();

        var guest = Assert.Single(page.Items);
        Assert.Equal("Коваленко Олена Миколаївна", guest.FullName);
    }

    [Fact]
    public async Task UpdateReplacesAllFields()
    {
        var guest = await CreateAsync(UniqueLastName(), "Марія", preferences: "Тихий номер");

        var updated = await (await api.Client.PutJsonAsync($"{Url}/{guest.Id}", new
        {
            lastName = guest.LastName,
            firstName = "Марія",
            middleName = "Андріївна",
            email = "maria@example.com",
        })).ReadAsync<GuestResponse>();

        Assert.Equal("Андріївна", updated.MiddleName);
        Assert.Null(updated.Phone);
        Assert.Null(updated.Preferences);
        Assert.NotNull(updated.UpdatedAtUtc);
    }

    [Fact]
    public async Task AnonymizedProfileIsNotFoundAndNotChanged()
    {
        var guest = await CreateAsync(UniqueLastName(), "Марія");
        await using (var db = api.CreateDbContext())
        {
            var row = await db.Guests.FindAsync(guest.Id);
            row!.AnonymizedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }

        var found = await (await api.Client.GetAsync($"{Url}?lastName={guest.LastName}")).ReadAsync<PagedResponse<GuestResponse>>();
        var problem = await Problem.ReadAsync(
            await api.Client.PutJsonAsync($"{Url}/{guest.Id}", new { lastName = "Інше", firstName = "Ім'я", phone = "+380671111111" }),
            HttpStatusCode.Conflict);

        Assert.Empty(found.Items);
        Assert.Equal("Профіль гостя знеособлено: його дані не змінюються.", problem.Detail);
    }

    [Fact]
    public async Task UnknownGuestGives404()
    {
        var problem = await Problem.ReadAsync(await api.Client.GetAsync($"{Url}/{Guid.NewGuid()}"), HttpStatusCode.NotFound);

        Assert.Equal("Профіль гостя не знайдено.", problem.Detail);
    }

    [Fact]
    public async Task OnlyTheReceptionAndTheManagerSeeAndSetDocuments()
    {
        var guest = await (await api.Client.PostJsonAsync(Url, new
        {
            lastName = UniqueLastName(), firstName = "Олег", phone = "+380671112233", documentType = "Passport", documentNumber = "КВ123456",
        })).ReadAsync<GuestResponse>(HttpStatusCode.Created);
        var agent = await api.SignInAsync("reservations@zatyshok.ua");
        var receptionist = await api.SignInAsync("receptionist@zatyshok.ua");

        var seenByAgent = await (await agent.GetAsync($"{Url}/{guest.Id}")).ReadAsync<GuestResponse>();
        var seenByReception = await (await receptionist.GetAsync($"{Url}/{guest.Id}")).ReadAsync<GuestResponse>();
        Assert.Equal((null, null, true), (seenByAgent.DocumentType, seenByAgent.DocumentNumber, seenByAgent.HasDocument));
        Assert.Equal("КВ123456", seenByReception.DocumentNumber);

        // The agent may not search by a document or set one; a change by the agent keeps the document (NFR-09).
        var search = await Problem.ReadAsync(await agent.GetAsync($"{Url}?documentNumber=КВ123456"), HttpStatusCode.Forbidden);
        Assert.Equal("Документні дані гостя доступні лише оператору рецепції і менеджеру готелю (NFR-09).", search.Detail);
        await Problem.ReadAsync(
            await agent.PutJsonAsync($"{Url}/{guest.Id}", new { lastName = guest.LastName, firstName = "Олег", phone = "+380671112233", documentType = "IdCard", documentNumber = "001" }),
            HttpStatusCode.Forbidden);
        await (await agent.PutJsonAsync($"{Url}/{guest.Id}", new { lastName = guest.LastName, firstName = "Олексій", phone = "+380671112233" }))
            .ReadAsync<GuestResponse>();

        var after = await (await receptionist.GetAsync($"{Url}/{guest.Id}")).ReadAsync<GuestResponse>();
        Assert.Equal(("Олексій", DocumentType.Passport, "КВ123456"), (after.FirstName, after.DocumentType, after.DocumentNumber));
    }

    private async Task<GuestResponse> CreateAsync(string lastName, string firstName, string? phone = "+380671234567", string? email = null, string? preferences = null)
        => await (await api.Client.PostJsonAsync(Url, new { lastName, firstName, phone, email, preferences }))
            .ReadAsync<GuestResponse>(HttpStatusCode.Created);

    // Tests of the class share the database: a last name of its own keeps the searches apart.
    private static string UniqueLastName() => "Тест" + string.Concat(Guid.NewGuid().ToString("N")[..6].Select(c => (char)('а' + c % 26)));
}
