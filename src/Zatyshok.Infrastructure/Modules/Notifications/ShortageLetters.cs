using System.Text;
using Microsoft.Extensions.Logging;
using Zatyshok.Domain.Common;
using Zatyshok.Domain.Modules.Housekeeping.Events;
using Zatyshok.Domain.Modules.Identity.Contracts;
using Zatyshok.Domain.Modules.Notifications;
using Zatyshok.Infrastructure.Persistence;

namespace Zatyshok.Infrastructure.Modules.Notifications;

/// <summary>
/// The warning of UC-16 A2 (table 9.7): every active manager of the hotel gets a letter in the transaction of the fault,
/// with the nights that now lack a room and a link to the faults of the hotel. A hotel without an active manager gets
/// no letter; the person who registered the fault still sees the nights in the answer.
/// </summary>
internal sealed class ShortageLetters(ZatyshokDbContext db, IUserDirectory staff, ClientLinks links, ILogger<ShortageLetters> logger)
    : IDomainEventHandler<RoomShortageFound>
{
    public async Task HandleAsync(RoomShortageFound domainEvent, CancellationToken cancellationToken)
    {
        var managers = await staff.GetHotelStaffAsync(domainEvent.HotelId, RoleCodes.HotelManager, cancellationToken);
        if (managers.Count == 0)
        {
            logger.LogWarning("Hotel {HotelId} has no active manager to warn of the shortage after fault {IssueId}.", domainEvent.HotelId, domainEvent.MaintenanceIssueId);
            return;
        }

        var faults = links.Page(isStaff: true, "maintenance");
        foreach (var manager in managers)
        {
            var letter = ShortageLetterText.Warning(domainEvent, manager.FullName, faults);
            db.OutboxMessages.Add(new OutboxMessage(
                LetterTypes.RoomShortage,
                manager.Email,
                letter.Subject,
                letter.Body,
                domainEvent.OccurredAtUtc,
                LetterTypes.MaintenanceIssueEntity,
                domainEvent.MaintenanceIssueId));
        }
    }
}

/// <summary>The text of the warning of UC-16 A2 for a manager of the hotel.</summary>
internal static class ShortageLetterText
{
    private const string Date = "dd.MM.yyyy";

    public static Letter Warning(RoomShortageFound shortage, string managerName, string faultsPage)
    {
        var nights = new StringBuilder();
        foreach (var night in shortage.Nights)
        {
            nights.Append($"- з {night.Night.ToString(Date)} на {night.Night.AddDays(1).ToString(Date)}: бронювань {night.Bookings}, номерів {night.Rooms}\n");
        }

        return new Letter(
            $"Не вистачає номерів «{shortage.RoomCategoryName}» у готелі «{shortage.HotelName}» – Затишок",
            $"""
            Доброго дня, {managerName}!

            Номер {shortage.RoomNumber} (категорія «{shortage.RoomCategoryName}») готелю «{shortage.HotelName}» виведено на ремонт: {shortage.Fault}

            Через це на найближчі ночі підтверджених бронювань цієї категорії більше, ніж номерів, які можна продати (ночей: {shortage.Nights.Count}):
            {nights.ToString().TrimEnd('\n')}

            Знайдіть цим гостям номер іншої категорії (апгрейд під час заселення) або домовтеся про швидший ремонт. Відкриті несправності готелю: {faultsPage}

            {AccountLetterText.Footer}
            """);
    }
}
