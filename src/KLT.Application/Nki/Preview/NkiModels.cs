namespace KLT.Application.Nki.Preview;

public sealed class NkiPresetInfo
{
    public string SourcePath { get; init; } = string.Empty;
    public string ContainerType { get; init; } = string.Empty;
    public bool IsEncrypted { get; init; }
    public string? AuthoringVersion { get; init; }
    public string ProgramName { get; init; } = string.Empty;
    public int ProgramLowKey { get; init; }
    public int ProgramHighKey { get; init; } = 127;
    public int ProgramLowVel { get; init; } = 1;
    public int ProgramHighVel { get; init; } = 127;
    public List<NkiGroup> Groups { get; init; } = [];
    public List<NkiZone> Zones { get; init; } = [];
    public List<string> SampleFilenames { get; init; } = [];
    public List<string> SpecialFilenames { get; init; } = [];
    public NkiMonolithTable? MonolithTable { get; init; }
}

public sealed class NkiGroup
{
    public int Index { get; init; }
    public string Name { get; init; } = string.Empty;
    public float Volume { get; init; } = 1f;
    public float Pan { get; init; }
    public float Tune { get; init; } = 1f;
    public bool Muted { get; init; }
    public bool ReleaseTrigger { get; init; }
    public bool HasConditionalStartCriteria { get; init; }
    public string StartCriteriaSummary { get; init; } = "Always";
}

public sealed class NkiZone
{
    public int Index { get; init; }
    public int GroupIndex { get; init; }
    public int LowKey { get; init; }
    public int HighKey { get; init; }
    public int RootKey { get; init; }
    public int LowVelocity { get; init; }
    public int HighVelocity { get; init; }
    public int SampleStart { get; init; }
    public int SampleEndFromEnd { get; init; }
    public float Volume { get; init; } = 1f;
    public float Pan { get; init; }
    public float Tune { get; init; } = 1f;
    public bool SamplePresent { get; init; }
    public int FilenameId { get; init; } = -1;
    public string? SamplePath { get; init; }
    public int SampleRate { get; init; }
    public int NumChannels { get; init; }
    public int NumFrames { get; init; }
    public List<NkiLoop> Loops { get; init; } = [];
    public bool IsOneShot { get; init; }
}

public sealed class NkiLoop
{
    /// <summary>0=off, 1=until end, 2=until release, 3=one-shot.</summary>
    public int Mode { get; init; }
    public int Start { get; init; }
    public int Length { get; init; }
    public int Count { get; init; }
    public bool Alternating { get; init; }
    public int CrossfadeLength { get; init; }
}

public sealed class NkiMonolithTable
{
    public string FilePath { get; init; } = string.Empty;
    public long FileSectionOffset { get; init; }
    public List<NkiMonolithItem> Items { get; init; } = [];
}

public sealed class NkiMonolithItem
{
    public string Filename { get; init; } = string.Empty;
    public long Offset { get; init; }
    public long Size { get; init; }
}
