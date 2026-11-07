namespace KLT.Application.Explorer;

public sealed record BreadcrumbItem
{
    public required string Label { get; init; }
    public required NavigationLocation TargetLocation { get; init; }
    public bool IsArchive { get; init; }
    public bool IsVirtual { get; init; }
    public bool IsCurrent { get; init; }
}
