// Copyright 2026 Charles Lee
// SPDX-License-Identifier: PolyForm-Small-Business-1.0.0

namespace FrameScrub.Core;

/// <summary>Pixel-space crop rectangle within source video coordinates.</summary>
public readonly record struct CropRect(int X, int Y, int Width, int Height)
{
    /// <summary>Whether the rectangle has positive dimensions.</summary>
    public bool IsValid => X >= 0 && Y >= 0 && Width > 0 && Height > 0;

    /// <summary>
    /// Clamps this rectangle into <c>[0, videoWidth) x [0, videoHeight)</c>, preserving at least
    /// 1 pixel on each axis (or 2 when <paramref name="forceEven"/> is true and the video allows it).
    /// Returns <see langword="null"/> if the video bounds are non-positive.
    /// </summary>
    public CropRect? ClampTo(int videoWidth, int videoHeight, bool forceEven = false)
    {
        if (videoWidth <= 0 || videoHeight <= 0)
            return null;

        int minW = forceEven && videoWidth >= 2 ? 2 : 1;
        int minH = forceEven && videoHeight >= 2 ? 2 : 1;

        int w = Math.Clamp(Width, minW, videoWidth);
        int h = Math.Clamp(Height, minH, videoHeight);
        if (forceEven)
        {
            if (w > 2 && (w & 1) != 0) w--;
            if (h > 2 && (h & 1) != 0) h--;
        }

        int x = Math.Clamp(X, 0, videoWidth - w);
        int y = Math.Clamp(Y, 0, videoHeight - h);
        if (forceEven)
        {
            if ((x & 1) != 0 && x > 0) x--;
            if ((y & 1) != 0 && y > 0) y--;
        }

        return new CropRect(x, y, w, h);
    }

    /// <summary>Creates a centered crop of the requested size, clamped to video bounds.</summary>
    public static CropRect? Center(int videoWidth, int videoHeight, int cropWidth, int cropHeight, bool forceEven = false)
    {
        if (videoWidth <= 0 || videoHeight <= 0 || cropWidth <= 0 || cropHeight <= 0)
            return null;

        int w = Math.Min(cropWidth, videoWidth);
        int h = Math.Min(cropHeight, videoHeight);
        int x = (videoWidth - w) / 2;
        int y = (videoHeight - h) / 2;
        return new CropRect(x, y, w, h).ClampTo(videoWidth, videoHeight, forceEven);
    }

    /// <summary>
    /// Creates a crop from normalized <c>[0, 1]</c> coordinates relative to the video bounds.
    /// </summary>
    public static CropRect? FromNormalized(
        int videoWidth,
        int videoHeight,
        double normX,
        double normY,
        double normW,
        double normH,
        bool forceEven = false)
    {
        if (videoWidth <= 0 || videoHeight <= 0)
            return null;
        if (!double.IsFinite(normX) || !double.IsFinite(normY)
            || !double.IsFinite(normW) || !double.IsFinite(normH))
            return null;
        if (normW <= 0 || normH <= 0)
            return null;

        int x = (int)Math.Round(normX * videoWidth);
        int y = (int)Math.Round(normY * videoHeight);
        int w = (int)Math.Round(normW * videoWidth);
        int h = (int)Math.Round(normH * videoHeight);
        return new CropRect(x, y, Math.Max(1, w), Math.Max(1, h)).ClampTo(videoWidth, videoHeight, forceEven);
    }

    /// <summary>Parses pixel rect syntax <c>x,y,w,h</c>.</summary>
    public static bool TryParseRect(string? text, out CropRect rect)
    {
        rect = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
            return false;

        if (!int.TryParse(parts[0], out int x)
            || !int.TryParse(parts[1], out int y)
            || !int.TryParse(parts[2], out int w)
            || !int.TryParse(parts[3], out int h))
            return false;

        if (w <= 0 || h <= 0)
            return false;

        rect = new CropRect(x, y, w, h);
        return true;
    }

    /// <summary>Parses center-crop size syntax <c>WxH</c>.</summary>
    public static bool TryParseSize(string? text, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split(['x', 'X'], StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
            return false;

        if (!int.TryParse(parts[0], out width) || !int.TryParse(parts[1], out height))
            return false;

        return width > 0 && height > 0;
    }

    /// <summary>Parses normalized rect syntax <c>x,y,w,h</c> in floating point.</summary>
    public static bool TryParseNormalized(string? text, out double x, out double y, out double w, out double h)
    {
        x = y = w = h = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 4)
            return false;

        var style = System.Globalization.NumberStyles.Float;
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (!double.TryParse(parts[0], style, culture, out x)
            || !double.TryParse(parts[1], style, culture, out y)
            || !double.TryParse(parts[2], style, culture, out w)
            || !double.TryParse(parts[3], style, culture, out h))
            return false;

        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h))
            return false;

        return w > 0 && h > 0;
    }

    public override string ToString() => $"{X},{Y},{Width},{Height}";
}

