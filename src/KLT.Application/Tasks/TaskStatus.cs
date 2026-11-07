namespace KLT.Application.Tasks;

public enum TaskStatus
{
    Queued,
    Running,
    Cancelling,
    Completed,
    CompletedWithErrors,
    Failed,
    Cancelled
}
