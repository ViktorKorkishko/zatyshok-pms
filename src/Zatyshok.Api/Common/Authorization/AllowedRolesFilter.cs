using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Zatyshok.Api.Common.Errors;

namespace Zatyshok.Api.Common.Authorization;

/// <summary>
/// The role check of every request (FR-02, NFR-08), by the <see cref="AllowedRolesAttribute"/> of the action: an
/// endpoint for <see cref="Roles.Anonymous"/> is open, any other needs a valid access token (401) of one of the
/// listed roles (403). A token of a temporary password opens only actions marked
/// <see cref="AllowedWithTemporaryPasswordAttribute"/> (UC-10). The hotel scope is checked by the services.
/// </summary>
public sealed class AllowedRolesFilter : IAsyncAuthorizationFilter
{
    /// <inheritdoc />
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var metadata = context.ActionDescriptor.EndpointMetadata;
        var allowed = metadata.OfType<AllowedRolesAttribute>().LastOrDefault();

        // Every endpoint has the mark (an architecture test checks it); without one nobody gets in.
        if (allowed is null)
        {
            context.Result = ProblemDetailsSetup.Result(context.HttpContext, StatusCodes.Status403Forbidden, "Доступ до цієї дії не налаштовано.");
            return Task.CompletedTask;
        }

        if (allowed.Codes.Contains(Roles.Anonymous))
        {
            return Task.CompletedTask;
        }

        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            context.Result = new ChallengeResult();
            return Task.CompletedTask;
        }

        if (user.HasClaim(ZatyshokClaims.MustChangePassword, "true")
            && !metadata.OfType<AllowedWithTemporaryPasswordAttribute>().Any())
        {
            context.Result = ProblemDetailsSetup.Result(
                context.HttpContext, StatusCodes.Status403Forbidden, "Спершу змініть тимчасовий пароль.");
            return Task.CompletedTask;
        }

        if (!allowed.Codes.Any(user.IsInRole))
        {
            context.Result = ProblemDetailsSetup.Result(
                context.HttpContext, StatusCodes.Status403Forbidden, "Ваша роль не має доступу до цієї дії.");
        }

        return Task.CompletedTask;
    }
}

/// <summary>An action open to a user who has signed in with a temporary password and has not changed it yet (UC-10).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowedWithTemporaryPasswordAttribute : Attribute;
