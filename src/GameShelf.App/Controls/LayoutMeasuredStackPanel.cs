using System.Windows;
using System.Windows.Controls;
using GameShelf.App.Presentation;

namespace GameShelf.App.Controls;

/// <summary>StackPanel with optional, compile-time-gated layout timing for the perf harness.</summary>
public sealed class LayoutMeasuredStackPanel : StackPanel
{
    public string DiagnosticRole { get; set; } = string.Empty;

#if GAMESHELF_PERFORMANCE_DIAGNOSTICS
    protected override Size MeasureOverride(Size availableSize)
    {
        var startedAt = AnimationLayoutDiagnostics.BeginOperation();
        try { return base.MeasureOverride(availableSize); }
        finally { AnimationLayoutDiagnostics.RecordPanelMeasure(DiagnosticRole, startedAt); }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var startedAt = AnimationLayoutDiagnostics.BeginOperation();
        try { return base.ArrangeOverride(finalSize); }
        finally { AnimationLayoutDiagnostics.RecordPanelArrange(DiagnosticRole, startedAt); }
    }
#endif
}
