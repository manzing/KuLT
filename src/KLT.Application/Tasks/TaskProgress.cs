namespace KLT.Application.Tasks;

public sealed class TaskProgress
{
    public int ItemsProcessed { get; init; }
    public int TotalItems { get; init; }
    public long BytesProcessed { get; init; }
    public long TotalBytes { get; init; }
    public string CurrentItemName { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string? LogEntry { get; init; }
    public double? Percentage { get; init; }

    public double FormattedPercent => Percentage ?? (TotalItems > 0 ? (double)ItemsProcessed / TotalItems * 100.0 : 0.0);
}
