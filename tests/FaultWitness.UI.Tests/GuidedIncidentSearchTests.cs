using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

public sealed class GuidedIncidentSearchTests
{
    [AvaloniaFact]
    public void AroundTimeFormShowsCandidatesAndOpensTheSelectedIncident()
    {
        var result = SyntheticResults.Create(4);
        var time = result.Incidents[0].StartTimeUtc;
        var crash = result.Incidents[0] with { Category = IncidentCategory.ApplicationCrash, Findings = [] };
        var other = result.Incidents[1] with { Category = IncidentCategory.ApplicationCrash };
        var earlierRecord = result.Incidents[2].AnchorEvent with { TimestampUtc = time.AddHours(-1) };
        var earlier = result.Incidents[2] with
        {
            Category = IncidentCategory.ApplicationCrash, StartTimeUtc = earlierRecord.TimestampUtc,
            AnchorEvent = earlierRecord, SourceEvents = [earlierRecord]
        };
        var reboot = result.Incidents[3] with { Category = IncidentCategory.Power };
        var fileTime = result.Incidents[2].AnchorEvent with
        {
            Fields = new Dictionary<string, string> { ["TimestampBasis"] = "FileWriteTime" }
        };
        var unreliable = result.Incidents[2] with
        {
            Id = Guid.NewGuid(), Category = IncidentCategory.ApplicationCrash, AnchorEvent = fileTime, SourceEvents = [fileTime]
        };
        using var model = new MainViewModel(new TestServices { Result = result with { Incidents = [crash, other, earlier, reboot, unreliable] } });
        model.ChangeSettings(model.Settings with { Language = "it", Theme = AppTheme.Light });
        model.AroundTime = time;
        var window = new MainWindow(model) { Width = 1280, Height = 1050 };
        try
        {
            window.Show();
            model.OpenAnalyze(AnalysisMode.Around);
            window.UpdateLayout();
            Find<ComboBox>("GuidedSymptom").SelectedIndex = (int)IncidentSymptom.AppClosed;
            Find<TextBox>("GuidedApplication").Text = "example";
            RunSearch();
            Assert.Equal(AppPage.Analyze, model.Page);
            var match = Assert.Single(model.GuidedSearch!.Find(model.AllRows));
            Assert.Equal(crash.Id, match.Row.Incident.Id);
            Assert.Contains(VisibleText(), text => text.Contains("Corrisponde al nome", StringComparison.Ordinal));
            Assert.Contains(VisibleText(), text => text.Contains(model.Text.Get("CoveragePartial"), StringComparison.Ordinal));
            Assert.Equal((int)IncidentSymptom.AppClosed, Find<ComboBox>("GuidedSymptom").SelectedIndex);
            var output = Environment.GetEnvironmentVariable("FAULTWITNESS_GUIDED_SCREENSHOT");
            if (!string.IsNullOrEmpty(output))
            {
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(output, new PngBitmapEncoderOptions());
            }
            var open = window.GetVisualDescendants().OfType<Button>().Single(button => Equals(button.Content, model.Text.Get("GuidedOpen")));
            if (!string.IsNullOrEmpty(output))
            {
                open.BringIntoView();
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(Path.ChangeExtension(output, ".risultati.png"), new PngBitmapEncoderOptions());
            }
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(crash.Id, model.Selected!.Incident.Id);

            model.OpenAnalyze(AnalysisMode.Around);
            Find<TextBox>("GuidedApplication").Text = "absent-app";
            RunSearch();
            Assert.Empty(model.GuidedSearch!.Find(model.AllRows));
            Assert.Contains(model.Text.Get("GuidedNoResults"), VisibleText());
        }
        finally { window.Close(); }

        T Find<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
        IEnumerable<string> VisibleText() => window.GetVisualDescendants().OfType<TextBlock>().Where(block => block.IsVisible).Select(block => block.Text ?? "");
        void RunSearch()
        {
            Find<Button>("RunAroundAnalysis").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
        }
    }
}
