// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

using System.Runtime.InteropServices;
using FrameFlow.Media;
using FrameScrub.Core;
using SkiaSharp;

namespace FrameScrub.Media;

/// <summary>A processed contact-sheet tile ready for compositing.</summary>
public sealed record ContactSheetEntry(
    int Index,
    TimeSpan Timestamp,
    SKBitmap Bitmap);

/// <summary>Result of cropping and downsampling one decoded frame.</summary>
public readonly record struct ProcessedFrame(
    SKBitmap Bitmap,
    int SourceWidth,
    int SourceHeight,
    int CroppedWidth,
    int CroppedHeight,
    int OutputWidth,
    int OutputHeight) : IDisposable
{
    public void Dispose() => Bitmap.Dispose();
}

/// <summary>Native C# crop, aspect-preserving downsample, image encoding, and contact-sheet compositor.</summary>
public static class FrameProcessing
{
    /// <summary>
    /// Converts a CPU <see cref="IVideoFrame"/> to a cropped and downsampled <see cref="SKBitmap"/>.
    /// Caller owns the returned bitmap.
    /// </summary>
    public static ProcessedFrame CropAndScale(
        IVideoFrame frame,
        CropRect? crop,
        DownsampleSpec? downsample)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var cpu = frame.ToCpu();
        int srcW = cpu.Width;
        int srcH = cpu.Height;

        bool forceEven = downsample?.ForceEven ?? false;
        var effectiveCrop = crop?.ClampTo(srcW, srcH, forceEven) ?? new CropRect(0, 0, srcW, srcH);
        var outSize = FrameGeometry.ComputeOutputSize(srcW, srcH, effectiveCrop, downsample);

        using var sourceBitmap = CreateSourceBitmap(cpu, frame.Format);
        var info = new SKImageInfo(outSize.Width, outSize.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var dest = new SKBitmap(info);
        using (var canvas = new SKCanvas(dest))
        {
            var srcRect = new SKRect(
                effectiveCrop.X,
                effectiveCrop.Y,
                effectiveCrop.X + effectiveCrop.Width,
                effectiveCrop.Y + effectiveCrop.Height);
            var dstRect = new SKRect(0, 0, outSize.Width, outSize.Height);
            using var sourceImage = SKImage.FromBitmap(sourceBitmap);
            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            canvas.DrawImage(sourceImage, srcRect, dstRect, sampling, paint: null);
        }

        return new ProcessedFrame(
            Bitmap: dest,
            SourceWidth: srcW,
            SourceHeight: srcH,
            CroppedWidth: effectiveCrop.Width,
            CroppedHeight: effectiveCrop.Height,
            OutputWidth: outSize.Width,
            OutputHeight: outSize.Height);
    }

    private static SKBitmap CreateSourceBitmap(CpuFrameData cpu, PixelFormat format)
    {
        var colorType = format switch
        {
            PixelFormat.Bgra32 => SKColorType.Bgra8888,
            PixelFormat.Rgba32 => SKColorType.Rgba8888,
            _ => throw new NotSupportedException($"Unsupported CPU pixel format for image export: {format}."),
        };

        var info = new SKImageInfo(cpu.Width, cpu.Height, colorType, SKAlphaType.Opaque);
        var bitmap = new SKBitmap(info);
        var srcSpan = cpu.PlaneY.Span;
        int rowBytes = cpu.Width * 4;
        nint dstPtr = bitmap.GetPixels();
        int dstStride = bitmap.RowBytes;

        for (int y = 0; y < cpu.Height; y++)
        {
            int srcOffset = y * cpu.StrideY;
            var row = srcSpan.Slice(srcOffset, rowBytes);
            Marshal.Copy(row.ToArray(), 0, dstPtr + (y * dstStride), rowBytes);
        }

        return bitmap;
    }

    /// <summary>Encodes a bitmap as PNG or JPEG bytes.</summary>
    public static byte[] Encode(SKBitmap bitmap, string format, int quality = 90)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        var (encodedFormat, q) = ResolveFormat(format, quality);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(encodedFormat, q)
            ?? throw new InvalidOperationException($"SkiaSharp failed to encode image as {format}.");
        return data.ToArray();
    }

    /// <summary>Writes a bitmap to disk as PNG or JPEG and returns the byte count.</summary>
    public static long SaveToFile(SKBitmap bitmap, string outPath, string format, int quality = 90)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outPath);
        string full = Path.GetFullPath(outPath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        byte[] bytes = Encode(bitmap, format, quality);
        File.WriteAllBytes(full, bytes);
        return bytes.LongLength;
    }

    /// <summary>Normalizes a format name or file extension to an <see cref="SKEncodedImageFormat"/>.</summary>
    public static (SKEncodedImageFormat Format, int Quality) ResolveFormat(string? format, int quality)
    {
        string f = (format ?? "png").Trim().TrimStart('.').ToLowerInvariant();
        int clamped = Math.Clamp(quality, 1, 100);
        return f switch
        {
            "jpg" or "jpeg" => (SKEncodedImageFormat.Jpeg, clamped),
            _ => (SKEncodedImageFormat.Png, 100),
        };
    }

    /// <summary>Normalizes extension string (<c>png</c> or <c>jpg</c>).</summary>
    public static string NormalizeExtension(string? format) =>
        (format ?? "png").Trim().TrimStart('.').ToLowerInvariant() is "jpg" or "jpeg" ? "jpg" : "png";

    /// <summary>Composites multiple tiles into a single contact-sheet bitmap.</summary>
    public static SKBitmap RenderContactSheet(IReadOnlyList<ContactSheetEntry> entries, ContactSheetSpec spec)
    {
        ArgumentNullException.ThrowIfNull(entries);
        int frameW = entries.Count > 0 ? entries[0].Bitmap.Width : 320;
        int frameH = entries.Count > 0 ? entries[0].Bitmap.Height : 180;

        var layout = FrameSamplePlan.ComputeContactSheetLayout(entries.Count, frameW, frameH, spec);
        var info = new SKImageInfo(layout.CanvasWidth, layout.CanvasHeight, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var sheet = new SKBitmap(info);

        using var canvas = new SKCanvas(sheet);
        canvas.Clear(new SKColor(24, 27, 33));

        using var borderPaint = new SKPaint
        {
            Color = new SKColor(58, 64, 76),
            Style = SKPaintStyle.Stroke,
            StrokeWidth = 1,
            IsAntialias = false,
        };
        using var labelPaint = new SKPaint
        {
            Color = new SKColor(228, 231, 236),
            IsAntialias = true,
        };
        using var typeface = SKTypeface.FromFamilyName("Cascadia Mono") ?? SKTypeface.Default;
        using var font = new SKFont(typeface, 12);
        var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);

        for (int i = 0; i < entries.Count && i < layout.Tiles.Length; i++)
        {
            var entry = entries[i];
            var tile = layout.Tiles[i];
            var dstRect = new SKRect(tile.X, tile.Y, tile.X + tile.Width, tile.Y + tile.Height);
            using (var img = SKImage.FromBitmap(entry.Bitmap))
            {
                canvas.DrawImage(img, dstRect, sampling, paint: null);
            }
            canvas.DrawRect(dstRect, borderPaint);

            if (spec.BurnTimestamps)
            {
                string label = $"#{entry.Index:000}  {TimeFormat.FormatCompact(entry.Timestamp)}";
                canvas.DrawText(label, tile.X + 2, tile.Y + tile.Height + 15, SKTextAlign.Left, font, labelPaint);
            }
        }

        return sheet;
    }
}
