namespace KLT.Application.Inspector;

using KLT.Application.Audio;
using KLT.Application.Nki;

public sealed record InspectorProperty(string Key, string Value);

public sealed class InspectorModel
{
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string IconKey { get; init; } = "IconFile";
    public string Category { get; init; } = "General";

    public List<InspectorProperty> Properties { get; init; } = new();

    public AudioMetadata? Audio { get; init; }
    public NkiMetadata? Nki { get; init; }

    public byte[]? PreviewImageData { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }

    public bool HasImagePreview => PreviewImageData != null && PreviewImageData.Length > 0;
    public bool HasAudioDetails => Audio != null;
    public bool HasNkiDetails => Nki != null && Nki.IsRecognized;
}
