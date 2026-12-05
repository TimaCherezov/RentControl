using System.Diagnostics;
using Main.Model.Models;
using Main.Model.UnitOfWork;
using MassTransit;
using RentControl.Common.IntegrationEvents;
using RentControl.ServiceDefaults;

namespace Main.Worker;

public sealed class StaleBookingProcessor(
    IMainUnitOfWork uow,
    IWorkerTaskStateStore stateStore,
    IPublishEndpoint publishEndpoint,
    ILogger<StaleBookingProcessor> logger
)
{
    public const string TaskName = "stale-booking-canceller";
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);
    private const int BatchSize = 50;

    public async Task ProcessAsync(CancellationToken cancellationToken)
    {
        var staleBefore = DateTimeOffset.UtcNow - StaleAfter;
        var candidates = await uow.Bookings.GetStalePendingCandidatesAsync(
            staleBefore,
            BatchSize,
            cancellationToken
        );

        var pending = candidates.Count;
        AppMetrics.PendingTasks.Record(
            pending,
            new KeyValuePair<string, object?>("task", TaskName)
        );

        foreach (var candidate in candidates)
        {
            await ProcessBookingAsync(candidate, cancellationToken);

            pending--;
            AppMetrics.PendingTasks.Record(
                pending,
                new KeyValuePair<string, object?>("task", TaskName)
            );
        }
    }

    private async Task ProcessBookingAsync(
        StaleBookingCandidate candidate,
        CancellationToken cancellationToken
    )
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var bookingId = candidate.BookingId;
            var lease = await stateStore.TryAcquireAsync(
                TaskName,
                bookingId,
                LeaseDuration,
                cancellationToken
            );

            if (lease.Status != WorkerTaskLeaseStatus.Acquired)
            {
                return;
            }

            var leaseOwner = lease.LeaseOwner!.Value;

            try
            {
                var cancelled = await uow.ExecuteInTransactionAsync(
                    async () =>
                    {
                        var changed = await uow.Bookings.TryCancelStalePendingAsync(
                            bookingId,
                            candidate.StatusChangedAt,
                            DateTimeOffset.UtcNow,
                            cancellationToken
                        );

                        if (changed)
                        {
                            await publishEndpoint.Publish(
                                new OrderChanged(
                                    bookingId,
                                    candidate.UserId,
                                    nameof(BookingStatusEnum.Cancelled)
                                ),
                                cancellationToken
                            );
                        }

                        await stateStore.CompleteAsync(
                            TaskName,
                            bookingId,
                            leaseOwner,
                            cancellationToken
                        );
                        return changed;
                    },
                    cancellationToken
                );

                if (cancelled)
                {
                    logger.LogInformation(
                        "Зависшая бронь {BookingId} отменена, единица товара освобождена",
                        bookingId
                    );
                }
            }
            catch (Exception exception)
            {
                logger.LogError(
                    exception,
                    "Не удалось обработать зависшую бронь {BookingId}",
                    bookingId
                );

                try
                {
                    await stateStore.MarkFailedAsync(
                        TaskName,
                        bookingId,
                        leaseOwner,
                        exception.ToString(),
                        CancellationToken.None
                    );
                }
                catch (Exception stateException)
                {
                    logger.LogError(
                        stateException,
                        "Не удалось сохранить состояние Failed для зависшей брони {BookingId}",
                        bookingId
                    );
                }
            }
        }
        finally
        {
            AppMetrics.JobDuration.Record(
                sw.Elapsed.TotalSeconds,
                new KeyValuePair<string, object?>("task", TaskName)
            );
        }
    }
}
