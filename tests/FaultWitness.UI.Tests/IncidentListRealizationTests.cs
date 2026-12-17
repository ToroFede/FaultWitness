using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Views.Controls;
using FaultWitness.App.Views.Pages;
using FaultWitness.Localization;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Headless")]
public sealed class IncidentListRealizationTests
{
    [AvaloniaTheory]
    [InlineData(35)]
    [InlineData(800)]
    public void ScrollingRealizesOnlyNearbyRowsAndUpdatesTheirAccessibleNames(int count)
    {
        using var viewModel = new MainViewModel(new TestServices { Settings = new UserSettings(ReduceMotion: true) });
        viewModel.SetResult(SyntheticResults.Create(count));
        var window = new MainWindow(viewModel);
        VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
        try
        {
            viewModel.Navigate(AppPage.Incidents);
            var view = Assert.IsType<IncidentsView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var list = view.FindControl<ListBox>("IncidentList")!;
            Settle(window);
            Assert.Equal(count, list.ItemCount);
            Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);

            var positions = new[] { 0, count / 2, count - 1, count / 3, 0 };
            foreach (var index in positions)
            {
                list.ScrollIntoView(index);
                Settle(window);
                var rows = list.GetVisualDescendants().OfType<ListBoxItem>().ToArray();
                Assert.InRange(rows.Length, 1, 16);
                Assert.Contains(rows, row => list.IndexFromContainer(row) == index);
                Assert.All(rows, container =>
                {
                    var item = Assert.IsType<IncidentRow>(container.DataContext);
                    Assert.Equal(item.AccessibleName, AutomationProperties.GetName(container));
                    var surface = Assert.Single(container.GetVisualDescendants().OfType<IncidentRowSurface>());
                    Assert.Equal(item.Priority, surface.Priority);
                    var blocks = surface.GetVisualDescendants().OfType<TextBlock>().ToArray();
                    Assert.Equal(4, blocks.Length);
                    Assert.All(blocks, block => Assert.Equal(TextWrapping.Wrap, block.TextWrapping));
                    var captions = Assert.Single(blocks, block => block.Classes.Contains("metadata"));
                    Assert.Contains(item.PriorityText, captions.Text!, StringComparison.Ordinal);
                    Assert.Contains(item.Timestamp, captions.Text!, StringComparison.Ordinal);
                });
            }

            Assert.Null(list.SelectedItem);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PagingCachesAdjacentRowsAndKeepsTheCurrentIncidentOnKeyboardReturn()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings("it", ReduceMotion: true) });
        vm.SetResult(SyntheticResults.Create(35));
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.Navigate(AppPage.Incidents);
            Settle(window);
            var host = window.FindControl<ContentControl>("PageHost")!;
            var list = Assert.IsType<IncidentsView>(host.Content).FindControl<ListBox>("IncidentList")!;
            var viewer = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            var panel = Assert.IsType<VirtualizingStackPanel>(list.ItemsPanelRoot);
            Assert.Equal(0, panel.CacheLength);
            var visibleCount = list.GetRealizedContainers().Count();
            foreach (var key in Enumerable.Repeat(Key.PageDown, 4).Concat(Enumerable.Repeat(Key.PageUp, 4)))
            {
                var previous = viewer.Offset.Y;
                Press(viewer, key);
                Settle(window);
                Assert.Equal(previous + (key == Key.PageDown ? 1 : -1) * viewer.Viewport.Height, viewer.Offset.Y, 2);
                Assert.Equal(1, panel.CacheLength);
                Assert.Null(list.SelectedItem);
                foreach (var container in list.GetRealizedContainers())
                {
                    var index = list.IndexFromContainer(container);
                    var row = Assert.IsType<IncidentRow>(list.Items[index]);
                    var surface = Assert.Single(container.GetVisualDescendants().OfType<IncidentRowSurface>());
                    Assert.Same(row, surface.DataContext);
                    Assert.Equal(row.AccessibleName, AutomationProperties.GetName(container));
                    var blocks = surface.GetVisualDescendants().OfType<TextBlock>().ToArray();
                    Assert.Equal(row.Title, blocks[0].Text);
                    Assert.Equal(row.Context, blocks[1].Text);
                    Assert.Equal(row.Assessment, blocks[2].Text);
                    Assert.Contains(row.Timestamp, blocks[3].Text!, StringComparison.Ordinal);
                }
            }
            Assert.True(list.GetRealizedContainers().Count() > visibleCount);
            var scroll = viewer.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First();
            using var pointer = new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true);
            scroll.RaiseEvent(new PointerWheelEventArgs(scroll, pointer, window, default, 0,
                new PointerPointProperties(), KeyModifiers.None, new Avalonia.Vector(0, -1)));
            Settle(window);
            Assert.Equal(0, panel.CacheLength);
            Assert.True(viewer.Offset.Y > 0);
            // Compare the same viewport after the panel has reapplied the shorter cache.
            viewer.Offset = default;
            Settle(window);
            Assert.Equal(visibleCount, list.GetRealizedContainers().Count());
            var first = Assert.IsType<ListBoxItem>(list.ContainerFromIndex(0));
            Press(viewer, Key.PageDown);
            Settle(window);
            Assert.Same(first, list.ContainerFromIndex(0));
            Press(viewer, Key.PageUp);
            Settle(window);
            Assert.Same(first, list.ContainerFromIndex(0));
            Assert.Equal(AppPage.Incidents, vm.Page);
            var expected = Assert.IsType<IncidentRow>(list.Items[1]);
            list.SelectedIndex = 1;
            Settle(window);
            Assert.Equal(0, panel.CacheLength);
            Press(Assert.IsType<IncidentDetailView>(host.Content), Key.Escape);
            Settle(window);
            Assert.Equal(AppPage.Incidents, vm.Page);
            var focused = Assert.IsType<ListBoxItem>(window.FocusManager?.GetFocusedElement());
            Assert.Same(expected, focused.DataContext);
            Press(focused, Key.Enter);
            Assert.Equal(AppPage.Detail, vm.Page);
            Assert.Equal(expected.Incident.Id, vm.Selected!.Incident.Id);
        }
        finally { window.Close(); }

        static void Press(Control target, Key key) =>
            target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
    }

    [AvaloniaFact]
    public void ListResizesAfterOpeningDatesAndRestoresTheLastIncidentAtMinimumWidth()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings("it", ReduceMotion: true) });
        vm.SetResult(SyntheticResults.Create(800));
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.Navigate(AppPage.Incidents);
            Settle(window);
            var view = Assert.IsType<IncidentsView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var list = view.FindControl<ListBox>("IncidentList")!;
            var scope = view.FindControl<StackPanel>("IncidentScope")!;
            var scroll = view.FindControl<ScrollViewer>("IncidentScroll")!;
            var dates = view.FindControl<Expander>("DateRange")!;
            Assert.InRange(list.Bounds.Height, list.MinHeight, scroll.Bounds.Height - scope.Bounds.Height);
            var initial = list.Bounds.Height;
            dates.IsExpanded = true;
            Settle(window);
            Assert.True(list.Bounds.Height < initial);
            dates.IsExpanded = false;
            Settle(window);
            Assert.Equal(initial, list.Bounds.Height, 1);
            window.Width = 560;
            window.Height = 600;
            Settle(window);
            Assert.Equal(list.MinHeight, list.Bounds.Height, 1);
            list.ScrollIntoView(799);
            Settle(window);
            list.SelectedIndex = 799;
            Settle(window);
            Assert.Equal(AppPage.Detail, vm.Page);
            vm.BackFromDetail();
            Settle(window);
            Assert.True(list.IsKeyboardFocusWithin);
            Assert.NotNull(list.ContainerFromIndex(799));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(920)]
    [InlineData(410)]
    public void DateAndPriorityUseTheSideColumnOnlyWhenItFits(int width)
    {
        var surface = new IncidentRowSurface
        {
            DataContext = new IncidentRow(SyntheticResults.Create(1).Incidents[0], new LocalizationService(), 4)
        };
        surface.Measure(new Avalonia.Size(width, double.PositiveInfinity));
        surface.Arrange(new Avalonia.Rect(0, 0, width, surface.DesiredSize.Height));
        var blocks = Assert.IsAssignableFrom<StackPanel>(surface.Child).Children.OfType<TextBlock>().ToArray();
        var last = blocks[^1];
        Assert.Contains("metadata", last.Classes);
        Assert.True(last.Bounds.Right <= width);
        Assert.True(last.Bounds.Bottom <= surface.Bounds.Height + 1);
        Assert.All(blocks[..^1], block =>
        {
            if (width == 920) Assert.True(block.Bounds.Right < last.Bounds.Left);
            else Assert.True(block.Bounds.Bottom <= last.Bounds.Top);
        });
    }

    [AvaloniaFact]
    public void RecycledSurfaceDropsEarlierOptionalCaptionsAndPriority()
    {
        var text = new LocalizationService();
        var original = SyntheticResults.Create(1).Incidents[0];
        var developerIncident = original with { AnchorEvent = original.AnchorEvent with { Process = "FaultWitness.UI.Tests.exe" } };
        var rich = new IncidentRow(developerIncident, text, recurrenceCount: 3, sharedReportCount: 2);
        var ordinary = new IncidentRow(original with { Findings = [] }, text, recurrenceCount: 1);
        var surface = new IncidentRowSurface { DataContext = rich };
        var blocks = Assert.IsAssignableFrom<StackPanel>(surface.Child).Children.OfType<TextBlock>().ToArray();
        var caption = Assert.Single(blocks, block => block.Classes.Contains("metadata"));
        Assert.True(rich.HasDevelopmentContext);
        Assert.Equal($"{rich.Timestamp}\n{rich.SummaryMetadata}\n{rich.Recurrence}\n{rich.SharedReport}\n{rich.DevelopmentContext}", caption.Text);
        Assert.Equal(rich.Priority, surface.Priority);

        surface.DataContext = ordinary;

        Assert.Equal($"{ordinary.Timestamp}\n{ordinary.SummaryMetadata}", caption.Text);
        Assert.Equal(AttentionLevel.Background, surface.Priority);
        Assert.Contains(blocks, block => block.Text == ordinary.Context);
        Assert.Contains(blocks, block => block.Text == ordinary.Assessment);

        surface.DataContext = null;
        Assert.All(blocks, block => Assert.Null(block.Text));
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }
}