/// <summary>Aspect-preserving downsampling configuration.</summary>
public sealed record DownsampleSpec(
    double? Scale = null,
    int? MaxWidth = null,
    int? MaxHeight = null,
    bool ForceEven = true)
{
    public bool IsIdentity =>
        (Scale is null || Scale.Value >= 1.0)
        && MaxWidth is null
        && MaxHeight is null;

    /// <summary>Validates that supplied numeric fields are positive and finite.</summary>
    public string? Validate()
    {
        if (Scale is { } s && (!double.IsFinite(s) || s <= 0 || s > 1.0))
            return "Scale must be a finite number in (0, 1].";
        if (MaxWidth is { } mw && mw <= 0)
            return "MaxWidth must be positive.";
        if (MaxHeight is { } mh && mh <= 0)
            return "MaxHeight must be positive.";
        return null;
    }

    public static DownsampleSpec FromScale(double scale, bool forceEven = true) =>
        new(Scale: scale, ForceEven: forceEven);

    public static DownsampleSpec FromMaxBounds(int? maxWidth, int? maxHeight, bool forceEven = true) =>
        new(MaxWidth: maxWidth, MaxHeight: maxHeight, ForceEven: forceEven);
}

/// <summary>Integer pixel dimensions.</summary>
public readonly record struct PixelSize(int Width, int Height);

/// <summary>Pure crop + aspect-preserving downsample geometry calculations.</summary>
public static class FrameGeometry
{
    /// <summary>
    /// Computes the final output frame dimensions after applying an optional crop and optional
    /// downsample specification. Never upscales beyond the cropped size.
    /// </summary>
    public static PixelSize ComputeOutputSize(
        int sourceWidth,
        int sourceHeight,
        CropRect? crop,
        DownsampleSpec? downsample)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return new PixelSize(0, 0);

        bool forceEven = downsample?.ForceEven ?? false;
        var effectiveCrop = crop?.ClampTo(sourceWidth, sourceHeight, forceEven)
            ?? new CropRect(0, 0, sourceWidth, sourceHeight);

        int baseW = effectiveCrop.Width;
        int baseH = effectiveCrop.Height;
        if (downsample is null || downsample.IsIdentity)
            return new PixelSize(baseW, baseH);

        double factor = 1.0;
        if (downsample.Scale is { } s && double.IsFinite(s) && s > 0)
            factor = Math.Min(factor, s);
        if (downsample.MaxWidth is { } mw && mw > 0)
            factor = Math.Min(factor, (double)mw / baseW);
        if (downsample.MaxHeight is { } mh && mh > 0)
            factor = Math.Min(factor, (double)mh / baseH);

        int outW = Math.Max(1, (int)Math.Round(baseW * factor));
        int outH = Math.Max(1, (int)Math.Round(baseH * factor));

        if (downsample.ForceEven)
        {
            outW = MakeEvenDown(outW, baseW);
            outH = MakeEvenDown(outH, baseH);
        }

        outW = Math.Clamp(outW, 1, baseW);
        outH = Math.Clamp(outH, 1, baseH);
        return new PixelSize(outW, outH);
    }

    private static int MakeEvenDown(int value, int max)
    {
        if (max < 2)
            return Math.Max(1, value);
        int clamped = Math.Clamp(value, 2, max);
        return (clamped & 1) != 0 ? clamped - 1 : clamped;
    }

    /// <summary>
    /// Computes the fitted rectangle where a video of <paramref name="videoWidth"/> x
    /// <paramref name="videoHeight"/> renders inside a viewport of
    /// <paramref name="viewportWidth"/> x <paramref name="viewportHeight"/> with letterboxing.
    /// </summary>
    public static (double X, double Y, double Width, double Height) ComputeFitRect(
        double viewportWidth,
        double viewportHeight,
        int videoWidth,
        int videoHeight)
    {
        if (viewportWidth <= 0 || viewportHeight <= 0 || videoWidth <= 0 || videoHeight <= 0)
            return (0, 0, 0, 0);

        double scale = Math.Min(viewportWidth / videoWidth, viewportHeight / videoHeight);
        double w = videoWidth * scale;
        double h = videoHeight * scale;
        double x = (viewportWidth - w) / 2.0;
        double y = (viewportHeight - h) / 2.0;
        return (x, y, w, h);
    }
}
