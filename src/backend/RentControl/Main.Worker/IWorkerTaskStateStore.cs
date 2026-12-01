namespace Main.Worker;

public interface IWorkerTaskStateStore
{
    /// <summary>
    /// Атомарно захватывает задачу. Повторный захват возможен только после истечения lease
    /// или если предыдущая попытка завершилась ошибкой.
    /// </summary>
    Task<WorkerTaskLeaseResult> TryAcquireAsync(
        string taskName,
        Guid entityId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken);

    Task CompleteAsync(
        string taskName,
        Guid entityId,
        Guid leaseOwner,
        CancellationToken cancellationToken);

    Task MarkFailedAsync(
        string taskName,
        Guid entityId,
        Guid leaseOwner,
        string error,
        CancellationToken cancellationToken);
}
