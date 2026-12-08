using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Domain.Common;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Api.Modules.Identity;

/// <summary>
/// Вхід, оновлення і завершення сесії (FR-01, UC-02, NFR-07), реєстрація гостя (UC-01), відновлення (UC-03) і зміна
/// пароля. Токен доступу діє 15 хвилин, його поновлюють токеном оновлення; кожне оновлення видає новий токен
/// оновлення, а повторне використання старого завершує сесію.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
public class AuthController(AuthService auth, AccountService accounts, AccessTokens accessTokens, ICurrentUser currentUser) : ControllerBase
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

    /// <summary>Зареєструватися на порталі.</summary>
    /// <remarks>
    /// Створює обліковий запис гостя в стані «не підтверджений» і профіль гостя зі згодою на обробку персональних
    /// даних, ставить у чергу лист з посиланням для підтвердження пошти (UC-01). Посилання діє 24 години; до
    /// підтвердження вхід неможливий. Зареєстрована пошта дає 409 з пропозицією увійти або відновити пароль (UC-01 А1).
    /// </remarks>
    /// <param name="request">Дані реєстрації.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="202">Реєстрацію прийнято, лист з посиланням у черзі.</response>
    /// <response code="400">Помилки в даних або немає згоди.</response>
    /// <response code="409">Пошта вже зареєстрована.</response>
    [HttpPost("register")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RegistrationResponse>> Register(RegisterGuestRequest request, CancellationToken cancellationToken)
    {
        var registration = await accounts.RegisterGuestAsync(
            new GuestRegistration(request.Email, request.Password, request.LastName, request.FirstName, request.Phone),
            cancellationToken);
        return Accepted(new RegistrationResponse
        {
            Email = registration.Email,
            ConfirmationLinkExpiresAtUtc = registration.ConfirmationExpiresAtUtc,
        });
    }

    /// <summary>Підтвердити електронну пошту.</summary>
    /// <remarks>
    /// Токен береться з посилання в листі. Обліковий запис стає активним, і гість одразу входить: відповідь така
    /// сама, як у входу (UC-01, крок 4). Посилання спрацьовує один раз.
    /// </remarks>
    /// <param name="request">Токен з посилання.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Пошту підтверджено, сесію створено.</response>
    /// <response code="400">Посилання недійсне, прострочене або вже використане.</response>
    [HttpPost("confirm-email")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<SessionResponse> ConfirmEmail(ConfirmEmailRequest request, CancellationToken cancellationToken)
        => ToResponse(await accounts.ConfirmEmailAsync(request.Token, cancellationToken));

    /// <summary>Запросити відновлення пароля.</summary>
    /// <remarks>
    /// Відповідь завжди 202, незалежно від того, чи зареєстровано пошту, щоб не розкривати наявність облікових записів
    /// (UC-03, крок 2). Якщо обліковий запис є і не заблокований, у черзі з'являється лист з одноразовим посиланням,
    /// дійсним 1 годину; попереднє посилання перестає діяти.
    /// </remarks>
    /// <param name="request">Електронна пошта.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="202">Якщо адресу зареєстровано, лист надіслано.</response>
    /// <response code="400">Не вказано пошту або вона некоректна.</response>
    [HttpPost("forgot-password")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        await accounts.RequestPasswordResetAsync(request.Email, cancellationToken);
        return Accepted();
    }

    /// <summary>Задати новий пароль за посиланням.</summary>
    /// <remarks>
    /// Зберігає новий пароль, завершує всі сесії користувача і записує подію в журнал аудиту (UC-03, крок 3).
    /// Непідтверджена пошта гостя підтверджується: посилання прийшло на ту саму скриньку. Тимчасове блокування після
    /// невдалих спроб входу знімається. Посилання для працівника веде на сторінку `/reset-password` робочого місця
    /// персоналу, для гостя — на портал.
    /// </remarks>
    /// <param name="request">Токен з посилання і новий пароль.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="204">Пароль змінено; потрібно увійти з новим паролем.</response>
    /// <response code="400">Посилання недійсне чи прострочене або пароль закороткий.</response>
    /// <response code="409">Обліковий запис заблоковано.</response>
    [HttpPost("reset-password")]
    [AllowedRoles(Roles.Anonymous)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await accounts.ResetPasswordAsync(request.Token, request.NewPassword, cancellationToken);
        return NoContent();
    }

    /// <summary>Змінити пароль.</summary>
    /// <remarks>
    /// Доступно й з тимчасовим паролем: так його замінюють під час першого входу (UC-10). Усі сесії користувача
    /// завершуються, а відповідь містить нову сесію цього клієнта, вже без позначки тимчасового пароля.
    /// </remarks>
    /// <param name="request">Поточний і новий паролі.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Пароль змінено, нова сесія.</response>
    /// <response code="400">Поточний пароль неправильний або новий не відповідає вимогам.</response>
    [HttpPost("change-password")]
    [AllowedRoles(
        Roles.Guest,
        Roles.Receptionist,
        Roles.ReservationAgent,
        Roles.Housekeeper,
        Roles.HeadHousekeeper,
        Roles.HotelManager,
        Roles.Accountant,
        Roles.Executive,
        Roles.Administrator)]
    [AllowedWithTemporaryPassword]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<SessionResponse> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new UnauthenticatedException(AuthService.SessionEnded);
        return ToResponse(await accounts.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword, cancellationToken));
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
