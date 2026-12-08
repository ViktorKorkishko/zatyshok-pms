using System.Security.Claims;
using Zatyshok.Api.Common.Logging;
using Zatyshok.Domain.Common;

namespace Zatyshok.Api.Common.Authorization;

/// <summary>The signed-in user of the request, from the claims of the access token (FR-01).</summary>
public sealed class ClaimsCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    /// <inheritdoc />
    public Guid? UserId => Guid.TryParse(User?.FindFirstValue(ZatyshokClaims.UserId), out var id) ? id : null;

    /// <inheritdoc />
    public string? FullName => User?.FindFirstValue(ZatyshokClaims.Name);

    /// <inheritdoc />
    public string? CorrelationId => accessor.HttpContext is { } context ? CorrelationIdMiddleware.Get(context) : null;

    /// <inheritdoc />
    public bool IsInRole(string roleCode) => User?.IsInRole(roleCode) ?? false;

    private ClaimsPrincipal? User => accessor.HttpContext?.User is { Identity.IsAuthenticated: true } user ? user : null;
}

/// <summary>
/// The hotel scope of the request (FR-02, NFR-08) from the hotel_id claim: one hotel for hotel-bound roles, the
/// whole network for the others. Anonymous requests reach only public endpoints, which are not limited by hotel.
/// </summary>
public sealed class ClaimsHotelScope(IHttpContextAccessor accessor) : IHotelScope
{
    /// <inheritdoc />
    public Guid? HotelId
        => Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(ZatyshokClaims.HotelId), out var id) ? id : null;
}
