namespace GameShelf.Core.Artwork;

public readonly record struct ArtworkCropLayout(
    double ScaledWidth,
    double ScaledHeight,
    double ImageLeft,
    double ImageTop,
    double OverhangX,
    double OverhangY,
    double ViewboxX,
    double ViewboxY,
    double ViewboxWidth,
    double ViewboxHeight)
{
    public bool CanPanX => OverhangX > 0.5;
    public bool CanPanY => OverhangY > 0.5;
}

/// <summary>Normalized non-destructive pan/zoom crop state for artwork faces.</summary>
public sealed record ArtworkCrop(double OffsetX = ArtworkCrop.DefaultOffset, double OffsetY = ArtworkCrop.DefaultOffset, double Zoom = ArtworkCrop.MinimumZoom)
{
    public const double DefaultOffset = 0.5;
    public const double MinimumZoom = 1.0;
    public const double MaximumZoom = 4.0;
    private const double Tolerance = 1e-4;

    public static ArtworkCrop Default { get; } = new(DefaultOffset, DefaultOffset, MinimumZoom);

    public bool IsDefault =>
        Math.Abs(OffsetX - DefaultOffset) <= Tolerance
        && Math.Abs(OffsetY - DefaultOffset) <= Tolerance
        && Math.Abs(Zoom - MinimumZoom) <= Tolerance;

    public bool IsValid =>
        double.IsFinite(OffsetX) && OffsetX is >= 0.0 and <= 1.0
        && double.IsFinite(OffsetY) && OffsetY is >= 0.0 and <= 1.0
        && double.IsFinite(Zoom) && Zoom is >= MinimumZoom and <= MaximumZoom;

    public ArtworkCrop Clamp() => new(
        double.IsFinite(OffsetX) ? Math.Clamp(OffsetX, 0.0, 1.0) : DefaultOffset,
        double.IsFinite(OffsetY) ? Math.Clamp(OffsetY, 0.0, 1.0) : DefaultOffset,
        double.IsFinite(Zoom) ? Math.Clamp(Zoom, MinimumZoom, MaximumZoom) : MinimumZoom);

    public ArtworkCrop? NormalizeOrNull()
    {
        var clamped = Clamp();
        return clamped.IsDefault ? null : clamped;
    }

    public bool RoughlyEquals(ArtworkCrop? other)
    {
        var left = NormalizeOrNull() ?? Default;
        var right = other?.NormalizeOrNull() ?? Default;
        return Math.Abs(left.OffsetX - right.OffsetX) <= Tolerance
            && Math.Abs(left.OffsetY - right.OffsetY) <= Tolerance
            && Math.Abs(left.Zoom - right.Zoom) <= Tolerance;
    }

    public ArtworkCropLayout ComputeLayout(double imageWidth, double imageHeight, double viewportWidth, double viewportHeight)
    {
        if (!HasPositiveDimensions(imageWidth, imageHeight, viewportWidth, viewportHeight))
        {
            var safeW = double.IsFinite(viewportWidth) && viewportWidth > 0 ? viewportWidth : 0.0;
            var safeH = double.IsFinite(viewportHeight) && viewportHeight > 0 ? viewportHeight : 0.0;
            return new(safeW, safeH, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 1.0);
        }

        var crop = Clamp();
        var baseScale = Math.Max(viewportWidth / imageWidth, viewportHeight / imageHeight);
        var scaledWidth = imageWidth * baseScale * crop.Zoom;
        var scaledHeight = imageHeight * baseScale * crop.Zoom;
        var overhangX = Math.Max(0.0, scaledWidth - viewportWidth);
        var overhangY = Math.Max(0.0, scaledHeight - viewportHeight);
        var imageLeft = -crop.OffsetX * overhangX;
        var imageTop = -crop.OffsetY * overhangY;
        var viewboxWidth = Math.Clamp(viewportWidth / scaledWidth, 0.0, 1.0);
        var viewboxHeight = Math.Clamp(viewportHeight / scaledHeight, 0.0, 1.0);
        var viewboxX = Math.Clamp(crop.OffsetX * (1.0 - viewboxWidth), 0.0, 1.0 - viewboxWidth);
        var viewboxY = Math.Clamp(crop.OffsetY * (1.0 - viewboxHeight), 0.0, 1.0 - viewboxHeight);
        return new(scaledWidth, scaledHeight, imageLeft, imageTop, overhangX, overhangY, viewboxX, viewboxY, viewboxWidth, viewboxHeight);
    }

