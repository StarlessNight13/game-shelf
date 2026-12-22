using System.Windows;
using System.Windows.Media;

namespace GameShelf.App.Presentation.AmbientLighting;

/// <summary>
/// Drives one <see cref="AmbientLightLayer"/> for hover/focus-only Dynamic Ambient
/// Lighting (v1). It owns no timers, idle lighting, artwork fetching or layout:
/// the host arbitrates hover/focus and reports the single active item through
/// <see cref="SetActive"/>, positions the layer anchor with <see cref="SetAnchor"/>
/// and clears the glow when no item is active. Missing, demo and placeholder
/// artwork uses the neutral no-glow fallback.
/// </summary>
public sealed class DynamicAmbientLightController : IDisposable
{
    private readonly record struct ActiveItem(object Key, ImageSource? Artwork, bool IsPlaceholderOrDemo);

    private readonly AmbientLightLayer _layer;
    private readonly AmbientCoverColorSampler _sampler;
    private ActiveItem? _active;
    private AmbientLightOptions _options;
    private bool _disposed;

    public DynamicAmbientLightController(
        AmbientLightLayer layer,
        AmbientLightOptions? options = null,
        AmbientCoverColorSampler? sampler = null)
    {
        _layer = layer ?? throw new ArgumentNullException(nameof(layer));
        _sampler = sampler ?? new AmbientCoverColorSampler();
        _options = (options ?? AmbientLightOptions.Default).Normalize();
        _layer.Options = _options;
    }

    /// <summary>Options applied to the layer; assigned values are normalized.</summary>
    public AmbientLightOptions Options
    {
        get => _options;
        set
        {
            ThrowIfDisposed();
            var wasHighContrast = _options.HighContrast;
            _options = (value ?? AmbientLightOptions.Default).Normalize();
            _layer.Options = _options;
            // High Contrast clears the visual layer but the controller keeps the
            // held item, so lifting High Contrast restores its glow immediately.
            if (wasHighContrast && !_options.HighContrast && _active is { } active)
            {
                Apply(active, animate: false);
            }
        }
    }

    /// <summary>Updates the layer's glow center in layer-local DIPs.</summary>
    public void SetAnchor(Point anchorDip)
    {
        ThrowIfDisposed();
        _layer.SetAnchor(anchorDip);
    }

    /// <summary>
    /// Sets the single active hover/focus item. The host owns arbitration between
    /// hover and focus and reports the winner here. Supply the locally decoded
    /// front-cover bitmap (or null); demo/placeholder art must set
    /// <paramref name="isPlaceholderOrDemo"/> so it uses the no-glow fallback.
    /// Repeating the same key, artwork instance and flag is a no-op; a replaced
    /// bitmap instance is sampled and transitions the glow.
    /// </summary>
    public void SetActive(object key, ImageSource? cover, bool isPlaceholderOrDemo = false)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(key);

        var next = new ActiveItem(key, cover, isPlaceholderOrDemo);
        if (_active is { } current
            && Equals(current.Key, next.Key)
            && ReferenceEquals(current.Artwork, next.Artwork)
            && current.IsPlaceholderOrDemo == next.IsPlaceholderOrDemo)
        {
            return;
        }

        _active = next;
        Apply(next, animate: true);
    }

    /// <summary>Clears the active item and fades the glow out; use animate=false for suspension.</summary>
    public void Clear(bool animate = true)
    {
        if (_disposed) return;
        _active = null;
        _layer.Clear(animate);
    }

    /// <summary>Clears state immediately and releases the layer's active animations.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _active = null;
        _layer.Clear(animate: false);
    }

    private void Apply(ActiveItem item, bool animate)
    {
        if (item.IsPlaceholderOrDemo || item.Artwork is null)
        {
            // Missing, demo and placeholder artwork share the neutral no-glow fallback.
            _layer.Clear(animate);
            return;
        }
        _layer.SetSample(_sampler.GetOrSample(item.Artwork), animate);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
