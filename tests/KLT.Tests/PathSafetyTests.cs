namespace KLT.Tests;

using System.IO;
using KLT.Application.Common;
using Xunit;

public class PathSafetyTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "KLT_PathSafety", "library");
    private static readonly string Sibling = Path.Combine(Path.GetTempPath(), "KLT_PathSafety", "library2");

    [Theory]
    [InlineData("Samples/Kick.ncw", true)]
    [InlineData("Samples/Sub/Deep.wav", true)]
    [InlineData("../evil.txt", false)]
    [InlineData("../../evil.txt", false)]
    [InlineData("Samples/../../evil.txt", false)]
    public void IsWithin_RejectsEscapingPaths(string relative, bool expected)
    {
        string candidate = Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
        Assert.Equal(expected, PathSafety.IsWithin(Root, candidate));
    }

    [Fact]
    public void IsWithin_RejectsSiblingFolderSharingThePrefix()
    {
        Assert.False(PathSafety.IsWithin(Root, Path.Combine(Sibling, "evil.txt")));
    }

    [Fact]
    public void IsWithin_RejectsRootItselfAndEmptyInputs()
    {
        Assert.False(PathSafety.IsWithin(Root, Root));
        Assert.False(PathSafety.IsWithin(string.Empty, Path.Combine(Root, "a.txt")));
        Assert.False(PathSafety.IsWithin(Root, string.Empty));
    }

    [Fact]
    public void IsWithin_AcceptsDirectChildAndIgnoresCase()
    {
        Assert.True(PathSafety.IsWithin(Root, Path.Combine(Root, "a.ncw")));
        Assert.True(PathSafety.IsWithin(Root.ToUpperInvariant(), Path.Combine(Root, "a.ncw")));
    }
}
