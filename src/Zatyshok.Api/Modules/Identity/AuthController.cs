using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Api.Modules.Identity;

/// <summary>
/// Вхід, оновлення і завершення сесії (FR-01, UC-02, NFR-07). Токен доступу діє 15 хвилин, його поновлюють
/// токеном оновлення; кожне оновлення видає новий токен оновлення, а повторне використання старого завершує сесію.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
public class AuthController(AuthService auth, AccessTokens accessTokens) : ControllerBase
{
    /// <summary>Увійти.</summary>
    /// <remarks>
    /// Після 5 невдалих спроб поспіль обліковий запис блокується на 15 хвилин (UC-02 А1). Повідомлення про
    /// помилку однакове для невідомої пошти і неправильного пароля. Заблокований адміністратором обліковий запис
    /// і непідтверджена пошта гостя дають 401 з поясненням.
    /// </remarks>
    /// <param name="request">Електронна пошта і пароль.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сесію створено.</response>
    /// <response code="400">Не вказано пошту або пароль.</response>
    /// <response code="401">Облікові дані не прийнято.</response>
    [HttpPost("login")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<SessionResponse> Login(LoginRequest request, CancellationToken cancellationToken)
        => ToResponse(await auth.SignInAsync(request.Email, request.Password, cancellationToken));

    /// <summary>Оновити сесію.</summary>
    /// <remarks>
    /// Обмінює токен оновлення на нову пару токенів. Старий токен оновлення більше не діє; якщо його надіслати
    /// знову, сесія завершується повністю (ознака того, що токен скопійовано).
    /// </remarks>
    /// <param name="request">Токен оновлення.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Нова пара токенів.</response>
    /// <response code="400">Не вказано токен.</response>
    /// <response code="401">Сесія завершилася: потрібно увійти знову.</response>
    [HttpPost("refresh")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<SessionResponse> Refresh(RefreshTokenRequest request, CancellationToken cancellationToken)
        => ToResponse(await auth.RefreshAsync(request.RefreshToken, cancellationToken));

    /// <summary>Вийти.</summary>
    /// <remarks>
    /// Завершує сесію токена оновлення. Токен доступу діє до кінця своїх 15 хвилин, тож клієнт його видаляє.
    /// Невідомий або вже завершений токен — не помилка.
    /// </remarks>
    /// <param name="request">Токен оновлення сесії.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="204">Сесію завершено.</response>
    /// <response code="400">Не вказано токен.</response>
    [HttpPost("logout")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Logout(RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        await auth.SignOutAsync(request.RefreshToken, cancellationToken);
        return NoContent();
    }

    private SessionResponse ToResponse(SignInSession session)
    {
        var user = session.User;
        var (token, expires) = accessTokens.Issue(new AccessTokenSubject(
            user.UserId, user.RoleCode, user.HotelId, user.FullName, user.SessionId, user.MustChangePassword));
        return new SessionResponse
        {
            AccessToken = token,
            AccessTokenExpiresAtUtc = expires,
            RefreshToken = session.RefreshToken,
            RefreshTokenExpiresAtUtc = session.RefreshTokenExpiresAtUtc,
            User = SignedInUserResponse.From(user),
        };
    }
}
