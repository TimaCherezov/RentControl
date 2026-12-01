namespace Main.Model.Models;

/// <summary>
/// Состояние фоновой задачи. Ключ — задача + сущность, с которой она работает.
/// </summary>
public class WorkerTaskState
{
    public string TaskName { get; set; } = null!;
    public Guid EntityId { get; set; }
    public WorkerTaskStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset LastUpdated { get; set; }
    public Guid? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public string? LastError { get; set; }
}
