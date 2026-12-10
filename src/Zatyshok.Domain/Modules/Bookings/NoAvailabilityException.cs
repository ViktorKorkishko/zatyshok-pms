using Zatyshok.Domain.Common;

namespace Zatyshok.Domain.Modules.Bookings;

/// <summary>
/// No room of the category is free for every night of the period at the moment of the booking (FR-09,
/// UC-04 A3): another booking has taken the last room since the search. The API answers 409 (figure 9.8).
/// </summary>
public class NoAvailabilityException(string message) : DomainException(message);
