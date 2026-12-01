using Main.Model.Models;

namespace Main.Model.Repositories;

public interface IBookingRepository
{
    Task<Booking?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> HasOverlappingBookingAsync(
        Guid productUnitId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        CancellationToken cancellationToken = default
    );
    Task<PageList<Booking>> GetPageAsync(
        int pageNumber,
        int pageSize,
        Guid? userId = null,
        BookingStatusEnum? status = null,
        CancellationToken cancellationToken = default
    );
    Task<List<StaleBookingCandidate>> GetStalePendingCandidatesAsync(
        DateTimeOffset staleBefore,
        int take,
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Отменяет бронь, только если её <see cref="Booking.StatusChangedAt"/> всё ещё
    /// равен прочитанному значению. Возвращает false при concurrent-изменении.
    /// </summary>
    Task<bool> TryCancelStalePendingAsync(
        Guid id,
        DateTimeOffset expectedStatusChangedAt,
        DateTimeOffset newStatusChangedAt,
        CancellationToken cancellationToken = default);
    void Add(Booking booking);
}
