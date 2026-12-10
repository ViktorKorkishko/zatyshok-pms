using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Zatyshok.Api.Common.Errors;
using Zatyshok.Infrastructure;

namespace Zatyshok.Tests.Integration.Api;

/// <summary>What every request goes through: health check, ProblemDetails for errors, correlation id.</summary>
[Trait("Category", "Integration")]
public class ApiPipelineTests(ApiFixture api) : IClassFixture<ApiFixture>
{
    [Fact]
    public async Task HealthIsHealthyWithTheTestDatabase()
    {
        var response = await api.Client.GetAsync("/health");

        await response.AssertStatusAsync(HttpStatusCode.OK);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnknownPathGivesProblemDetailsInUkrainian()
    {
        var response = await api.Client.GetAsync("/api/v1/no-such-resource");

        var problem = await Problem.ReadAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Не знайдено", problem.Title);
    }

    [Fact]
    public async Task CorrelationIdOfTheClientIsReturnedInTheHeaderAndInTheError()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/no-such-resource");
        request.Headers.Add("X-Correlation-Id", "test-42");

        var response = await api.Client.SendAsync(request);

        Assert.Equal("test-42", Assert.Single(response.Headers.GetValues("X-Correlation-Id")));
        Assert.Equal("test-42", (await Problem.ReadAsync(response, HttpStatusCode.NotFound)).CorrelationId);
    }

    [Fact]
    public async Task RequestWithoutCorrelationIdGetsANewOne()
    {
        var first = await api.Client.GetAsync("/health");
        var second = await api.Client.GetAsync("/health");

        var firstId = Assert.Single(first.Headers.GetValues("X-Correlation-Id"));
        Assert.True(Guid.TryParse(firstId, out _));
        Assert.NotEqual(firstId, Assert.Single(second.Headers.GetValues("X-Correlation-Id")));
    }

    [Fact]
    public async Task SwaggerDocumentCarriesTheVersionOfTheRelease()
    {
        var response = await api.Client.GetAsync("/swagger/v1/swagger.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var version = document.RootElement.GetProperty("info").GetProperty("version").GetString();

        Assert.Equal(ReleaseInfo.Version, version);
        Assert.Matches(@"^\d+\.\d+\.\d+$", version);
    }

    [Fact]
    public async Task SwaggerDescribesEveryEndpointWithItsRolesMediaTypesAndExamples()
    {
        var response = await api.Client.GetAsync("/swagger/v1/swagger.json");
        await response.AssertStatusAsync(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Name: $"{operation.Name.ToUpperInvariant()} {path.Name}", operation.Value)))
            .ToList();

        // Every action of every controller is in the document.
        var actions = typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods())
            .Count(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), inherit: true).Length > 0);
        Assert.Equal(actions, operations.Count);
        Assert.Contains(operations, o => o.Name == "POST /api/v1/maintenance-issues/{id}/resolve");
        Assert.Equal("bearer", document.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer").GetProperty("scheme").GetString());
        foreach (var (name, operation) in operations)
        {
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()), $"{name}: no summary");
            var description = operation.GetProperty("description").GetString()!;
            Assert.Contains("**Ролі:**", description);

            // An endpoint that needs sign-in asks for the bearer token and describes 401 and 403 (AllowedRolesFilter).
            var isPublic = description.Contains("**Ролі:** усі, без входу.");
            Assert.Equal(!isPublic, operation.TryGetProperty("security", out _));
            Assert.True(isPublic || operation.GetProperty("responses").TryGetProperty("401", out _), $"{name}: no 401");

            // "Try it out" starts with the id of a seeded record, except for DELETE, which would remove it.
            if (operation.TryGetProperty("parameters", out var parameters)
                && parameters.EnumerateArray().FirstOrDefault(p => p.GetProperty("in").GetString() == "path") is { ValueKind: JsonValueKind.Object } id)
            {
                var hasExample = id.TryGetProperty("example", out _);
                Assert.True(hasExample != name.StartsWith("DELETE"), $"{name}: example of the id is {(hasExample ? "present" : "missing")}");
            }

            foreach (var (code, content) in operation.GetProperty("responses").EnumerateObject()
                         .Where(r => r.Value.TryGetProperty("content", out _))
                         .Select(r => (r.Name, r.Value.GetProperty("content"))))
            {
                var expected = code.StartsWith('2') ? "application/json" : "application/problem+json";
                Assert.Equal([expected], content.EnumerateObject().Select(c => c.Name));

                // An error has an example of the real ProblemDetails, with the Ukrainian title of its code.
                if (!code.StartsWith('2'))
                {
                    Assert.True(content.GetProperty(expected).TryGetProperty("example", out var example), $"{name} {code}: no example");
                    Assert.Equal(ProblemDetailsSetup.TitleOf(int.Parse(code)), example.GetProperty("title").GetString());
                    Assert.Equal(int.Parse(code), example.GetProperty("status").GetInt32());
                    Assert.False(string.IsNullOrWhiteSpace(example.GetProperty("detail").GetString()), $"{name} {code}: no detail");
                }
            }
        }
    }

    [Fact]
    public async Task SwaggerMarksEveryFieldOfAResponseAsRequiredAndKeepsNullableOnes()
    {
        var response = await api.Client.GetAsync("/swagger/v1/swagger.json");
        await response.AssertStatusAsync(HttpStatusCode.OK);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        // The API writes every field of a response, so the client generated from the document may rely on them.
        var responses = schemas.EnumerateObject().Where(s => s.Name.EndsWith("Response", StringComparison.Ordinal)).ToList();
        Assert.Contains(responses, s => s.Name == "BookingResponse");
        Assert.Contains(responses, s => s.Name == "BookingSummaryResponsePagedResponse");
        foreach (var schema in responses)
        {
            var properties = schema.Value.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal);
            var required = schema.Value.GetProperty("required").EnumerateArray().Select(r => r.GetString()!).Order(StringComparer.Ordinal);
            Assert.Equal(properties, required);
        }

        var booking = schemas.GetProperty("BookingResponse").GetProperty("properties");
        Assert.False(booking.GetProperty("id").TryGetProperty("nullable", out _));
        Assert.True(booking.GetProperty("roomId").GetProperty("nullable").GetBoolean());

        // A nullable enum or DTO keeps null: a guest may have no document yet, an arrival no invoice.
        Assert.True(schemas.GetProperty("GuestResponse").GetProperty("properties").GetProperty("documentType").GetProperty("nullable").GetBoolean());
        Assert.True(schemas.GetProperty("StayResponse").GetProperty("properties").GetProperty("invoice").GetProperty("nullable").GetBoolean());

        // A request keeps optional fields: CheckOutRequest works without a body.
        Assert.False(schemas.GetProperty("CheckOutRequest").TryGetProperty("required", out _));
    }

    [Theory]
    [InlineData("contains spaces")]
    [InlineData("a-very-long-correlation-id-that-is-longer-than-sixty-four-characters-in-total")]
    public async Task UnsafeCorrelationIdIsReplaced(string unsafeId)
    {
        // The id goes into logs and the audit log, so text of any kind is not taken from the client.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health");
        request.Headers.TryAddWithoutValidation("X-Correlation-Id", unsafeId);

        var response = await api.Client.SendAsync(request);

        var returned = Assert.Single(response.Headers.GetValues("X-Correlation-Id"));
        Assert.NotEqual(unsafeId, returned);
        Assert.True(Guid.TryParse(returned, out _));
    }
}
