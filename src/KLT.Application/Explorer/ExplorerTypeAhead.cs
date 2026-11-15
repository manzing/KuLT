namespace KLT.Application.Explorer;

/// <summary>
/// Implements Windows Explorer-style incremental type-ahead search for file lists.
/// Supports prefix matching within a short timeout and single-character cycling.
/// </summary>
public sealed class ExplorerTypeAhead
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(850);

    private readonly TimeSpan _timeout;
    private string _buffer = string.Empty;
    private DateTime _lastInputUtc = DateTime.MinValue;

    public ExplorerTypeAhead(TimeSpan? timeout = null)
    {
        _timeout = timeout ?? DefaultTimeout;
    }

    public string CurrentBuffer => _buffer;

    public void Reset()
    {
        _buffer = string.Empty;
        _lastInputUtc = DateTime.MinValue;
    }

    public ExplorerItem? ProcessInput(
        IReadOnlyList<ExplorerItem> items,
        ExplorerItem? currentSelection,
        string typedText)
    {
        return ProcessInput(items, currentSelection, typedText, DateTime.UtcNow);
    }

    public ExplorerItem? ProcessInput(
        IReadOnlyList<ExplorerItem> items,
        ExplorerItem? currentSelection,
        string typedText,
        DateTime utcNow)
    {
        if (items == null || items.Count == 0 || string.IsNullOrEmpty(typedText))
            return null;

        if (char.IsControl(typedText[0]))
            return null;

        bool isExpired = _lastInputUtc == DateTime.MinValue || (utcNow - _lastInputUtc) > _timeout;
        if (isExpired)
        {
            _buffer = string.Empty;
        }

        // Ignore a leading space so it never interferes with audio preview or starts blank searches.
        if (_buffer.Length == 0 && string.IsNullOrWhiteSpace(typedText))
            return null;

        int currentIndex = FindItemIndex(items, currentSelection);

        if (_buffer.Length == 0)
        {
            int startIndex = currentIndex >= 0 ? (currentIndex + 1) % items.Count : 0;
            var match = FindPrefixMatch(items, typedText, startIndex);
            if (match != null)
            {
                _buffer = typedText;
                _lastInputUtc = utcNow;
            }
            return match;
        }

        string candidate = _buffer + typedText;
        int multiStartIndex = currentIndex >= 0 ? currentIndex : 0;
        var prefixMatch = FindPrefixMatch(items, candidate, multiStartIndex);
        if (prefixMatch != null)
        {
            _buffer = candidate;
            _lastInputUtc = utcNow;
            return prefixMatch;
        }

        // Repeated identical single character (e.g. 'k' -> 'k' -> 'k') cycles to next matching item
        // when no item matches the doubled prefix (e.g. "kk").
        if (typedText.Length == 1 && AllSameChar(candidate, typedText[0]))
        {
            int nextStart = currentIndex >= 0 ? (currentIndex + 1) % items.Count : 0;
            var cycleMatch = FindPrefixMatch(items, typedText, nextStart);
            if (cycleMatch != null)
            {
                _buffer = typedText;
                _lastInputUtc = utcNow;
                return cycleMatch;
            }
        }

        return null;
    }

    private static int FindItemIndex(IReadOnlyList<ExplorerItem> items, ExplorerItem? target)
    {
        if (target == null) return -1;

        for (int i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], target))
                return i;
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (string.Equals(items[i].FullPath, target.FullPath, StringComparison.Ordinal) &&
                string.Equals(items[i].VirtualPath, target.VirtualPath, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static ExplorerItem? FindPrefixMatch(IReadOnlyList<ExplorerItem> items, string prefix, int startIndex)
    {
        for (int offset = 0; offset < items.Count; offset++)
        {
            int idx = (startIndex + offset) % items.Count;
            var item = items[idx];
            if (!string.IsNullOrEmpty(item.Name) &&
                item.Name.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            {
                return item;
            }
        }
        return null;
    }

    private static bool AllSameChar(string value, char ch)
    {
        char upperTarget = char.ToUpperInvariant(ch);
        foreach (char c in value)
        {
            if (char.ToUpperInvariant(c) != upperTarget)
                return false;
        }
        return true;
    }
}
