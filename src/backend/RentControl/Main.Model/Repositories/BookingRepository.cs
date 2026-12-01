using Main.Model.Models;
using Microsoft.EntityFrameworkCore;

namespace Main.Model.Repositories;

public class BookingRepository(MainDbContext dbContext) : IBookingRepository
{
    public Task<Booking?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext
            .Bookings.Include(b => b.ProductUnit.Product.Images.Where(i => i.IsMain))
            .Include(b => b.Location)
            .AsSplitQuery()
            .FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public async Task<PageList<Booking>> GetPageAsync(
        int pageNumber,
        int pageSize,
        Guid? userId = null,
        BookingStatusEnum? status = null,
        CancellationToken cancellationToken = default
    )
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        if (pageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(pageSize));

        var query = dbContext.Bookings.AsNoTracking();

        if (userId is not null)
            query = query.Where(b => b.UserId == userId);
        if (status is not null)
            query = query.Where(b => b.BookingStatus == status);

        var totalCount = await query.CountAsync(cancellationToken);

        var bookings = await query
            .Include(b => b.ProductUnit.Product.Images.Where(i => i.IsMain))
            .Include(b => b.Location)
            .OrderByDescending(b => b.StartAt)
            .ThenBy(b => b.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PageList<Booking>(bookings, totalCount, pageNumber, pageSize);
    }

    public Task<List<StaleBookingCandidate>> GetStalePendingCandidatesAsync(
        DateTimeOffset staleBefore,
        int take,
        CancellationToken cancellationToken = default)
    {
        if (take < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(take));
        }

        return dbContext.Bookings
            .AsNoTracking()
            .Where(b =>
                b.BookingStatus == BookingStatusEnum.Pending
                && !b.IsInvoiceCreated
                && b.StatusChangedAt <= staleBefore)
            .OrderBy(b => b.StatusChangedAt)
            .ThenBy(b => b.Id)
            .Take(take)
            .Select(b => new StaleBookingCandidate(b.Id, b.UserId, b.StatusChangedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> TryCancelStalePendingAsync(
        Guid id,
        DateTimeOffset expectedStatusChangedAt,
        DateTimeOffset newStatusChangedAt,
        CancellationToken cancellationToken = default)
    {
        var updated = await dbContext.Bookings
            .Where(b =>
                b.Id == id
                && b.BookingStatus == BookingStatusEnum.Pending
                && !b.IsInvoiceCreated
                && b.StatusChangedAt == expectedStatusChangedAt)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(b => b.BookingStatus, BookingStatusEnum.Cancelled)
                    .SetProperty(b => b.StatusChangedAt, newStatusChangedAt),
                cancellationToken);

        return updated == 1;
    }

    public void Add(Booking booking) => dbContext.Bookings.Add(booking);

    public Task<bool> HasOverlappingBookingAsync(
        Guid productUnitId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        CancellationToken cancellationToken = default
    )
    {
        return dbContext.Bookings.AnyAsync(
            b =>
                b.ProductUnitId == productUnitId
                && b.StartAt < endAt
                && b.EndAt > startAt
                && Enumerable.Contains(BookingStatusExtensions.BlockingStatuses, b.BookingStatus),
            cancellationToken
        );
    }
}
