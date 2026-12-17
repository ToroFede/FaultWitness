using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Views.Pages;
using FaultWitness.App.Views.Components;
using FaultWitness.App.Presentation;

namespace FaultWitness.UI.Tests;

public sealed class InteractionTraceTests
{
    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [AvaloniaFact]
    public async Task IntervalDetailKeyboardReturnAndInterruptedMotion()
    {
        var output = Environment.GetEnvironmentVariable("FW_MOTION");
        var services = new TestServices { Settings = new("it", AppTheme.Dark, ReduceMotion: false) };
        using var vm = new MainViewModel(services);
        var window = new MainWindow(vm);
        var frames = new List<(string Step, int Time, double Opacity, Bitmap Image, Point? Marker)>();
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.SetResult(UnifiedEvidenceTests.Create());
            Pump(window);
            var host = window.FindControl<ContentControl>("PageHost")!;
            var home = Assert.IsType<HomeView>(host.Content);
            Assert.False(vm.MotionReduced);
            var echo = window.FindControl<Grid>("FocusEcho")!;
            Point? Marker() => echo.IsVisible && echo.Opacity > 0.05 ? echo.TranslatePoint(new Point(20, 20), window) : null;
            async Task Record(string step, Control region)
            {
                Pump(window);
                if (string.IsNullOrWhiteSpace(output)) return;
                var clock = Stopwatch.StartNew();
                do
                {
                    Pump(window);
                    var time = (int)clock.ElapsedMilliseconds;
                    var opacity = region.Opacity;
                    var image = window.GetLastRenderedFrame() ?? throw new InvalidOperationException();
                    frames.Add((step, time, opacity, image, Marker()));
                    await Task.Delay(14, TestContext.Current.CancellationToken);
                }
                while (clock.ElapsedMilliseconds < 320);
                Pump(window);
                frames.Add((step, (int)clock.ElapsedMilliseconds, region.Opacity, window.GetLastRenderedFrame()!, Marker()));
            }
            await Record("overview", home);
            var advanced = home.FindControl<Button>("DashboardAdvanced")!;
            Click(advanced);
            await Record("advanced", home.FindControl<StackPanel>("HomeResults")!);
            var chart = home.FindControl<ItemsControl>("DashboardChart")!;
            var buckets = chart.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("trend-overlay")).ToArray();
            Assert.Equal(8, buckets.Length);
            var slot = chart.Bounds.Width / buckets.Length;
            if (output is not null)
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "geometry.json"), JsonSerializer.Serialize(buckets.Select((b, n) =>
                    new { n, expected = (n + 0.5) * slot, actual = b.TranslatePoint(new Point(b.Bounds.Width / 2, 0), chart)!.Value.X, b.Bounds.Width })));
            }
            for (var i = 0; i < buckets.Length; ++i)
            {
                var center = buckets[i].TranslatePoint(new Point(buckets[i].Bounds.Width / 2, 0), chart)!.Value.X;
                Assert.InRange(Math.Abs(center - slot * (i + 0.5)), 0, 1.5);
            }
            Click(buckets[7]);
            await Record("interval", home.FindControl<Border>("DashboardTrendInspector")!);
            Assert.Equal(7, vm.SelectedDashboardBucketIndex);
            var rows = home.FindControl<ListBox>("DashboardTrendRows")!;
            Assert.Single(rows.Items);
            var outer = home.GetVisualDescendants().OfType<ScrollViewer>().First();
            outer.Offset = new Vector(0, 175);
            Pump(window);
            var previous = outer.Offset;
            Assert.True(previous.Y > 0);
            await Record("occurrence", rows);
            rows.SelectedIndex = 0;
            Assert.Equal(AppPage.Detail, vm.Page);
            await Record("detail", Assert.IsType<IncidentDetailView>(host.Content));
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            window.KeyRelease(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            await Record("return", home);
            Assert.Equal(AppPage.Home, vm.Page);
            Assert.Equal(7, vm.SelectedDashboardBucketIndex);
            Assert.Equal(previous.Y, outer.Offset.Y, 0);
            Assert.True(rows.IsKeyboardFocusWithin);
            rows.SelectedIndex = 0;
            Assert.Equal(AppPage.Detail, vm.Page);
            vm.Navigate(AppPage.Home);
            for (var i = 0; i < 12; i++)
            {
                Click(i % 2 == 0 ? home.FindControl<Button>("DashboardEssential")! : advanced);
                Pump(window);
            }
            vm.ChangeSettings(vm.Settings with { ReduceMotion = true });
            Pump(window);
            Assert.True(vm.MotionReduced);
            Assert.Equal(1d, home.Opacity);
            Assert.Equal(1d, home.FindControl<StackPanel>("HomeResults")!.Opacity);
            Assert.Equal(0, services.AnalysisCalls);
        }
        finally
        {
            window.Close();
            if (output is not null && frames.Count > 0)
            {
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "frames.json"), JsonSerializer.Serialize(frames.Select((f, index) =>
                    new { f.Step, f.Time, f.Opacity, X = f.Marker?.X, Y = f.Marker?.Y, File = $"frame-{index:000}.png" })));
                for (var i = 0; i < frames.Count; i++)
                {
                    frames[i].Image.Save(Path.Combine(output, $"frame-{i:000}.png"), new PngBitmapEncoderOptions());
                    frames[i].Image.Dispose();
                }
            }
        }
    }

    [AvaloniaFact]
    public void RapidIntervalSelectionKeepsTheChartAndStopsOnPreferenceChanges()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new("it", AppTheme.Dark, ReduceMotion: false) });
        vm.SetResult(UnifiedEvidenceTests.Create());
        vm.SetDashboardMode(DashboardMode.Advanced);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            Pump(window);
            var home = Assert.IsType<HomeView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var plot = home.FindControl<TrendPlot>("DashboardPlot")!;
            var chart = home.FindControl<ItemsControl>("DashboardChart")!;
            Button[] Cells() => chart.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("trend-overlay")).ToArray();
            var cells = Cells();
            var original = plot.Buckets;
            var echo = window.FindControl<Grid>("FocusEcho")!;
            Assert.False(echo.IsHitTestVisible);
            Assert.Equal(8, cells.Length);
            foreach (var n in new[] { 0, 7, 2, 1, 6, 3, 5, 0, 7 })
            {
                Click(cells[n]);
                Pump(window);
                Assert.Same(original, plot.Buckets);
                Assert.Same(cells[n], Cells()[n]);
                var selected = Assert.IsType<TrendBucketPresentation>(cells[n].DataContext);
                Assert.Same(selected, plot.Selection);
                Assert.True(selected.IsSelected);
                Assert.Single(original!, b => b.IsSelected);
                Assert.InRange(plot.Anchor(n)!.Value.Y, 8, plot.Bounds.Height - 24);
                Assert.Equal(selected.Count, home.FindControl<ListBox>("DashboardTrendRows")!.ItemCount);
            }
            window.UseHighContrast(true);
            Pump(window);
            Assert.False(echo.IsVisible);
            window.UseHighContrast(false);
            vm.ChangeSettings(vm.Settings with { ReduceMotion = true });
            Pump(window);
            Click(Cells()[1]);
            Pump(window);
            Assert.False(echo.IsVisible);
            Assert.Equal(1, plot.Selection!.Index);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(35)]
    [InlineData(800)]
    public async Task RepeatedScrollFilterSelectionAndCancel(int count)
    {
        var services = new TestServices { Result = SyntheticResults.Create(count), Settings = new("it", AppTheme.Light, ReduceMotion: true) };
        using var vm = new MainViewModel(services);
        var window = new MainWindow(vm);
        var timings = new List<double>();
        var render = new List<double>();
        try
        {
            var clock = Stopwatch.StartNew();
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            Pump(window);
            var initial = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            await vm.AnalyzeAsync();
            Pump(window);
            var scan = clock.Elapsed.TotalMilliseconds;
            Assert.Equal(count, vm.AllRows.Count);
            vm.Navigate(AppPage.Incidents);
            Pump(window);
            var view = Assert.IsType<IncidentsView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var list = view.FindControl<ListBox>("IncidentList")!;
            Assert.Equal(count, list.ItemCount);
            for (var i = 0; i < 24; i++)
            {
                clock.Restart();
                list.ScrollIntoView((count - 1) * i / 23);
                list.UpdateLayout();
                timings.Add(clock.Elapsed.TotalMilliseconds);
                Pump(window);
                render.Add(clock.Elapsed.TotalMilliseconds);
            }
            clock.Restart();
            list.SelectedIndex = count - 1;
            Pump(window);
            var selection = clock.Elapsed.TotalMilliseconds;
            Assert.Equal(AppPage.Detail, vm.Page);
            vm.Navigate(AppPage.Incidents);
            Pump(window);
            Assert.True(list.IsKeyboardFocusWithin);
            services.WaitForCancellation = true;
            var operation = vm.AnalyzeAsync();
            Assert.True(vm.IsBusy);
            Pump(window);
            clock.Restart();
            vm.Cancel();
            await operation;
            Pump(window);
            var cancellation = clock.Elapsed.TotalMilliseconds;
            Assert.False(vm.IsBusy);
            Assert.Equal(count, vm.AllRows.Count);
            if (Environment.GetEnvironmentVariable("FW_MOTION") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                using var process = Process.GetCurrentProcess();
                var result = new { count, initial, scan, selection, cancellation, scrollLayout = timings, scrollTick = render,
                    process.WorkingSet64, process.PeakWorkingSet64, managed = GC.GetTotalMemory(false) };
                File.WriteAllText(Path.Combine(output, $"performance-{count}.json"), JsonSerializer.Serialize(result));
            }
        }
        finally { window.Close(); }
    }
}
