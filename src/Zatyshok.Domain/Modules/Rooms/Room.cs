using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Rooms;

/// <summary>
/// A physical room of a hotel. The number is unique within the hotel (FR-06).
/// <see cref="Status"/> and <see cref="IsActive"/> change only through the methods below,
/// which follow table 12.8; the related booking, task and fault records are changed by
/// the application services of the catalog, front desk and housekeeping in the same transaction.
/// </summary>
public class Room
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid HotelId { get; set; }

    public Hotel Hotel { get; set; } = null!;

    /// <summary>Set directly only for a new room; an existing room changes it through <see cref="ChangeCategory"/>.</summary>
    public Guid RoomCategoryId { get; set; }

    public RoomCategory Category { get; set; } = null!;

    /// <summary>Room number as printed on the door, e.g. "305". Unique per hotel.</summary>
    public required string Number { get; set; }

    public int Floor { get; set; }

    /// <summary>
    /// Actual capacity of this room: at least the base capacity of its category (checked by RoomService,
    /// because guests book the category), and larger for e.g. an extra bed.
    /// </summary>
    public int Capacity { get; set; }

    /// <summary>Comma-separated amenity list; a dedicated dictionary is out of scope for the first version.</summary>
    public string? Amenities { get; set; }

    /// <summary>The length of rooms."Rooms"."Notes" (table 12.12).</summary>
    public const int MaxNotesLength = 2000;

    /// <summary>Notes, including a fault found in an occupied room (UC-16 A1).</summary>
    public string? Notes { get; set; }

    public RoomStatus Status { get; private set; } = RoomStatus.Free;

    /// <summary>Rooms with stay history are deactivated instead of deleted (UC-08).</summary>
    public bool IsActive { get; private set; } = true;

    /// <summary>Concurrency token mapped to the PostgreSQL system column xmin (12.3).</summary>
    public uint Version { get; private set; }

    /// <summary>Free → Reserved: pre-assignment to a booking arriving today (FR-19). Date and category are checked by <c>Booking.AssignRoom</c>.</summary>
    public void Reserve()
    {
        EnsureActive("попередньо призначити");
        EnsureStatus("попередньо призначити", RoomStatus.Free);
        Status = RoomStatus.Reserved;
    }

    /// <summary>Reserved → Free: the booking was cancelled, became a no-show or the operator removed the pre-assignment.</summary>
    public void Release()
    {
        EnsureStatus("зняти призначення", RoomStatus.Reserved);
        Status = RoomStatus.Free;
    }

    /// <summary>
    /// Free or Reserved → Occupied: check-in (UC-12). A Reserved room may be occupied only by the
    /// booking it is pre-assigned to (table 12.7: "free or pre-assigned to this booking"). The room
    /// does not know its booking (the link is Bookings.RoomId in another module), so the caller passes
    /// <paramref name="reservedForThisBooking"/> = <c>booking.RoomId == room.Id</c>, read before
    /// <c>Booking.CheckIn</c>, because CheckIn sets RoomId.
    /// </summary>
    public void Occupy(bool reservedForThisBooking)
    {
        EnsureActive("заселити");
        EnsureStatus("заселити", RoomStatus.Free, RoomStatus.Reserved);
        if (Status == RoomStatus.Reserved && !reservedForThisBooking)
        {
            throw new DomainException("Номер попередньо призначено іншому бронюванню.");
        }

        Status = RoomStatus.Occupied;
    }

    /// <summary>Occupied → Dirty: check-out (UC-13).</summary>
    public void MarkDirty()
    {
        EnsureStatus("позначити як такий, що потребує прибирання", RoomStatus.Occupied);
        Status = RoomStatus.Dirty;
    }

    /// <summary>
    /// Dirty → Free: the cleaning task is done (FR-29). A Dirty room has no open fault
    /// (OutOfOrder ⇔ open fault, table 12.12), so no extra check is needed here: a room leaves and returns
    /// to service only together with the registration and the resolution of a fault.
    /// </summary>
    public void MarkClean()
    {
        EnsureStatus("позначити прибраним", RoomStatus.Dirty);
        Status = RoomStatus.Free;
    }

    /// <summary>Free or Dirty → OutOfOrder: a fault is registered (FR-30, UC-16).</summary>
    public void MarkOutOfOrder()
    {
        // Forbidden transitions with an explanation of what to do instead.
        if (Status == RoomStatus.Occupied)
        {
            throw new InvalidTransitionException(
                "Несправність у зайнятому номері записується в примітки номера; стан зміниться після виселення.");
        }

        if (Status == RoomStatus.Reserved)
        {
            throw new InvalidTransitionException("Спершу зніміть попереднє призначення номера.");
        }

        EnsureStatus("вивести з експлуатації", RoomStatus.Free, RoomStatus.Dirty);
        Status = RoomStatus.OutOfOrder;
    }

    /// <summary>OutOfOrder → Dirty: the fault is fixed; a deep cleaning task follows (FR-30).</summary>
    public void ReturnToService()
    {
        EnsureStatus("повернути в експлуатацію", RoomStatus.OutOfOrder);
        Status = RoomStatus.Dirty;
    }

    /// <summary>
    /// Adds a line to the notes, e.g. a fault found in an occupied room (UC-16 A1). The oldest notes give way
    /// to the new one when the column is full.
    /// </summary>
    public void AddNote(string note)
    {
        var notes = string.IsNullOrWhiteSpace(Notes) ? note.Trim() : $"{Notes.TrimEnd()}\n{note.Trim()}";
        Notes = notes.Length <= MaxNotesLength ? notes : notes[^MaxNotesLength..];
    }

    /// <summary>
    /// Moves the room to another category (FR-06). Forbidden while a booking holds the room: a
    /// pre-assigned or occupied room must stay in the category of its booking, which
    /// <c>Booking.AssignRoom</c> checked. The rate lock of the old category is the caller's job (12.8.2).
    /// </summary>
    public void ChangeCategory(Guid roomCategoryId)
    {
        if (roomCategoryId == RoomCategoryId)
        {
            return;
        }

        if (Status is RoomStatus.Reserved or RoomStatus.Occupied)
        {
            throw new DomainException(
                $"Номер {StatusName(Status)}: його категорія має збігатися з категорією бронювання, тому змінити її зараз не можна.");
        }

        RoomCategoryId = roomCategoryId;
    }

    /// <summary>Excludes the room from availability (UC-08). Independent of the state, but forbidden for an occupied room (UC-08 A2).</summary>
    public void Deactivate()
    {
        if (Status == RoomStatus.Occupied)
        {
            throw new DomainException("Зайнятий номер не можна деактивувати: спершу виселіть гостя.");
        }

        IsActive = false;
    }

    /// <summary>Returns a deactivated room to the inventory; no state precondition.</summary>
    public void Activate() => IsActive = true;

    private void EnsureActive(string action)
    {
        if (!IsActive)
        {
            throw new DomainException($"Номер деактивовано: дію «{action}» заборонено.");
        }
    }

    private void EnsureStatus(string action, params RoomStatus[] allowed)
    {
        if (!allowed.Contains(Status))
        {
            throw DomainException.InvalidTransition("Номер", StatusName(Status), action);
        }
    }

    // State names of figure 6.2 and FR-19, FR-20 for error messages (NFR-13).
    private static string StatusName(RoomStatus status) => status switch
    {
        RoomStatus.Free => "вільний",
        RoomStatus.Reserved => "заброньований",
        RoomStatus.Occupied => "зайнятий",
        RoomStatus.Dirty => "потребує прибирання",
        RoomStatus.OutOfOrder => "на ремонті",
        _ => status.ToString(),
    };
}
