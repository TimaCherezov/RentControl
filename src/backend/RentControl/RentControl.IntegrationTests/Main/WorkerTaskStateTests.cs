extern alias MainWorker;

using Main.Model;
using Main.Model.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RentControl.IntegrationTests.Main.Infrastructure;
using Worker = MainWorker::Main.Worker;

namespace RentControl.IntegrationTests.Main;

[Collection(MainApiCollection.Name)]
public class WorkerTaskStateTests(MainApiFixture fixture)
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    [Fact]
    public async Task TryAcquireAsync_WhenTwoWorkersRace_OnlyOneAcquiresLease()
    {
        const string taskName = "concurrent-acquire-test";
        var entityId = Guid.NewGuid();
        using var firstScope = fixture.WorkerServices.CreateScope();
        using var secondScope = fixture.WorkerServices.CreateScope();
        var firstStore = CreateStore(firstScope);
        var secondStore = CreateStore(secondScope);

        var results = await Task.WhenAll(
            firstStore.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None),
            secondStore.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None));

        Assert.Single(results, result => result.Status == Worker.WorkerTaskLeaseStatus.Acquired);
        Assert.Single(results, result => result.Status == Worker.WorkerTaskLeaseStatus.LeaseHeld);
    }

    [Fact]
    public async Task TryAcquireAsync_WhenLeaseExpired_ReacquiresWithNewOwner()
    {
        const string taskName = "expired-lease-test";
        var entityId = Guid.NewGuid();
        using var scope = fixture.WorkerServices.CreateScope();
        var store = CreateStore(scope);

        var first = await store.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None);
        await ExpireLeaseAsync(taskName, entityId);
        var retry = await store.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None);

        Assert.Equal(Worker.WorkerTaskLeaseStatus.Acquired, retry.Status);
        Assert.NotEqual(first.LeaseOwner, retry.LeaseOwner);

        var state = await ReadStateAsync(taskName, entityId);
        Assert.Equal(2, state.Attempts);
        Assert.Equal(WorkerTaskStatus.Processing, state.Status);
    }

    [Fact]
    public async Task CompleteAsync_WhenLeaseIsValid_MarksCompletedAndBlocksReacquisition()
    {
        const string taskName = "complete-test";
        var entityId = Guid.NewGuid();
        using var scope = fixture.WorkerServices.CreateScope();
        var store = CreateStore(scope);
        var lease = await store.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None);

        var scopedDb = scope.ServiceProvider.GetRequiredService<MainDbContext>();
        await using (var transaction = await scopedDb.Database.BeginTransactionAsync())
        {
            await store.CompleteAsync(
                taskName,
                entityId,
                lease.LeaseOwner!.Value,
                CancellationToken.None);
            await transaction.CommitAsync();
        }

        var state = await ReadStateAsync(taskName, entityId);
        Assert.Equal(WorkerTaskStatus.Completed, state.Status);
        Assert.Null(state.LeaseOwner);
        Assert.Null(state.LeaseExpiresAt);

        var next = await store.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None);
        Assert.Equal(Worker.WorkerTaskLeaseStatus.AlreadyCompleted, next.Status);
    }

    [Fact]
    public async Task MarkFailed_ReleasesLeaseAndRecordsErrorForNextAttempt()
    {
        const string taskName = "failure-test";
        var entityId = Guid.NewGuid();
        using var scope = fixture.WorkerServices.CreateScope();
        var store = CreateStore(scope);

        var first = await store.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None);
        await store.MarkFailedAsync(
            taskName,
            entityId,
            first.LeaseOwner!.Value,
            "transient failure",
            CancellationToken.None);

        var failed = await ReadStateAsync(taskName, entityId);
        Assert.Equal(WorkerTaskStatus.Failed, failed.Status);
        Assert.Equal("transient failure", failed.LastError);
        Assert.Null(failed.LeaseExpiresAt);

        var retry = await store.TryAcquireAsync(taskName, entityId, LeaseDuration, CancellationToken.None);

        Assert.Equal(Worker.WorkerTaskLeaseStatus.Acquired, retry.Status);

        var state = await ReadStateAsync(taskName, entityId);
        Assert.Equal(2, state.Attempts);
        Assert.Equal(WorkerTaskStatus.Processing, state.Status);
        Assert.Null(state.LastError);
    }

    private Worker.IWorkerTaskStateStore CreateStore(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<Worker.IWorkerTaskStateStore>();

    private async Task ExpireLeaseAsync(string taskName, Guid entityId)
    {
        await using var db = fixture.CreateDbContext();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "WorkerTaskStates"
            SET "LeaseExpiresAt" = now() - interval '1 second'
            WHERE "TaskName" = {taskName} AND "EntityId" = {entityId}
            """);
    }

    private async Task<WorkerTaskState> ReadStateAsync(string taskName, Guid entityId)
    {
        await using var db = fixture.CreateDbContext();
        return await db.WorkerTaskStates.AsNoTracking()
            .SingleAsync(state => state.TaskName == taskName && state.EntityId == entityId);
    }
}
