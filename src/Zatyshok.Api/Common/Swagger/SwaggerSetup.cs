using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Errors;
using Zatyshok.Api.Common.Validation;
using Zatyshok.Infrastructure;

namespace Zatyshok.Api.Common.Swagger;

/// <summary>Swagger (OpenAPI) document of the API, built from the XML comments of controllers and DTOs (NFR-21).</summary>
public static class SwaggerSetup
{
    /// <summary>Registers the Swagger generator.</summary>
    public static IServiceCollection AddZatyshokSwagger(this IServiceCollection services)
        => services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "Затишок API",
                Version = ReleaseInfo.Version,
                Description = "REST API системи мережі готелів «Затишок». Вхід — POST /api/v1/auth/login; "
                    + "отриманий accessToken вставте через кнопку Authorize. Помилки повертаються у форматі "
                    + "ProblemDetails українською: 400 — некоректний запит, 401 — потрібно увійти, 403 — роль "
                    + "без доступу або готель поза областю видимості, 404 — запис не знайдено, 409 — конфлікт "
                    + "зі станом даних.",
            });

            // The Authorize button: the access token of POST /api/v1/auth/login goes into the Authorization header.
            options.AddSecurityDefinition(AllowedRolesOperationFilter.SchemeId, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "Токен доступу (accessToken) з відповіді POST /api/v1/auth/login, без слова Bearer.",
            });

            // <summary>, <remarks>, <response> and <example> of the controllers and DTOs. The file is
            // produced by GenerateDocumentationFile in Zatyshok.Api.csproj.
            var xmlFile = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
            options.IncludeXmlComments(xmlFile, includeControllerXmlComments: true);

            // Query parameters as the client writes them (?hotelId=…), not as C# properties (HotelId).
            options.DescribeAllParametersInCamelCase();

            // Non-nullable reference properties (string Name) are shown as not nullable.
            options.SupportNonNullableReferenceTypes();

            // A property of an enum or DTO type refers to its schema through allOf, so that a nullable one
            // (DocumentType? DocumentType) keeps "nullable": true, which a bare $ref cannot carry.
            options.UseAllOfToExtendReferenceSchemas();

            options.SchemaFilter<ResponseFieldsRequiredSchemaFilter>();

            options.OperationFilter<AllowedRolesOperationFilter>();
            options.OperationFilter<MediaTypesOperationFilter>();

            // After MediaTypesOperationFilter: that filter replaces the media types of a response and
            // would drop an example added before it.
            options.OperationFilter<ProblemExamplesOperationFilter>();
        });
}

/// <summary>
/// Marks every field of a response as required: the API writes all fields, null ones included, so a client generated
/// from the document (the staff workplace in web/staff) gets <c>id: string</c>, not <c>id?: string</c>. A field that
/// can be null stays nullable. Requests keep the default: a field without a value may be left out.
/// </summary>
public sealed class ResponseFieldsRequiredSchemaFilter : ISchemaFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        // BookingResponse, PagedResponse`1 and the like; enums and requests are left as they are.
        var name = context.Type.Name.Split('`')[0];
        if (!name.EndsWith("Response", StringComparison.Ordinal) || schema.Properties.Count == 0)
        {
            return;
        }

        schema.Required = new SortedSet<string>(schema.Properties.Keys, StringComparer.Ordinal);
    }
}

