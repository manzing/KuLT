namespace KLT.Tests;

using System.IO;
using Path = System.IO.Path;
using KLT.Application.Explorer;
using Xunit;

public class ExplorerTests
{
    private static readonly string TestSamplesDir =
        Environment.GetEnvironmentVariable("KULT_TEST_SAMPLES") ?? string.Empty;

    [Fact]
    public async Task CanListPhysicalDirectoryItems()
    {
        if (!Directory.Exists(TestSamplesDir)) return;

        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation { DiskPath = TestSamplesDir });

        var items = await service.GetCurrentItemsAsync();

        Assert.NotEmpty(items);
        Assert.Contains(items, i => i.Name.EndsWith(".nicnt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(items, i => i.Name.EndsWith(".nkr", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(items, i => i.Name.EndsWith(".nkx", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task CanOpenNicntArchiveVirtually()
    {
        string nicntPath = Path.Combine(TestSamplesDir, "Brass Ensemble.nicnt");
        if (!File.Exists(nicntPath)) return;

        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation { DiskPath = nicntPath, VirtualSubPath = string.Empty });

        var items = await service.GetCurrentItemsAsync();

        Assert.NotEmpty(items);
        Assert.True(items.All(i => i.IsVirtual));
        Assert.NotNull(service.CurrentArchive);
    }

    [Fact]
    public async Task CanOpenNkrArchiveVirtuallyAndNavigateSubfolders()
    {
        string nkrPath = Path.Combine(TestSamplesDir, "Bawu.nkr");
        if (!File.Exists(nkrPath)) return;

        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation { DiskPath = nkrPath, VirtualSubPath = string.Empty });

        var rootItems = await service.GetCurrentItemsAsync();
        Assert.NotEmpty(rootItems);

        // Find a virtual directory inside the NKR
        var virtualDir = rootItems.FirstOrDefault(i => i.Kind == ItemKind.VirtualDirectory);
        if (virtualDir != null)
        {
            service.NavigateTo(new NavigationLocation
            {
                DiskPath = nkrPath,
                VirtualSubPath = virtualDir.VirtualPath
            });

            var subItems = await service.GetCurrentItemsAsync();
            Assert.NotEmpty(subItems);

            // Go up returns to root of archive
            bool wentUp = service.GoUp();
            Assert.True(wentUp);
            Assert.Equal(nkrPath, service.CurrentLocation.DiskPath);
            Assert.True(string.IsNullOrEmpty(service.CurrentLocation.VirtualSubPath));
        }
    }

    [Fact]
    public void BreadcrumbsReflectVirtualPathCorrectly()
    {
        string nicntPath = Path.Combine(TestSamplesDir, "Brass Ensemble.nicnt");

        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation
        {
            DiskPath = nicntPath,
            VirtualSubPath = "Resources/Pictures"
        });

        var breadcrumbs = service.GetBreadcrumbs();
        Assert.NotEmpty(breadcrumbs);

        Assert.Contains(breadcrumbs, b => b.Label == "Brass Ensemble.nicnt" && b.IsArchive);
        Assert.Contains(breadcrumbs, b => b.Label == "Resources" && b.IsVirtual);
        Assert.Contains(breadcrumbs, b => b.Label == "Pictures" && b.IsVirtual && b.IsCurrent);
    }

    [Fact]
    public async Task CanOpenNkxArchiveVirtuallyAndNavigateHistory()
    {
        string nkxPath = Path.Combine(TestSamplesDir, "The Pulse_1.nkx");
        if (!File.Exists(nkxPath)) return;

        using var service = new ExplorerService();
        service.NavigateTo(new NavigationLocation { DiskPath = TestSamplesDir });
        var diskItems = await service.GetCurrentItemsAsync();
        Assert.NotEmpty(diskItems);

        // Navigate inside NKX
        service.NavigateTo(new NavigationLocation { DiskPath = nkxPath, VirtualSubPath = string.Empty });
        var nkxItems = await service.GetCurrentItemsAsync();
        Assert.NotEmpty(nkxItems);
        Assert.NotNull(service.CurrentArchive);
        Assert.True(service.CanGoBack);

        // Go Back returns to disk folder
        bool wentBack = service.GoBack();
        Assert.True(wentBack);
        Assert.Equal(TestSamplesDir, service.CurrentLocation.DiskPath);
        Assert.True(service.CanGoForward);

        // Go Forward returns inside NKX
        bool wentForward = service.GoForward();
        Assert.True(wentForward);
        Assert.Equal(nkxPath, service.CurrentLocation.DiskPath);
    }
}
