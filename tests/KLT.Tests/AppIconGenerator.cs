namespace KLT.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xunit;

public class AppIconGenerator
{
    [Fact(Skip = "Manual icon generator utility")]
    public void GenerateApplicationIconFile()
    {
        string? projectRoot = FindProjectRoot();
        Assert.NotNull(projectRoot);

        string resourcesDir = Path.Combine(projectRoot, "src", "KLT.App", "Resources");
        Directory.CreateDirectory(resourcesDir);
        string icoPath = Path.Combine(resourcesDir, "app.ico");

        var thread = new Thread(() =>
        {
            GenerateIco(icoPath);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(File.Exists(icoPath));
        var fileInfo = new FileInfo(icoPath);
        Assert.True(fileInfo.Length > 1000);
    }

    private static void GenerateIco(string targetIcoPath)
    {
        int[] sizes = [256, 128, 64, 48, 32, 16];
        var pngDataList = new List<(int Size, byte[] PngBytes)>();

        foreach (int size in sizes)
        {
            byte[] png = RenderIconToPng(size);
            pngDataList.Add((size, png));
        }

        using var fs = new FileStream(targetIcoPath, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        // ICONDIR header
        bw.Write((ushort)0); // Reserved
        bw.Write((ushort)1); // Type 1 = ICO
        bw.Write((ushort)pngDataList.Count);

        // Header entries offset calculation: 6 + (16 * count)
        uint currentOffset = (uint)(6 + (16 * pngDataList.Count));

        // ICONDIRENTRY for each size
        foreach (var (size, png) in pngDataList)
        {
            bw.Write((byte)(size >= 256 ? 0 : size)); // Width
            bw.Write((byte)(size >= 256 ? 0 : size)); // Height
            bw.Write((byte)0);                       // Color count (0 = 256+ colors)
            bw.Write((byte)0);                       // Reserved
            bw.Write((ushort)1);                     // Color planes
            bw.Write((ushort)32);                    // Bits per pixel
            bw.Write((uint)png.Length);              // Size of image data
            bw.Write(currentOffset);                 // Offset of image data

            currentOffset += (uint)png.Length;
        }

        // Write PNG payloads
        foreach (var (_, png) in pngDataList)
        {
            bw.Write(png);
        }
    }

    private static byte[] RenderIconToPng(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Dark Background rounded square (Kontakt 8 Studio hardware aesthetics)
            double radius = size * 0.18;
            var bgBrush = new SolidColorBrush(Color.FromRgb(0x18, 0x19, 0x1E));
            var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(0x38, 0x3A, 0x46)), Math.Max(1.0, size * 0.025));

            var bgRect = new Rect(size * 0.04, size * 0.04, size * 0.92, size * 0.92);
            dc.DrawRoundedRectangle(bgBrush, borderPen, bgRect, radius, radius);

            // Subtle top-right accent indicator (Kontakt orange hardware badge)
            if (size >= 32)
            {
                double cornerBadge = size * 0.14;
                var accentBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0x4E, 0x0B));
                var cornerRect = new Rect(size * 0.96 - cornerBadge, size * 0.04, cornerBadge, cornerBadge);
                dc.DrawRoundedRectangle(accentBrush, null, cornerRect, radius * 0.5, radius * 0.5);
            }

            // KLT Brand Typography
            double fontSize = size * 0.31;
            var formattedText = new FormattedText(
                "KLT",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Black, Arial Black, Trebuchet MS"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal),
                fontSize,
                Brushes.White,
                96.0);

            double textX = (size - formattedText.Width) / 2.0;
            double textY = (size * 0.44) - (formattedText.Height / 2.0);
            dc.DrawText(formattedText, new Point(textX, textY));

            // Minimalist Kontakt 8 status strip underneath
            double stripY = textY + formattedText.Height + (size * 0.04);
            double stripHeight = Math.Max(1.5, size * 0.048);
            double totalStripWidth = size * 0.50;
            double stripX = (size - totalStripWidth) / 2.0;

            double accentWidth = totalStripWidth * 0.72;
            double gap = size * 0.035;
            double mutedWidth = totalStripWidth - accentWidth - gap;

            var orangeBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0x4E, 0x0B));
            var mutedBrush = new SolidColorBrush(Color.FromRgb(0x70, 0x73, 0x82));

            double stripRadius = stripHeight / 2.0;
            dc.DrawRoundedRectangle(orangeBrush, null, new Rect(stripX, stripY, accentWidth, stripHeight), stripRadius, stripRadius);
            dc.DrawRoundedRectangle(mutedBrush, null, new Rect(stripX + accentWidth + gap, stripY, mutedWidth, stripHeight), stripRadius, stripRadius);
        }

        var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static string? FindProjectRoot()
    {
        string? current = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(current))
        {
            if (File.Exists(Path.Combine(current, "KLT.slnx")) ||
                File.Exists(Path.Combine(current, "src", "KLT.App", "KLT.App.csproj")))
            {
                return current;
            }
            var parent = Directory.GetParent(current);
            if (parent == null) break;
            current = parent.FullName;
        }
        return Directory.GetCurrentDirectory();
    }
}
