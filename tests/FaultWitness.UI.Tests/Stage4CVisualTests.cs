using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using FaultWitness.App;
using FaultWitness.Core;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "ManualVisualArtifacts")]
public sealed class Stage4CVisualTests
{
    [AvaloniaFact]
    public void RenderSyntheticDashboardAndHealth()
    {
        var output = Environment.GetEnvironmentVariable("FAULTWITNESS_STAGE4C_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it"), DumpInspector = new StubInspector() });
        var window = new MainWindow(vm); window.Show();
        try
        {
            Capture(window, output, "home-no-analysis-it-light", 1280, 800);
            vm.SetResult(SyntheticResults.Create(0));
            Capture(window, output, "home-empty-it-light", 1280, 800);
            vm.SetResult(SyntheticResults.Create(16));
            foreach (var language in new[] { "it", "en" })
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                vm.ChangeSettings(vm.Settings with { Language = language, Theme = theme });
                foreach (var mode in new[] { DashboardMode.Essential, DashboardMode.Advanced })
                {
                    vm.SetDashboardMode(mode); vm.Navigate(AppPage.Home);
                    Capture(window, output, $"home-{mode}-{language}-{theme}", 1440, 900);
                }
                vm.Navigate(AppPage.Health);
                Capture(window, output, $"health-{language}-{theme}", 1440, 900);
            }
            vm.ChangeSettings(vm.Settings with { Language = "it", Theme = AppTheme.Light });
            vm.SetDashboardMode(DashboardMode.Advanced); vm.Navigate(AppPage.Home);
            Capture(window, output, "home-advanced-it-light-1280", 1280, 800);
            vm.OpenAnalyze(AnalysisMode.Around);
            Capture(window, output, "guided-it-light-1440", 1440, 900);
            var sample = SyntheticResults.Create(1);
            var candidate = new DumpArtifact(Guid.NewGuid(), "Synthetic-shared.dmp", DumpOrigin.Application, true);
            var crash = sample.Incidents[0] with { Category = IncidentCategory.ApplicationCrash, DumpArtifacts = [candidate], ArtifactCandidateCount = 1 };
            vm.SetResult(sample with { Incidents = [crash] }); vm.Select(vm.AllRows[0]);
            Capture(window, output, "incident-candidate-it-light", 1440, 900);
            vm.ChangeSettings(vm.Settings with { Language = "de", Theme = AppTheme.Light });
            vm.SetResult(SyntheticResults.Create(800)); vm.Navigate(AppPage.Health);
            Capture(window, output, "health-many-de-light", 560, 900);
        }
        finally { window.Close(); }
    }
    private sealed class StubInspector : IDumpInspector
    {
        public Task<DumpInspection> InspectAsync(Incident incident, DumpArtifact artifact, CancellationToken cancellationToken) =>
            Task.FromResult(new DumpInspection(artifact.Id, DumpFormat.Unknown, DumpReadStatus.Unavailable));
    }

    private static void Capture(MainWindow window, string output, string name, int width, int height)
    {
        window.Width = width; window.Height = height; window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Synthetic screen did not render.");
        frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
