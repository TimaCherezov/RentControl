namespace Main.Worker;

public enum WorkerTaskLeaseStatus
{
    Acquired,
    AlreadyCompleted,
    LeaseHeld,
}

public sealed record WorkerTaskLeaseResult(
    WorkerTaskLeaseStatus Status,
    Guid? LeaseOwner = null,
    DateTimeOffset? LeaseExpiresAt = null);
