using Main.Model;
using Main.Model.Models;
using Microsoft.EntityFrameworkCore;

namespace Main.Worker;

internal sealed class WorkerTaskStateStore(
    IDbContextFactory<MainDbContext> dbContextFactory,
    MainDbContext dbContext) : IWorkerTaskStateStore
{
    private const string Processing = nameof(WorkerTaskStatus.Processing);
    private const string Completed = nameof(WorkerTaskStatus.Completed);
    private const string Failed = nameof(WorkerTaskStatus.Failed);

    public async Task<WorkerTaskLeaseResult> TryAcquireAsync(
        string taskName,
        Guid entityId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken)
    {
        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        }

        var leaseOwner = Guid.NewGuid();
        var leaseExpiresAt = DateTimeOffset.UtcNow.Add(leaseDuration);

        await using var acquisitionContext =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var acquired = await acquisitionContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "WorkerTaskStates"
                ("TaskName", "EntityId", "Status", "Attempts", "LastUpdated",
                 "LeaseOwner", "LeaseExpiresAt", "LastError")
            VALUES
                ({taskName}, {entityId}, {Processing}, 1, now(),
                 {leaseOwner}, {leaseExpiresAt}, NULL)
            ON CONFLICT ("TaskName", "EntityId") DO UPDATE
            SET "Status" = {Processing},
                "Attempts" = "WorkerTaskStates"."Attempts" + 1,
                "LastUpdated" = now(),
                "LeaseOwner" = {leaseOwner},
                "LeaseExpiresAt" = {leaseExpiresAt},
                "LastError" = NULL
            WHERE "WorkerTaskStates"."Status" <> {Completed}
              AND ("WorkerTaskStates"."LeaseExpiresAt" IS NULL
                   OR "WorkerTaskStates"."LeaseExpiresAt" <= now())
            """,
            cancellationToken);

        if (acquired == 1)
        {
            return new WorkerTaskLeaseResult(
                WorkerTaskLeaseStatus.Acquired,
                leaseOwner,
                leaseExpiresAt);
        }

        var existing = await acquisitionContext.WorkerTaskStates
            .AsNoTracking()
            .SingleAsync(
                state => state.TaskName == taskName && state.EntityId == entityId,
                cancellationToken);

        return existing.Status == WorkerTaskStatus.Completed
            ? new WorkerTaskLeaseResult(WorkerTaskLeaseStatus.AlreadyCompleted)
            : new WorkerTaskLeaseResult(
                WorkerTaskLeaseStatus.LeaseHeld,
                LeaseExpiresAt: existing.LeaseExpiresAt);
    }

    public async Task CompleteAsync(
        string taskName,
        Guid entityId,
        Guid leaseOwner,
        CancellationToken cancellationToken)
    {
        var updated = await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "WorkerTaskStates"
            SET "Status" = {Completed},
                "LastUpdated" = now(),
                "LeaseOwner" = NULL,
                "LeaseExpiresAt" = NULL,
                "LastError" = NULL
            WHERE "TaskName" = {taskName}
              AND "EntityId" = {entityId}
              AND "LeaseOwner" = {leaseOwner}
              AND "Status" = {Processing}
              AND "LeaseExpiresAt" > now()
            """,
            cancellationToken);

        if (updated != 1)
        {
            throw new InvalidOperationException(
                $"Worker lease for {taskName}/{entityId} was lost before completion.");
        }
    }

    public async Task MarkFailedAsync(
        string taskName,
        Guid entityId,
        Guid leaseOwner,
        string error,
        CancellationToken cancellationToken)
    {
        await using var failureContext =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var storedError = error.Length <= 2000 ? error : error[..2000];

        await failureContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "WorkerTaskStates"
            SET "Status" = {Failed},
                "LastUpdated" = now(),
                "LeaseOwner" = NULL,
                "LeaseExpiresAt" = NULL,
                "LastError" = {storedError}
            WHERE "TaskName" = {taskName}
              AND "EntityId" = {entityId}
              AND "LeaseOwner" = {leaseOwner}
            """,
            cancellationToken);
    }
}
