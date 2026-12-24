namespace GameShelf.App.Hosting;

/// <summary>
/// Optional Dock renderer contract for desktop-hosted visibility transitions.
/// The host owns HWND input suppression and the native region lifecycle; the renderer owns
/// the visual transition only, so launch presentation (Aurora/launch animation) and the
/// launched game are never cancelled by a reversible activity hide.
/// </summary>
internal interface IDockVisibilityAnimationHost
{
    /// <summary>True while the renderer is animating a visibility transition.</summary>
    bool IsVisibilityAnimationActive { get; }

    /// <summary>True when the renderer is settled visible (IdleVisible), so early-input policy no longer applies.</summary>
    bool IsVisibilityInputReady { get; }

    /// <summary>
    /// Host-approved input gate: true when the renderer is settled visible or in the verified
    /// early-input tail of an approved appearance animation (currently only Glide's 0.90 tail).
    /// Other definitions keep native input blocked until IdleVisible.
    /// </summary>
    bool IsVisibilityInputSafe { get; }

    /// <summary>True when the renderer finished hiding and no pixels are painted.</summary>
    bool IsVisibilityFullyHidden { get; }

    /// <summary>Raised when the renderer's visibility state changes; the host re-syncs input/region.</summary>
    event EventHandler? VisibilityStateChanged;

    /// <summary>
    /// Starts the appearance transition. <paramref name="initialAttach"/> is true for the first
    /// show of a newly attached desktop Dock, where the renderer must place its hidden initial
    /// frame synchronously before the host shows the child.
    /// </summary>
    void BeginAppearance(bool initialAttach);

    /// <summary>
    /// Starts the disappearance transition. Returns false when a launch presentation owns the
    /// scene and the hide is deferred; the host keeps painting with input suppressed and retries
    /// after the next visibility state change.
    /// </summary>
    bool BeginDisappearance();

    /// <summary>Snaps a Dock that is not on screen to the hidden state; <see cref="BeginAppearance"/> brings it back.</summary>
    void PrepareHidden();

    /// <summary>
    /// Forces a settled visible end state immediately (no animation) so the host can either
    /// show a real visible Dock when click-through suppression cannot be established on resume
    /// or fall back through RegionFailed without exposing hidden interactive bounds.
    /// </summary>
    void ShowImmediately();
}
