namespace KLT.Application.Explorer;

/// <summary>
/// List rules for the "Recent folders" navigation node. Kept free of WPF and of the settings
/// file so the behaviour (case-insensitive de-duplication, capacity, vanished folders) is
/// covered by unit tests instead of by clicking through the tree.
/// </summary>
public static class RecentFolders
{
    public const int DefaultCapacity = 12;

    /// <summary>
    /// How long a folder must have been open before leaving it counts as a visit worth remembering.
    /// Clicking through the tree must not flood the list.
    /// </summary>
    public static readonly TimeSpan DefaultMinimumDwell = TimeSpan.FromSeconds(60);

    /// <summary>
    /// A folder is remembered when an operation was started from it, or when the user stayed long
    /// enough. Kept free of WPF so the rule is unit-tested.
    /// </summary>
    public static bool ShouldRemember(TimeSpan dwell, bool operationPerformed)
        => operationPerformed || dwell >= DefaultMinimumDwell;

    /// <summary>
    /// Pushes <paramref name="path"/> to the front of the list. Archives and folders that do not
    /// exist on disk are ignored, and the result never exceeds <paramref name="capacity"/> entries.
    /// </summary>
    public static List<string> Add(IReadOnlyList<string>? current, string? path, int capacity = DefaultCapacity)
    {
        // Deliberately no disk probe on the remembered entries: this runs on every navigation, on
        // the UI thread, and one unplugged network share would freeze the window. Purging is
        // Prune's job, when the list is loaded.
        var result = Deduplicate(current, capacity);
        if (capacity <= 0) return result;

        string? normalized = Normalize(path);
        if (normalized == null) return result;

        result.RemoveAll(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase));
        result.Insert(0, normalized);

        if (result.Count > capacity)
        {
            result.RemoveRange(capacity, result.Count - capacity);
        }

        return result;
    }

    /// <summary>Drops entries that are gone from disk, duplicates and anything past the capacity.</summary>
    public static List<string> Prune(IReadOnlyList<string>? current, int capacity = DefaultCapacity)
    {
        var result = new List<string>();
        if (current == null || capacity <= 0) return result;

        foreach (string candidate in current)
        {
            string? normalized = Normalize(candidate);
            if (normalized == null) continue;

            if (result.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(normalized);
            if (result.Count >= capacity) break;
        }

        return result;
    }

    private static List<string> Deduplicate(IReadOnlyList<string>? current, int capacity)
    {
        var result = new List<string>();
        if (current == null || capacity <= 0) return result;

        foreach (string candidate in current)
        {
            if (string.IsNullOrWhiteSpace(candidate)) continue;

            string trimmed = candidate.Trim();
            if (result.Any(existing => string.Equals(existing, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(trimmed);
            if (result.Count >= capacity) break;
        }

        return result;
    }

    /// <summary>Order-sensitive comparison, so a saved list is only rewritten when it really changed.</summary>
    public static bool SameAs(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left == null || right == null) return false;
        if (left.Count != right.Count) return false;

        for (int i = 0; i < left.Count; i++)
        {
            if (!string.Equals(left[i], right[i], StringComparison.OrdinalIgnoreCase)) return false;
        }

        return true;
    }

    private static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        string trimmed = path.Trim();
        if (NavigationLocation.IsArchiveFilePath(trimmed)) return null;

        try
        {
            string full = Path.GetFullPath(trimmed);
            return Directory.Exists(full) ? full : null;
        }
        catch
        {
            return null;
        }
    }
}
