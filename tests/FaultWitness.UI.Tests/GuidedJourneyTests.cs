using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

public sealed partial class PreviewVisualTests
{
    [AvaloniaFact]
    public void GuidedJourneyKeepsTheOriginalQuestionAndReturnsToIt()
    {
        var services = new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true) };
        using var vm = new MainViewModel(services);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            var data = UnifiedEvidenceTests.Create();
            vm.SetResult(data);
            Settle(window);
            var home = (HomeView)Find<ContentControl>(window, "PageHost").Content!;
            var main = Find<Button>(home, "ReviewPriority");
            Assert.True(main.Focus());
            window.KeyPress(Key.K, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control, PhysicalKey.K, "k");
            Settle(window);
            var search = Find<TextBox>(window, "ToolQuery");
            Assert.True(search.IsFocused);
            Capture(window, "guide-tools");
            search.Text = "driver";
            Settle(window);
            Assert.True(Find<Button>(window, "ToolSystem").IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "ToolExport").IsEffectivelyVisible);
            Capture(window, "guide-find");
            foreach (var phrase in new[] { "si spegne", "schermo nero", "scheda video", "risolto" })
            {
                search.Text = phrase;
                Settle(window);
                var tool = phrase switch { "risolto" => "GuideVerify", "scheda video" => "System", _ => "FindProblem" };
                Assert.True(Find<Button>(window, "Tool" + tool).IsEffectivelyVisible, phrase);
            }
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            Assert.True(main.IsFocused);
            Click(main);
            Settle(window);
            Assert.Equal(AppPage.Detail, vm.Page);
            Capture(window, "guide-priority");
            var incident = vm.Selected!.Incident;
            var mode = Find<Button>(window, "DetailMode");
            Click(mode);
            Settle(window);
            Assert.True(Find<ScrollViewer>(window, "DetailScroll").IsEffectivelyVisible);
            Click(mode);
            Settle(window);
            Assert.Same(incident, vm.Selected.Incident);
            Assert.True(Find<ScrollViewer>(window, "GuideScroll").IsEffectivelyVisible);
            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            Assert.Equal(AppPage.Home, vm.Page);
            Assert.True(main.IsFocused);
            vm.SetResult(data with { Incidents = [], Coverage = [] }, imported: true);
            Settle(window);
            Assert.False(Find<Button>(home, "CheckChange").IsEffectivelyVisible);
            Assert.False(Find<Button>(home, "ReviewPriority").IsEffectivelyVisible);
            Assert.True(Find<Border>(home, "QuietResult").IsEffectivelyVisible);
            Capture(window, "guide-uncertain");
            Assert.False(Find<Button>(home, "ViewAllIncidents").IsEffectivelyVisible);
            Click(Find<Button>(home, "CheckSources"));
            Settle(window);
            Assert.True(Find<Expander>(home, "HomeCoverage").IsExpanded);
            Capture(window, "guide-missing");
            Assert.Equal(0, services.AnalysisCalls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void GuidedJourneyFitsTheViewportAndSupportsTextEnlargement()
    {
        var services = new TestServices { Settings = new("it", AppTheme.Light, ReduceMotion: true) };
        using var vm = new MainViewModel(services);
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
            vm.SetResult(UnifiedEvidenceTests.Create());
            var home = (HomeView)Find<ContentControl>(window, "PageHost").Content!;
            var action = Find<Button>(home, "ReviewPriority");
            foreach (var language in Languages)
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            foreach (var width in new[] { 560, 1280 })
            {
                window.Width = width;
                window.Height = width == 560 ? 600 : 800;
                vm.ChangeSettings(vm.Settings with { Language = language, Theme = theme });
                vm.SetDashboardMode(DashboardMode.Essential);
                Settle(window);
                var bottom = action.TranslatePoint(new Point(0, action.Bounds.Height), window);
                Assert.True(action.IsEffectivelyVisible && bottom?.Y <= window.Height && bottom?.Y > 0,
                    $"{language} {width} {theme} {bottom}");
                if (language == "it") Capture(window, $"guide-{width}-{theme}");
                vm.SetDashboardMode(DashboardMode.Advanced);
                Settle(window);
                Assert.True(Find<Border>(home, "DashboardTimeline").IsEffectivelyVisible);
                if (language == "it") Capture(window, $"tech-{width}-{theme}");
                Assert.Equal(0, services.AnalysisCalls);
            }
            vm.ChangeSettings(vm.Settings with { Language = "it", Theme = AppTheme.Light });
            window.Width = 560;
            window.Height = 600;
            foreach (var mode in new[] { DashboardMode.Advanced, DashboardMode.Essential })
            {
                vm.SetDashboardMode(mode);
                Settle(window);
                foreach (var scale in new[] { 1.0, 1.25, 1.5, 2.0 })
                {
                    if (Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) continue;
                    using var bmp = new RenderTargetBitmap(new PixelSize((int)(560*scale), (int)(600*scale)), new Vector(96*scale,96*scale));
                    bmp.Render(window);
                    bmp.Save(Path.Combine(output, $"scale-{mode}-{scale*100:0}.png"), new PngBitmapEncoderOptions());
                }
            }
            foreach (var text in home.GetVisualDescendants().OfType<TextBlock>().Where(b => b.IsEffectivelyVisible).ToArray())
                text.FontSize *= 2;
            Settle(window);
            Capture(window, "guide-text-200");
            Assert.True(action.Focus());
            action.BringIntoView();
            Settle(window);
            var location = action.TranslatePoint(new Point(0, action.Bounds.Height), window);
            Assert.True(location?.Y > 0 && location?.Y <= window.Height);
            Capture(window, "guide-text-focus");
            Click(action);
            Assert.Equal(AppPage.Detail, vm.Page);
        }
        finally { window.Close(); }
    }
}
