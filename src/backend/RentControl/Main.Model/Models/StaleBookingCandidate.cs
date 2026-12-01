namespace Main.Model.Models;

public sealed record StaleBookingCandidate(
    Guid BookingId,
    Guid UserId,
    DateTimeOffset StatusChangedAt);
