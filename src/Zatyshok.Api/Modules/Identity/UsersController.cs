using Microsoft.AspNetCore.Mvc;
using Zatyshok.Api.Common.Authorization;
using Zatyshok.Api.Common.Paging;
using Zatyshok.Infrastructure.Modules.Identity;

namespace Zatyshok.Api.Modules.Identity;

/// <summary>
/// Облікові записи персоналу (FR-03, UC-10): створення з тимчасовим паролем, зміна ролі, готелю й ПІБ, блокування і
/// скидання пароля. Видалення не передбачене: заблокований співробітник не входить, а його дії залишаються в
/// журналі аудиту з його ім'ям. Облікові записи гостів тут не показуються.
/// </summary>
[ApiController]
[Route("api/v1/users")]
[AllowedRoles(Roles.Administrator)]
public class UsersController(StaffAccountService accounts) : ControllerBase
{
    /// <summary>Список облікових записів персоналу.</summary>
    /// <remarks>Записи впорядковано за ПІБ.</remarks>
    /// <param name="query">Умови пошуку і сторінка.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Сторінка списку.</response>
    /// <response code="400">Некоректні умови або параметри сторінки.</response>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<PagedResponse<StaffAccountResponse>> List([FromQuery] StaffAccountListQuery query, CancellationToken cancellationToken)
        => PagedResponse<StaffAccountResponse>.From(
            await accounts.ListAsync(query.ToFilter(), query.ToPageRequest(), cancellationToken),
            StaffAccountResponse.From);

    /// <summary>Обліковий запис співробітника.</summary>
    /// <param name="id" example="77777777-7777-7777-7777-777777777702">Ідентифікатор облікового запису.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Обліковий запис.</response>
    /// <response code="404">Обліковий запис співробітника не знайдено.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<StaffAccountResponse> Get(Guid id, CancellationToken cancellationToken)
        => StaffAccountResponse.From(await accounts.GetAsync(id, cancellationToken));

    /// <summary>Створити обліковий запис співробітника.</summary>
    /// <remarks>
    /// Обліковий запис одразу активний. Система створює тимчасовий пароль і ставить у чергу лист з ним на вказану
    /// пошту; у відповіді пароля немає. Під час першого входу співробітник замінює його через
    /// `POST /api/v1/auth/change-password`, до того інші дії недоступні (UC-10).
    /// </remarks>
    /// <param name="request">Пошта, ПІБ, роль і готель.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="201">Обліковий запис створено; адреса — у заголовку Location.</response>
    /// <response code="400">Помилки в полях, невідома роль, немає готелю для ролі готелю (UC-10 А1).</response>
    /// <response code="409">Пошта вже зайнята.</response>
    [HttpPost]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<StaffAccountResponse>> Create(CreateStaffAccountRequest request, CancellationToken cancellationToken)
    {
        var user = await accounts.CreateAsync(request.Email, request.ToData(), cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = user.Id }, StaffAccountResponse.From(user));
    }

    /// <summary>Змінити обліковий запис співробітника.</summary>
    /// <remarks>
    /// Замінює ПІБ, роль і готель. Нова роль діє з наступного входу або оновлення сесії. Власні роль і готель
    /// адміністратор не змінює: це робить інший адміністратор.
    /// </remarks>
    /// <param name="id" example="77777777-7777-7777-7777-777777777702">Ідентифікатор облікового запису.</param>
    /// <param name="request">Нові значення.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Обліковий запис після зміни.</response>
    /// <response code="400">Помилки в полях, невідома роль, немає готелю для ролі готелю (UC-10 А1).</response>
    /// <response code="404">Обліковий запис співробітника не знайдено.</response>
    /// <response code="409">Спроба змінити власні роль чи готель.</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StaffAccountResponse> Update(Guid id, UpdateStaffAccountRequest request, CancellationToken cancellationToken)
        => StaffAccountResponse.From(await accounts.UpdateAsync(id, request.ToData(), cancellationToken));

    /// <summary>Заблокувати обліковий запис.</summary>
    /// <remarks>
    /// Наприклад, після звільнення. Усі сесії співробітника завершуються; уже виданий токен доступу діє до кінця
    /// своїх 15 хвилин. Власний обліковий запис заблокувати не можна.
    /// </remarks>
    /// <param name="id" example="77777777-7777-7777-7777-777777777702">Ідентифікатор облікового запису.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Обліковий запис заблоковано.</response>
    /// <response code="404">Обліковий запис співробітника не знайдено.</response>
    /// <response code="409">Обліковий запис уже заблоковано або він власний.</response>
    [HttpPost("{id:guid}/block")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StaffAccountResponse> Block(Guid id, CancellationToken cancellationToken)
        => StaffAccountResponse.From(await accounts.BlockAsync(id, cancellationToken));

    /// <summary>Розблокувати обліковий запис.</summary>
    /// <remarks>Тимчасове блокування після невдалих спроб входу знімається теж.</remarks>
    /// <param name="id" example="77777777-7777-7777-7777-777777777702">Ідентифікатор облікового запису.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Обліковий запис активний.</response>
    /// <response code="404">Обліковий запис співробітника не знайдено.</response>
    /// <response code="409">Обліковий запис не заблоковано.</response>
    [HttpPost("{id:guid}/unblock")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StaffAccountResponse> Unblock(Guid id, CancellationToken cancellationToken)
        => StaffAccountResponse.From(await accounts.UnblockAsync(id, cancellationToken));

    /// <summary>Скинути пароль.</summary>
    /// <remarks>
    /// Новий тимчасовий пароль надходить співробітнику листом, усі його сесії завершуються, а під час наступного
    /// входу пароль потрібно змінити (UC-10, UC-03 А2). У журналі аудиту автором зміни записується адміністратор.
    /// </remarks>
    /// <param name="id" example="77777777-7777-7777-7777-777777777702">Ідентифікатор облікового запису.</param>
    /// <param name="cancellationToken">Скасування запиту.</param>
    /// <response code="200">Пароль скинуто, лист у черзі.</response>
    /// <response code="404">Обліковий запис співробітника не знайдено.</response>
    /// <response code="409">Обліковий запис заблоковано.</response>
    [HttpPost("{id:guid}/reset-password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<StaffAccountResponse> ResetPassword(Guid id, CancellationToken cancellationToken)
        => StaffAccountResponse.From(await accounts.ResetPasswordAsync(id, cancellationToken));
}
