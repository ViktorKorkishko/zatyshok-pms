using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Identity.Contracts;

namespace Zatyshok.Api.Common.Authorization;

/// <summary>Sign-in of the API (9.5, NFR-07, NFR-08): JWT bearer tokens, the user and the hotel scope of a request.</summary>
public static class AuthenticationSetup
{
    /// <summary>Registers the JWT bearer scheme with the settings of section «Jwt», the current user and the hotel scope.</summary>
    public static IServiceCollection AddZatyshokAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtSettings>()
            .Bind(configuration.GetSection(JwtSettings.Section))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtSettings>>((options, jwt) =>
            {
                // Keep the short claim names of the token (sub, role) instead of the long .NET ones.
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Issuer,
                    ValidAudience = jwt.Value.Audience,
                    IssuerSigningKey = AccessTokens.Key(jwt.Value),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = ZatyshokClaims.UserId,
                    RoleClaimType = ZatyshokClaims.Role,
                    ClockSkew = TimeSpan.FromSeconds(30),
                };

                // A signed token is not enough: its session must still go on, so that logout, blocking and a new
                // password take effect at once, not after the 15 minutes of the token (FR-03, NFR-07).
                options.Events = new JwtBearerEvents { OnTokenValidated = EnsureSessionIsActiveAsync };
            });

        services.AddHttpContextAccessor();
        services.AddSingleton<AccessTokens>();
        services.AddScoped<ICurrentUser, ClaimsCurrentUser>();
        services.AddScoped<IHotelScope, ClaimsHotelScope>();
        return services;
    }

    private static async Task EnsureSessionIsActiveAsync(TokenValidatedContext context)
    {
        var sessionClaim = context.Principal?.FindFirst(ZatyshokClaims.SessionId)?.Value;
        var sessions = context.HttpContext.RequestServices.GetRequiredService<ISessionCheck>();
        if (!Guid.TryParse(sessionClaim, out var sessionId)
            || !await sessions.IsActiveAsync(sessionId, context.HttpContext.RequestAborted))
        {
            context.Fail("The session of the access token has ended.");
        }
    }
}
