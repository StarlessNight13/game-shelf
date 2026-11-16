using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GameShelf.App.Presentation;
using GameShelf.App.Views;
using GameShelf.Core.Catalog;

namespace GameShelf.App.SmokeTests;

internal static partial class Program
{
    private static async Task CheckBubbleAsync()
    {
        foreach (var appearance in Enum.GetValues<GameShelf.Core.Settings.BubbleAppearance>())
        foreach (var count in new[] { 0, 1, 6, 7, 19, 100, 500 })
        {
            var points = BubbleLayout.IconCenters(count, appearance);
            Require(points.Count == count && points.Distinct().Count() == count, "Orbit omitted or duplicated games.");
            var size = BubbleLayout.ContentSize(count, appearance);
            var cell = BubbleLayout.CellGeometry(BubbleMetrics.IconDiameter, appearance);
            for (var i = 0; i < points.Count; i++)
            {
                Require(Math.Abs(points[i].X) + 24 <= size.Width / 2 && Math.Abs(points[i].Y) + 24 <= size.Height / 2, "Cell outside content.");
                var first = cell.Clone(); first.Transform = new TranslateTransform(points[i].X, points[i].Y);
                var origin = cell.Clone();
                Require(Geometry.Combine(first, origin, GeometryCombineMode.Intersect, null).GetArea() < 0.01, "Cell overlaps launcher.");
                for (var j = 0; j < i; j++)
                {
                    var second = cell.Clone(); second.Transform = new TranslateTransform(points[j].X, points[j].Y);
                    Require(Geometry.Combine(first, second, GeometryCombineMode.Intersect, null).GetArea() < 0.01, "Cells overlap.");
                }
            }
            Require(points.SequenceEqual(BubbleLayout.IconCenters(count + 1, appearance).Take(count)), "Adding a game moved stationary cells.");
        }
        Require(BubbleLayout.IconCenters(6, GameShelf.Core.Settings.BubbleAppearance.Hexagon).All(p => Math.Abs(((Vector)p).Length - (24 + 4 / Math.Sqrt(3)) * Math.Sqrt(3)) < 0.001), "First hex shell is not six close neighbors.");
        Console.WriteLine("PASS: stationary rings/honeycomb: coverage, stability, containment and non-overlap.");

        // WPF interaction checks.
        var window = new Window
        {
            Title = "Bubble smoke checks",
            Width = 304,
            Height = 336,
            Background = new SolidColorBrush(Color.FromRgb(32, 37, 44))
        };
        var view = new ActionBubbleView { Width = 304, Height = 336 };
        window.Content = view;
        try
        {
            window.Show();
            await UntilAsync(() => view.IsLoaded);
            await Task.Delay(50);
            window.UpdateLayout();

            var games = await new DemoGameLibrarySource().ScanAsync();
            var nine = Enumerable.Range(1, 9).Select(i => new GameEntry($"b-{i}", $"Game {i}", "STEAM", "#384F63", IsDemo: true)).ToList();

            // 7. Collapsed bounds only main button; expanded includes icons.
            {
                view.SetGames(games);
                window.UpdateLayout();
                Require(!view.IsExpanded, "View should start collapsed.");
                var collapsed = view.GetInteractiveBounds();
                Require(collapsed.Count == 1, $"Collapsed bounds count {collapsed.Count}, expected 1.");
                view.SetExpanded(true);
                await Task.Delay(50);
                window.UpdateLayout();
                var expanded = view.GetInteractiveBounds();
                Require(expanded.Count >= 1 + games.Count, $"Expanded bounds count {expanded.Count}, expected at least {1 + games.Count}.");
                Require(expanded.All(r => !(r.Width > 250 && r.Height > 250)), "Empty ring square present in interactive bounds.");
                Console.WriteLine("PASS: BubbleChecks WPF #7 bounds.");
            }

            // The main bubble opens on hover and on a clean pointer release; a click keeps it open.
            {
                view.SetExpanded(false);
                window.UpdateLayout();
                var main = (Button)view.FindName("MainButton")!;
                main.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.MouseEnterEvent });
                window.UpdateLayout();
                Require(view.IsExpanded, "Hovering the main bubble did not open the ring.");
                Require(Descendants<Button>(view).Any(b => b.DataContext is GameCasePresentation),
                    "Hovering did not reveal the game icons.");

                view.SetExpanded(false);
                main.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
                window.UpdateLayout();
                Require(view.IsExpanded, "A clean pointer release did not open the bubble.");
                view.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.MouseLeaveEvent });
                Require(view.IsExpanded, "An explicitly opened bubble closed on pointer leave.");
                main.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
                Require(!view.IsExpanded, "A second explicit activation did not close the bubble.");
                Console.WriteLine("PASS: BubbleChecks WPF main-button hover and click.");
            }

            // Capture loss ends the owner's cumulative-delta baseline exactly once.
            {
                var main = (Button)view.FindName("MainButton")!;
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(ActionBubbleView).GetField("_dragging", flags)!.SetValue(view, true);
                typeof(ActionBubbleView).GetField("_suppressClick", flags)!.SetValue(view, true);
                var completed = 0;
                EventHandler onCompleted = (_, _) => completed++;
                view.DragCompleted += onCompleted;
                main.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.LostMouseCaptureEvent });
                Require(completed == 1, "Capture loss did not complete the active drag exactly once.");
                main.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
                { RoutedEvent = Mouse.LostMouseCaptureEvent });
                Require(completed == 1, "Repeated capture loss completed an inactive drag.");
                view.DragCompleted -= onCompleted;
                Console.WriteLine("PASS: BubbleChecks WPF drag capture cancellation.");
            }

            // Selection click: clicking an icon selects, no launch.
            {
                view.SetExpanded(true);
                window.UpdateLayout();
                var launched = 0;
                view.GameLaunchRequested += (_, _) => launched++;
                var btns = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                Require(btns.Length > 0, "No icon buttons.");
                var btn = btns[0];
                var pres = (GameCasePresentation)btn.DataContext;
                btn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Require(launched == 0, "Icon click raised launch.");
                var label = view.FindName("SelectionLabel") as TextBlock;
                Require(label is not null && label.Visibility == Visibility.Visible && label.Text == pres.Title,
                    "Selection label did not show clicked game title.");

                // second icon: selection changes, no launch
                var btn2 = btns[1];
                var pres2 = (GameCasePresentation)btn2.DataContext;
                btn2.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Require(launched == 0, "Second icon click raised launch.");
                Require(label!.Text == pres2.Title, "Selection did not follow second icon.");
                Console.WriteLine("PASS: BubbleChecks WPF selection click.");
            }

            // Keyboard launch: Enter and Space each raise exactly one GameLaunchRequested.
            {
                view.SetExpanded(true);
                window.UpdateLayout();
                var btns = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                Require(btns.Length > 0, "No icon buttons.");
                var btn = btns[0];
                var pres = (GameCasePresentation)btn.DataContext;
                btn.Focus();
                window.UpdateLayout();
                var source = PresentationSource.FromVisual(view);
                Require(source is not null, "No PresentationSource for view.");

                var launched = new List<string>();
                view.GameLaunchRequested += (_, g) => launched.Add(g.Id);

                var enterArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter)
                { RoutedEvent = UIElement.PreviewKeyDownEvent, Source = btn };
                btn.RaiseEvent(enterArgs);
                window.UpdateLayout();
                Require(launched.Count == 1 && launched[0] == pres.Game.Id, "Enter did not raise exactly one launch for focused game.");

                // Space in a separate case
                launched.Clear();
                var btn2 = btns.Length > 1 ? btns[1] : btns[0];
                var pres2 = (GameCasePresentation)btn2.DataContext;
                btn2.Focus();
                window.UpdateLayout();
                var spaceArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Space)
                { RoutedEvent = UIElement.PreviewKeyDownEvent, Source = btn2 };
                btn2.RaiseEvent(spaceArgs);
                window.UpdateLayout();
                Require(launched.Count == 1 && launched[0] == pres2.Game.Id, "Space did not raise exactly one launch for focused game.");
                Console.WriteLine("PASS: BubbleChecks WPF keyboard launch.");
            }

            // Escape collapses.
            {
                view.SetExpanded(true);
                await Task.Delay(50);
                window.UpdateLayout();
                Require(view.IsExpanded, "View not expanded before escape.");
                var source = PresentationSource.FromVisual(view);
                var escArgs = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Escape)
                { RoutedEvent = UIElement.PreviewKeyDownEvent };
                view.RaiseEvent(escArgs);
                window.UpdateLayout();
                Require(!view.IsExpanded, "Escape did not collapse view.");
                await Task.Delay(220);
                var collapsed = view.GetInteractiveBounds();
                Require(collapsed.Count == 1, $"Collapsed bounds after escape: {collapsed.Count}, expected 1.");
                Console.WriteLine("PASS: BubbleChecks WPF escape collapse.");
            }

            // Every game is retained, and switching appearance replaces the shape without changing selection.
            {
                view.SetGames(nine);
                view.SetExpanded(true);
                window.UpdateLayout();
                var buttons = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                Require(buttons.Length == nine.Count, "Orbit omitted games.");
                buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                view.Appearance = GameShelf.Core.Settings.BubbleAppearance.Hexagon;
                window.UpdateLayout();
                buttons = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                Require(buttons.Length == nine.Count && buttons.All(b => b.Clip is StreamGeometry), "Hex appearance did not update all cells.");
                view.Appearance = GameShelf.Core.Settings.BubbleAppearance.Circle;
                window.UpdateLayout();
                Require(Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).All(b => b.Clip is EllipseGeometry), "Circle appearance did not restore circles.");
            }

            // A small viewport retains a large library and keyboard focus scrolls its final cell into view.
            {
                var many = Enumerable.Range(0, 200).Select(i => new GameEntry($"many-{i}", $"Game {i}", "STEAM", "#384F63", IsDemo: true)).ToArray();
                view.SetGames(many);
                view.SetExpanded(true);
                await Task.Delay(250);
                window.UpdateLayout();
                var buttons = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                Require(buttons.Length == many.Length, "Large library silently truncated.");
                buttons[^1].Focus();
                await Task.Delay(100);
                window.UpdateLayout();
                var rect = buttons[^1].TransformToAncestor(view).TransformBounds(new Rect(buttons[^1].RenderSize));
                Require(rect.Left >= -1 && rect.Top >= -1 && rect.Right <= view.ActualWidth + 1 && rect.Bottom <= view.ActualHeight + 1, "Keyboard could not reach final game in bounded viewport.");
                Require(view.PreferredWindowSize.Width <= BubbleMetrics.MaximumViewport && view.PreferredWindowSize.Height <= BubbleMetrics.MaximumViewport, "Unbounded preferred window.");
                Console.WriteLine("PASS: bounded viewport retains and reaches all 200 games.");
            }

            // Count/identity checks cover refresh, geometry, repeated state and retained suspension.
            foreach (var count in new[] { 200, 500 })
            {
                view.SetExpanded(true);
                await Task.Delay(280);
                var entries = Enumerable.Range(0, count).Select(i => new GameEntry($"identity-{i}", $"Identity {i}", "STEAM", "#384F63", IsDemo: true)).ToArray();
                var layer = (Canvas)view.FindName("IconLayer")!;
                Button[] Cells() => layer.Children.Cast<Button>().ToArray();
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var timer = System.Diagnostics.Stopwatch.StartNew();
                view.SetGames(entries);
                timer.Stop();
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                var original = Cells();
                Require(original.Length == count && original.Select(b => ((GameCasePresentation)b.DataContext).Game.Id).SequenceEqual(entries.Select(g => g.Id)), "Refresh count/order differs from catalog.");
                original[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var beforeGeometry = GC.GetAllocatedBytesForCurrentThread();
                var geometryTimer = System.Diagnostics.Stopwatch.StartNew();
                for (var iteration = 0; iteration < 10; iteration++)
                {
                    view.Width = iteration % 2 == 0 ? 303 : 304;
                    window.UpdateLayout();
                    view.SetExpanded(true);
                }
                geometryTimer.Stop();
                beforeGeometry = GC.GetAllocatedBytesForCurrentThread() - beforeGeometry;
                Require(original.SequenceEqual(Cells()), "Resize or same-state expansion replaced controls.");
                foreach (var shape in Enum.GetValues<GameShelf.Core.Settings.BubbleAppearance>())
                {
                    view.Appearance = shape;
                    window.UpdateLayout();
                    Require(original.SequenceEqual(Cells()), "Appearance geometry replaced controls.");
                }
                view.SetExpanded(false);
                await Task.Delay(220);
                view.SetExpanded(true);
                await Task.Delay(280);
                Require(original.SequenceEqual(Cells()), "Close/reopen replaced retained controls.");
                view.SetSuspended(true);
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var lookup = (System.Collections.IDictionary)typeof(ActionBubbleView).GetField("_iconButtons", flags)!.GetValue(view)!;
                Require(lookup.Count == count && original.SequenceEqual(Cells()), "Suspension broke dictionary/children retention.");
                Require(view.GetInteractiveBounds().Count == 0, "Suspended view exposes bounds.");
                Require(original.All(b => ((TransformGroup)b.RenderTransform).Children.All(t => !t.HasAnimatedProperties)), "Suspension retained clocks.");
                view.SetSuspended(false);
                view.SetExpanded(true);
                await Task.Delay(280);
                Require(original.SequenceEqual(Cells()) && lookup.Count == count, "Resume replaced or duplicated controls.");
                view.SetGames(entries.Take(count - 1).Reverse().ToArray());
                Require(Cells().Length == count - 1 && lookup.Count == count - 1, "Refresh retained stale cells after removal.");
                Console.WriteLine($"MEASURE: {count} games: synchronous SetGames {timer.Elapsed.TotalMilliseconds:F2} ms / {allocated} managed bytes; 10 resize/layout + same-state calls {geometryTimer.Elapsed.TotalMilliseconds:F2} ms / {beforeGeometry} managed bytes; {count}/{count} identities retained through geometry, close/reopen and suspension. Includes fixture/WPF work; no frame/CPU claim.");
            }

            // Scrollbar bounds use current template parts, including after template replacement.
            {
                var viewport = (ScrollViewer)view.FindName("Viewport")!;
                var originalTemplate = viewport.Template;
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                view.GetInteractiveBounds();
                Require(ReferenceEquals(typeof(ActionBubbleView).GetField("_horizontalScrollBar", flags)!.GetValue(view), viewport.Template.FindName("PART_HorizontalScrollBar", viewport)), "Horizontal scrollbar cache differs from template.");
                viewport.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollViewer'><Grid><ScrollContentPresenter Name='PART_ScrollContentPresenter'/><ScrollBar Name='PART_VerticalScrollBar'/><ScrollBar Name='PART_HorizontalScrollBar' Orientation='Horizontal'/></Grid></ControlTemplate>");
                window.UpdateLayout();
                view.GetInteractiveBounds();
                Require(ReferenceEquals(typeof(ActionBubbleView).GetField("_verticalScrollBar", flags)!.GetValue(view), viewport.Template.FindName("PART_VerticalScrollBar", viewport)), "Template replacement retained old scrollbar.");
                viewport.Template = originalTemplate;
                window.UpdateLayout();
                view.GetInteractiveBounds();
                Console.WriteLine("PASS: scrollbar template cache replacement.");
            }

            // 10. Selection stability/clear across SetGames.
            {
                view.SetExpanded(false);
                await Task.Delay(50);
                window.UpdateLayout();
                view.SetGames(games);
                view.SetExpanded(true);
                window.UpdateLayout();
                var btns = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                btns[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                var pres0 = (GameCasePresentation)btns[0].DataContext;
                var label = view.FindName("SelectionLabel") as TextBlock;
                Require(label is not null && label.Visibility == Visibility.Visible, "Selection label not visible.");
                var labelBefore = label!.Text;

                view.SetGames(games);
                window.UpdateLayout();
                Require(label!.Visibility == Visibility.Visible && label!.Text == labelBefore, "Selection not preserved across SetGames.");

                var without = games.Where(g => g.Id != pres0.Game.Id).ToList();
                view.SetGames(without);
                window.UpdateLayout();
                Require(label.Visibility == Visibility.Collapsed, "Selection not cleared when game disappears.");
                Console.WriteLine("PASS: BubbleChecks WPF selection stability.");
            }

            // Render-only transitions: bounded clocks, distinct motion, reversal and lifecycle cleanup.
            foreach (var shape in Enum.GetValues<GameShelf.Core.Settings.BubbleAppearance>())
            {
                view.SetExpanded(false);
                await Task.Delay(280);
                view.Appearance = shape;
                view.SetGames(Enumerable.Range(0, 1000).Select(i => new GameEntry($"anim-{i}", $"Demo {i}", "STEAM", "#384F63", IsDemo: true)).ToArray());
                window.UpdateLayout();
                view.SetExpanded(true);
                var buttons = Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).ToArray();
                TransformGroup Transform(Button b) => (TransformGroup)b.RenderTransform;
                bool Animated(Button b) => Transform(b).Children.Any(t => t.HasAnimatedProperties);
                var animated = buttons.Where(Animated).ToArray();
                if (SystemParameters.ClientAreaAnimation)
                {
                    Require(animated.Length > 0 && animated.Length < 100, $"Unbounded animation batch: {animated.Length}/1000.");
                    var button = animated[0];
                    var transform = Transform(button);
                    await Task.Delay(30);
                    var translation = (TranslateTransform)transform.Children[1];
                    Require(shape == GameShelf.Core.Settings.BubbleAppearance.Circle
                        ? Math.Abs(translation.X) + Math.Abs(translation.Y) > 0.1
                        : translation.X == 0 && translation.Y == 0, "Shape motion was not distinct.");
                    view.SetExpanded(true);
                    Require(ReferenceEquals(button, Descendants<Button>(view).First(b => ReferenceEquals(b, button))), "Repeated expansion rebuilt cells.");
                    await Task.Delay(70);
                    var scale = (ScaleTransform)transform.Children[0];
                    var current = scale.ScaleX;
                    view.SetExpanded(false);
                    Require(Math.Abs(scale.ScaleX - current) < 0.001, "Reversal jumped from current scale.");
                    Require(view.GetInteractiveBounds().Count > 1, "Closing dropped native icon bounds early.");
                    view.SetExpanded(true);
                }
                await Task.Delay(320);
                Require(buttons.All(b => !Animated(b)), "Endpoint retained cell clocks.");
                Require(buttons.All(b => ((ScaleTransform)Transform(b).Children[0]).ScaleX == 1), "Open endpoint incorrect.");
                view.SetExpanded(false);
                view.SetSuspended(true);
                Require(buttons.All(b => !Animated(b)), "Suspension retained clocks.");
                view.SetSuspended(false);
                view.SetExpanded(true);
                view.Appearance = shape == GameShelf.Core.Settings.BubbleAppearance.Circle
                    ? GameShelf.Core.Settings.BubbleAppearance.Hexagon : GameShelf.Core.Settings.BubbleAppearance.Circle;
                Require(Descendants<Button>(view).Where(b => b.DataContext is GameCasePresentation).All(b => !Animated(b)), "Appearance change retained clocks.");
                Console.WriteLine($"PASS: {shape} bounded animation batch {animated.Length}/1000, reversal, endpoint and suspension/appearance cleanup.");
            }

            Console.WriteLine("PASS: BubbleChecks all WPF interaction checks.");
        }
        finally
        {
            window.Close();
        }
    }
}