    public ArtworkCrop PanBy(double deltaX, double deltaY, double imageWidth, double imageHeight, double viewportWidth, double viewportHeight)
    {
        var layout = ComputeLayout(imageWidth, imageHeight, viewportWidth, viewportHeight);
        var safeDx = double.IsFinite(deltaX) ? deltaX : 0.0;
        var safeDy = double.IsFinite(deltaY) ? deltaY : 0.0;
        var nextLeft = Math.Clamp(layout.ImageLeft + safeDx, -layout.OverhangX, 0.0);
        var nextTop = Math.Clamp(layout.ImageTop + safeDy, -layout.OverhangY, 0.0);
        var offsetX = layout.OverhangX > 1e-6 ? -nextLeft / layout.OverhangX : DefaultOffset;
        var offsetY = layout.OverhangY > 1e-6 ? -nextTop / layout.OverhangY : DefaultOffset;
        return new ArtworkCrop(offsetX, offsetY, Clamp().Zoom).Clamp();
    }

    public ArtworkCrop WithZoom(double newZoom, double imageWidth, double imageHeight, double viewportWidth, double viewportHeight)
    {
        var clamped = Clamp();
        var clampedZoom = Math.Clamp(double.IsFinite(newZoom) ? newZoom : MinimumZoom, MinimumZoom, MaximumZoom);
        if (!HasPositiveDimensions(imageWidth, imageHeight, viewportWidth, viewportHeight))
            return new ArtworkCrop(clamped.OffsetX, clamped.OffsetY, clampedZoom).Clamp();

        var oldLayout = clamped.ComputeLayout(imageWidth, imageHeight, viewportWidth, viewportHeight);
        var centerU = oldLayout.ViewboxX + oldLayout.ViewboxWidth * 0.5;
        var centerV = oldLayout.ViewboxY + oldLayout.ViewboxHeight * 0.5;
        var baseScale = Math.Max(viewportWidth / imageWidth, viewportHeight / imageHeight);
        var newScaledWidth = imageWidth * baseScale * clampedZoom;
        var newScaledHeight = imageHeight * baseScale * clampedZoom;
        var newViewboxWidth = Math.Clamp(viewportWidth / newScaledWidth, 0.0, 1.0);
        var newViewboxHeight = Math.Clamp(viewportHeight / newScaledHeight, 0.0, 1.0);
        var slackX = 1.0 - newViewboxWidth;
        var slackY = 1.0 - newViewboxHeight;
        var newViewboxX = Math.Clamp(centerU - newViewboxWidth * 0.5, 0.0, slackX);
        var newViewboxY = Math.Clamp(centerV - newViewboxHeight * 0.5, 0.0, slackY);
        var newOffsetX = slackX > 1e-9 ? newViewboxX / slackX : DefaultOffset;
        var newOffsetY = slackY > 1e-9 ? newViewboxY / slackY : DefaultOffset;
        return new ArtworkCrop(newOffsetX, newOffsetY, clampedZoom).Clamp();
    }

    private static bool HasPositiveDimensions(double imageWidth, double imageHeight, double viewportWidth, double viewportHeight) =>
        double.IsFinite(imageWidth) && imageWidth > 0.0
        && double.IsFinite(imageHeight) && imageHeight > 0.0
        && double.IsFinite(viewportWidth) && viewportWidth > 0.0
        && double.IsFinite(viewportHeight) && viewportHeight > 0.0;
}