/// <summary>
/// Gives every error response an example in the format the API returns: the
/// Ukrainian title of the status code, the detail and the correlation id. Without it Swagger shows
/// "string" in every field. The detail of the example repeats the description of the response, while
/// a real response names the exact reason; type and traceId, which ASP.NET Core adds itself, are left out.
/// </summary>
public sealed class ProblemExamplesOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        foreach (var (statusCode, response) in operation.Responses)
        {
            if (statusCode.StartsWith('2') || !int.TryParse(statusCode, out var status) || response.Content.Count == 0)
            {
                continue;
            }

            var example = new OpenApiObject
            {
                ["title"] = new OpenApiString(ProblemDetailsSetup.TitleOf(status) ?? response.Description),
                ["status"] = new OpenApiInteger(status),
            };
            if (status == StatusCodes.Status400BadRequest)
            {
                // A 400 lists the errors by field; the example names one field of this request.
                example["detail"] = new OpenApiString(ValidationProblems.Detail);
                example["errors"] = new OpenApiObject
                {
                    [FirstField(operation, context)] = new OpenApiArray { new OpenApiString("Некоректне значення.") },
                };
            }
            else
            {
                example["detail"] = new OpenApiString(response.Description.ReplaceLineEndings(" "));
            }

            example["correlationId"] = new OpenApiString("3ab598cb-5b99-4c5c-80cc-1344700e7472");
            foreach (var mediaType in response.Content.Values)
            {
                mediaType.Example = example;
            }
        }
    }

    // The first query parameter (?hotelId=…), otherwise the first field of the request body.
    private static string FirstField(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Parameters.FirstOrDefault(p => p.In == ParameterLocation.Query) is { } parameter)
        {
            return parameter.Name;
        }

        var schema = operation.RequestBody?.Content.Values.FirstOrDefault()?.Schema;
        if (schema?.Reference is { } reference
            && context.SchemaRepository.Schemas.TryGetValue(reference.Id, out var body)
            && body.Properties.Count > 0)
        {
            return body.Properties.Keys.First();
        }

        return "id";
    }
}

/// <summary>
/// Leaves in the document the media types the API actually uses: application/json for request bodies
/// and data, application/problem+json for errors. Without it Swagger lists every type the formatters
/// know (text/plain, text/json, application/*+json). The controllers do not use [Produces] for this:
/// [Produces("application/json")] would also rewrite the type of a 400 ProblemDetails returned by a
/// filter to application/json.
/// </summary>
public sealed class MediaTypesOperationFilter : IOperationFilter
{
    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.RequestBody is { } body)
        {
            KeepOne(body.Content, "application/json");
        }

        foreach (var (statusCode, response) in operation.Responses)
        {
            KeepOne(response.Content, statusCode.StartsWith('2') ? "application/json" : "application/problem+json");
        }
    }

    private static void KeepOne(IDictionary<string, OpenApiMediaType> content, string mediaType)
    {
        if (content.Count == 0)
        {
            return;
        }

        // All the types share one schema, with the examples of the XML comments in it.
        var schema = content.Values.First().Schema;
        content.Clear();
        content[mediaType] = new OpenApiMediaType { Schema = schema };
    }
}

/// <summary>
/// Adds the roles of <see cref="AllowedRolesAttribute"/> to the description of an endpoint and, for an endpoint that
/// needs sign-in, the bearer token requirement and the answers 401 and 403 of <see cref="AllowedRolesFilter"/>.
/// </summary>
public sealed class AllowedRolesOperationFilter : IOperationFilter
{
    /// <summary>Id of the bearer scheme in the document.</summary>
    public const string SchemeId = "Bearer";

    /// <inheritdoc />
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var attribute = context.MethodInfo.GetCustomAttribute<AllowedRolesAttribute>()
            ?? context.MethodInfo.DeclaringType?.GetCustomAttribute<AllowedRolesAttribute>();
        if (attribute is null)
        {
            return;
        }

        var names = string.Join(", ", attribute.Codes.Select(code => Roles.Names.GetValueOrDefault(code, code)));
        var line = $"**Ролі:** {names}.";
        operation.Description = string.IsNullOrEmpty(operation.Description) ? line : $"{operation.Description}\n\n{line}";

        if (attribute.Codes.Contains(Roles.Anonymous))
        {
            return;
        }

        operation.Security.Add(new OpenApiSecurityRequirement
        {
            [new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = SchemeId } }] = [],
        });

        var problem = context.SchemaGenerator.GenerateSchema(typeof(ProblemDetails), context.SchemaRepository);
        AddIfMissing(operation, StatusCodes.Status401Unauthorized, "Потрібно увійти: немає чинного токена доступу.", problem);
        AddIfMissing(operation, StatusCodes.Status403Forbidden, "Роль користувача не має доступу до цієї дії.", problem);
    }

    private static void AddIfMissing(OpenApiOperation operation, int status, string description, OpenApiSchema schema)
    {
        var key = status.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (!operation.Responses.ContainsKey(key))
        {
            operation.Responses[key] = new OpenApiResponse
            {
                Description = description,
                Content = { ["application/problem+json"] = new OpenApiMediaType { Schema = schema } },
            };
        }
    }
}
