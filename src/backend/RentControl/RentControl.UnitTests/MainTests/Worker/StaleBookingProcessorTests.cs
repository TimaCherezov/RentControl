using System.Diagnostics.Metrics;
using Main.Model.Models;
using Main.Model.Repositories;
using Main.Model.UnitOfWork;
using Main.Worker;
using MassTransit;
using Microsoft.Extensions.Logging;
using Moq;
using RentControl.Common.IntegrationEvents;

namespace RentControl.UnitTests.MainTests.Worker;

public class StaleBookingProcessorTests
{
    private static readonly DateTimeOffset ChangedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly Mock<IMainUnitOfWork> _uow = new();
    private readonly Mock<IBookingRepository> _bookings = new();
    private readonly Mock<IWorkerTaskStateStore> _stateStore = new();
    private readonly Mock<IPublishEndpoint> _publishEndpoint = new();
    private readonly Guid _leaseOwner = Guid.NewGuid();

    public StaleBookingProcessorTests()
    {
        _uow.SetupGet(u => u.Bookings).Returns(_bookings.Object);
        _uow
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<Task<bool>>>(),
                It.IsAny<CancellationToken>()))
            .Returns<Func<Task<bool>>, CancellationToken>((operation, _) => operation());
        _stateStore
            .Setup(store => store.TryAcquireAsync(
                It.IsAny<string>(),
                It.IsAny<Guid>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkerTaskLeaseResult(
                WorkerTaskLeaseStatus.Acquired,
                _leaseOwner));
        _stateStore
            .Setup(store => store.CompleteAsync(
                It.IsAny<string>(),
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _stateStore
            .Setup(store => store.MarkFailedAsync(
                It.IsAny<string>(),
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _publishEndpoint
            .Setup(endpoint => endpoint.Publish(
                It.IsAny<OrderChanged>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task ProcessAsync_WhenBookingIsStale_CancelsWithExpectedVersionAndCompletesTask()
    {
        var bookingId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        SetupStaleBooking(bookingId, userId, cancelled: true);
        var processor = CreateProcessor();

        await processor.ProcessAsync(CancellationToken.None);

        _bookings.Verify(
            b => b.TryCancelStalePendingAsync(
                bookingId,
                ChangedAt,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _stateStore.Verify(
            store => store.CompleteAsync(
                StaleBookingProcessor.TaskName,
                bookingId,
                _leaseOwner,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessAsync_WhenBookingIsStale_PublishesOrderChangedWithCancelledStatus()
    {
        var bookingId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        SetupStaleBooking(bookingId, userId, cancelled: true);
        var processor = CreateProcessor();

        await processor.ProcessAsync(CancellationToken.None);

        _publishEndpoint.Verify(
            endpoint => endpoint.Publish(
                It.Is<OrderChanged>(message =>
                    message.BookingId == bookingId
                    && message.UserId == userId
                    && message.Status == nameof(BookingStatusEnum.Cancelled)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ProcessAsync_WhenBookingChangedConcurrently_DoesNotPublishOrderChanged()
    {
        var bookingId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        SetupStaleBooking(bookingId, userId, cancelled: false);
        var processor = CreateProcessor();

        await processor.ProcessAsync(CancellationToken.None);

        _publishEndpoint.Verify(
            endpoint => endpoint.Publish(
                It.IsAny<OrderChanged>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_WhenLeaseIsHeld_DoesNotTouchBooking()
    {
        var bookingId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        SetupStaleBooking(bookingId, userId, cancelled: true);
        _stateStore
            .Setup(store => store.TryAcquireAsync(
                It.IsAny<string>(),
                It.IsAny<Guid>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WorkerTaskLeaseResult(WorkerTaskLeaseStatus.LeaseHeld));
        var processor = CreateProcessor();

        await processor.ProcessAsync(CancellationToken.None);

        _bookings.Verify(
            b => b.TryCancelStalePendingAsync(
                It.IsAny<Guid>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        _stateStore.Verify(
            store => store.CompleteAsync(
                It.IsAny<string>(),
                It.IsAny<Guid>(),
                It.IsAny<Guid>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ProcessAsync_WhenProcessingThrows_MarksTaskFailed()
    {
        var bookingId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        SetupStaleBooking(bookingId, userId, cancelled: true);
        _bookings
            .Setup(b => b.TryCancelStalePendingAsync(
                bookingId,
                ChangedAt,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("database is unavailable"));
        var processor = CreateProcessor();

        await processor.ProcessAsync(CancellationToken.None);

        _stateStore.Verify(
            store => store.MarkFailedAsync(
                StaleBookingProcessor.TaskName,
                bookingId,
                _leaseOwner,
                It.Is<string>(error => error.Contains("database is unavailable")),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private void SetupStaleBooking(Guid bookingId, Guid userId, bool cancelled)
    {
        var candidate = new StaleBookingCandidate(
            bookingId,
            userId,
            ChangedAt);
        
        _bookings
            .Setup(b => b.GetStalePendingCandidatesAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([candidate]);
        _bookings
            .Setup(b => b.TryCancelStalePendingAsync(
                bookingId,
                ChangedAt,
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(cancelled);
    }

    private StaleBookingProcessor CreateProcessor()
    {
        var meterFactory = new Mock<IMeterFactory>();
        meterFactory
            .Setup(f => f.Create(It.IsAny<MeterOptions>()))
            .Returns((MeterOptions options) => new Meter(options));

        var workerMetrics = new WorkerMetrics(meterFactory.Object);

        return new(
            _uow.Object,
            _stateStore.Object,
            _publishEndpoint.Object,
            Mock.Of<ILogger<StaleBookingProcessor>>(), workerMetrics
        );
    }
}
