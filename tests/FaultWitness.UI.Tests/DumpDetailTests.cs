using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

public sealed class DumpDetailTests
{
    [AvaloniaFact]
    public async Task DetailAnalyzesCancelsAndRendersLocalMetadata()
    {
        var result = SyntheticResults.Create(1);
        var artifact = new DumpArtifact(Guid.NewGuid(), "Example.exe.414.dmp", DumpOrigin.Application);
        var source = result.Incidents[0].AnchorEvent with { Provider = "Application Error", ProcessId = 414, Module = "Example.exe" };
        var original = result.Incidents[0] with
        {
            Category = IncidentCategory.ApplicationCrash, AnchorEvent = source, SourceEvents = [source], Findings = [],
            ArtifactCandidateCount = 1, DumpArtifacts = [artifact]
        };
        var analyzer = new TestInspector();
        using var model = new MainViewModel(new TestServices { DumpInspector = analyzer });
        model.ChangeSettings(model.Settings with { Language = "it", Theme = AppTheme.Light, ReduceMotion = true });
        model.SetResult(result with { Incidents = [original] });
        var window = new MainWindow(model);
        try
        {
            window.Show();
            model.SetDashboardMode(DashboardMode.Advanced); model.Select(Assert.Single(model.AllRows));
            window.Width = 1360;
            window.Height = 945;
            window.UpdateLayout();
            var button = FindButton("AnalyzeDumpButton");
            Assert.Contains(artifact.Path, AutomationProperties.GetName(button), StringComparison.Ordinal);
            Click(button);
            Assert.True(model.DumpReading);
            var cancel = FindButton("CancelDumpRead");
            Assert.True(cancel.IsVisible);
            Click(cancel);
            await analyzer.Returned.Task;
            await AwaitIdleAsync(model);
            Assert.Equal(DumpReadStatus.Cancelled, Assert.Single(model.Selected!.Incident.DumpInspections).Status);
            analyzer.WaitForCancel = false;
            window.UpdateLayout();
            Click(FindButton("AnalyzeDumpButton"));
            await AwaitIdleAsync(model);
            window.UpdateLayout();
            Assert.Equal(DumpAssociation.Confirmed, Assert.Single(model.Selected!.Incident.DumpInspections).Association);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                block => block.IsVisible && block.Text == model.Text.Get("DumpLinkConfirmed"));
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                block => block.IsVisible && block.Text?.Contains("0x80000003", StringComparison.Ordinal) == true);
            var output = Environment.GetEnvironmentVariable("FAULTWITNESS_DUMP_SCREENSHOT");
            if (!string.IsNullOrEmpty(output))
            {
                window.UpdateLayout();
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(output, new PngBitmapEncoderOptions());
            }
        }
        finally { window.Close(); }

        Button FindButton(string name) => window.GetVisualDescendants().OfType<Button>().Single(item => item.Name == name);
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private static async Task AwaitIdleAsync(MainViewModel model)
    {
        for (var attempt = 0; model.DumpReading && attempt < 20; attempt++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
        }
        Assert.False(model.DumpReading);
    }

    private sealed class TestInspector : IDumpInspector
    {
        public bool WaitForCancel { get; set; } = true;
        public TaskCompletionSource Returned { get; } = new();

        public async Task<DumpInspection> InspectAsync(Incident incident, DumpArtifact artifact, CancellationToken cancellationToken)
        {
            if (WaitForCancel)
            {
                try { await Task.Delay(Timeout.Infinite, cancellationToken); }
                finally { Returned.TrySetResult(); }
            }
            var metadata = new DumpMetadata(incident.StartTimeUtc, 0, 414, incident.StartTimeUtc.AddMinutes(-2),
                DumpArchitecture.X64, DumpArchitecture.X64, new DumpExceptionRecord(0x80000003, 0x14000121e, 37),
                [new DumpModule("Example.exe", 0x140000000, 65536, new Version(1, 2, 3, 4), 0),
                 new DumpModule("SyntheticOverlay.dll", 0x140020000, 65536, null, 0)], true, true, false);
            return new(artifact.Id, DumpFormat.Application, DumpReadStatus.Read, DumpAssociation.Confirmed, metadata);
        }
    }
}
