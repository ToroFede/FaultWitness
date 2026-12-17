using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;
using FaultWitness.Localization;

namespace FaultWitness.UI.Tests;

public sealed class GuidedIncidentTests
{
    [Theory]
    [InlineData(-20)]
    [InlineData(12)]
    [InlineData(0)]
    public void RestartUsesRecordedTimesInOrder(int offset)
    {
        var result = UnifiedEvidenceTests.Create();
        var original = result.Incidents.Single(i => i.Category == IncidentCategory.Power);
        var anchor = original.AnchorEvent;
        var alert = original.SourceEvents.Single(e => e.Provider == "Microsoft-Windows-WHEA-Logger");
        var selected = original with { SourceEvents = [anchor, alert with { TimestampUtc = anchor.TimestampUtc.AddSeconds(offset) }] };
        var text = new LocalizationService();
        foreach (var culture in text.SupportedCultures)
        {
            text.SetCulture(culture.Name);
            var model = new IncidentDetailPresentation();
            model.Refresh(new IncidentRow(selected, text, 1), result, text, text.Get("LocalSystem"));
            var guide = Assert.IsType<GuidedIncident>(model.Guide);
            Assert.Contains(text.Get("GuideDetailWarning"), offset <= 0 ? guide.First : guide.Second);
            Assert.Contains(text.Get("GuideDetailBoot"), offset <= 0 ? guide.Second : guide.First);
            Assert.Equal(text.Format("GuideDetailGap", Math.Abs(offset)), guide.Interval);
            Assert.DoesNotContain("GuideDetail", guide.ToString());
            Assert.False(guide.CanFollow);
        }
    }

    [Fact]
    public void MissingCoverageAndImportedOriginRemainVisible()
    {
        var result = UnifiedEvidenceTests.Create() with { Coverage = [] };
        var crash = result.Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash);
        var text = new LocalizationService();
        var model = new IncidentDetailPresentation();
        model.Refresh(new IncidentRow(crash, text, 2), result, text, text.Get("LocalSystem"), imported: true);
        var guide = Assert.IsType<GuidedIncident>(model.Guide);
        Assert.Contains(text.Get("GuideDetailLimited"), guide.Scope);
        Assert.Contains(text.Get("ImportedData"), guide.Context);
        Assert.False(guide.CanFollow);
        Assert.Equal(text.Get("GuideDetailPrepare"), guide.Command);
    }

    [AvaloniaTheory]
    [InlineData(1280, 800, true, false, "it")]
    [InlineData(560, 600, true, false, "it")]
    [InlineData(560, 600, true, false, "en")]
    [InlineData(560, 600, true, false, "fr")]
    [InlineData(560, 600, true, false, "de")]
    [InlineData(560, 600, true, false, "es")]
    [InlineData(560, 600, true, false, "pt")]
    [InlineData(560, 600, true, false, "pl")]
    [InlineData(560, 600, true, false, "ru")]
    [InlineData(1280, 800, false, false, "it")]
    [InlineData(560, 600, false, true, "de")]
    [InlineData(560, 600, false, true, "it")]
    [InlineData(560, 600, false, true, "it", true)]
    [InlineData(560, 600, false, true, "de", true)]
    [InlineData(560, 600, false, true, "fr", true)]
    [InlineData(560, 600, false, true, "es", true)]
    [InlineData(560, 600, false, true, "pt", true)]
    [InlineData(560, 600, false, true, "pl", true)]
    [InlineData(560, 600, false, true, "ru", true)]
    [InlineData(560, 600, false, true, "en", true)]
    public void SummaryPreservesDetailAndRoutesAction(int width, int height, bool restart, bool imported, string language,
        bool callback = false)
    {
        using var vm = new MainViewModel(new TestServices { Settings = new(language, imported ? AppTheme.Dark : AppTheme.Light, ReduceMotion: true) });
        var window = new MainWindow(vm);
        try
        {
            VisualRenderGeometry.ShowAtRequestedGeometry(window, width, height);
            vm.SetResult(callback ? CrashComparisonTests.CallbackScans().Mixed : UnifiedEvidenceTests.Create(), imported);
            var row = vm.AllRows.First(r => r.Incident.Category == (restart ? IncidentCategory.Power : IncidentCategory.ApplicationCrash));
            vm.Select(row);
            Render();
            var view = window.GetVisualDescendants().OfType<IncidentDetailView>().Single();
            Assert.True(view.FindControl<ScrollViewer>("GuideScroll")!.IsEffectivelyVisible);
            var model = Assert.IsType<IncidentDetailPresentation>(view.DataContext);
            var guide = Assert.IsType<GuidedIncident>(model.Guide);
            Assert.True(guide.HasPair);
            Assert.Equal(!imported && !restart, guide.CanFollow);
            var scroll = view.FindControl<ScrollViewer>("GuideScroll")!;
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
            if (Environment.GetEnvironmentVariable("FW_RENDER") is { Length: > 0 } output)
            {
                Directory.CreateDirectory(output);
                using var frame = window.CaptureRenderedFrame()!;
                frame.Save(Path.Combine(output, $"detail-{language}-{width}-{(restart ? "restart" : callback ? "callback" : "pair")}.png"), new PngBitmapEncoderOptions());
            }
            var command = view.FollowButton!;
            var bottom = command.TranslatePoint(new Point(0, command.Bounds.Height), window)!.Value.Y;
            Assert.True(bottom <= height - 12, $"Command bottom {bottom} outside {height}");
            var toggle = view.FindControl<Button>("DetailMode")!;
            Click(toggle);
            var technical = view.FindControl<ScrollViewer>("DetailScroll")!;
            Assert.True(technical.IsEffectivelyVisible);
            Assert.True(toggle.IsFocused);
            technical.Offset = new Vector(0, 112);
            Render();
            var position = technical.Offset;
            Assert.True(position.Y > 0);
            Click(toggle);
            Click(toggle);
            Assert.Equal(position, technical.Offset);
            Click(toggle);
            Assert.Same(row.Incident, model.Incident);
            Click(view.FollowButton!);
            Assert.Equal(guide.CanFollow ? AppPage.FollowUp : AppPage.Export, vm.Page);
        }
        finally { window.Close(); }

        void Click(Button button)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render();
        }

        void Render()
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        }
    }
}
