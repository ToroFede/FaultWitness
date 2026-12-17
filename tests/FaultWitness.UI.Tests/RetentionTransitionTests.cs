using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.Media.Imaging;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.Core;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Persistence")]
public sealed class RetentionTransitionTests
{
    [AvaloniaFact]
    public async Task ZeroDaysRequiresConfirmationAndReenableKeepsCurrentTrialsInMemory()
    {
        var dir = Directory.CreateTempSubdirectory("fw-retention-");
        try
        {
            var service = new TestServices { DataDirectory = dir.FullName, Settings = new("it", AppTheme.Light, RetentionDays: 30, ReduceMotion: true) };
            using var vm = new MainViewModel(service);
            var result = UnifiedEvidenceTests.Create();
            await vm.FollowUp.BeginAsync(result.Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash), false, result);
            var path = Path.Combine(dir.FullName, "follow-up.json");
            var bytes = File.ReadAllBytes(path);
            var window = new MainWindow(vm);
            try
            {
                VisualRenderGeometry.ShowAtRequestedGeometry(window, 1280, 800);
                vm.Navigate(AppPage.Settings);
                window.UpdateLayout();
                var selector = Find<ComboBox>("RetentionSelector");
                selector.SelectedIndex = 0;
                Assert.Equal(30, service.Settings.RetentionDays);
                if (Environment.GetEnvironmentVariable("FW_RENDER") is { Length: > 0 } output)
                {
                    window.UpdateLayout();
                    Find<Button>("CancelRetention").BringIntoView();
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                    using var frame = window.CaptureRenderedFrame()!;
                    frame.Save(Path.Combine(output, "retention-confirm.png"), new PngBitmapEncoderOptions());
                }
                Click("CancelRetention");
                Assert.Equal(2, selector.SelectedIndex);
                Assert.Equal(bytes, File.ReadAllBytes(path));

                selector.SelectedIndex = 0;
                Click("ConfirmRetention");
                await vm.FollowUp.Ready;
                Assert.Equal(0, service.Settings.RetentionDays);
                Assert.False(File.Exists(path));
                Assert.NotNull(vm.FollowUp.Current);
                await vm.FollowUp.NoteAsync(TrialDeclaration.Closed);
                selector.SelectedIndex = 2;
                Click("ConfirmRetention");
                await vm.FollowUp.Ready;
                await vm.FollowUp.NoteAsync(TrialDeclaration.Completed);
                Assert.Equal(30, service.Settings.RetentionDays);
                Assert.Equal(TrialDeclaration.Completed, vm.FollowUp.Current!.Declaration);
                Assert.False(vm.FollowUp.Persistent);
                Assert.False(File.Exists(path));
                var restart = new FollowUpWorkflow(dir.FullName, service.Settings.RetentionDays);
                await restart.Ready;
                Assert.Null(restart.Current);
                await vm.ClearDataAsync();
                Assert.Null(vm.FollowUp.Current);

                T Find<T>(string name) where T : Control =>
                    window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
                void Click(string name)
                {
                    var button = Find<Button>(name);
                    Assert.True(button.IsEffectivelyVisible);
                    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    window.UpdateLayout();
                }
            }
            finally { window.Close(); }
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task ReenableDuringQueuedTrialLeavesCaseVolatileAndRecoveryJournalIntact()
    {
        var dir = Directory.CreateTempSubdirectory("fw-queued-policy-");
        try
        {
            var token = TestContext.Current.CancellationToken;
            var service = new DesktopServices(dir.FullName);
            var scan = UnifiedEvidenceTests.Create();
            var incident = scan.Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash);
            var metadata = new ScanHistoryMetadata("recent", scan.StartedUtc, scan.FinishedUtc, 100, 1, 0, 0, null);
            await service.SaveAsync(scan, 30, metadata, token);
            var journal = new CaptureJournalStore(Path.Combine(dir.FullName, "faultwitness.db"));
            var entry = new CaptureJournalEntry(Guid.NewGuid(), CaptureOperation.ConfigureApplicationCrashDump,
                "Example.exe", DateTimeOffset.UtcNow, true, new(false), new(true, 1, 3, CrashCapturePolicy.Folder));
            await journal.SaveAsync(entry, token);
            service.SaveSettings(new(RetentionDays: 0));
            await service.SaveAsync(SyntheticResults.Create(2), 0, metadata, token);
            Assert.Single(await service.LoadHistoryAsync(token));

            var workflow = new FollowUpWorkflow(dir.FullName, 0);
            var begin = workflow.BeginAsync(incident, false, scan);
            service.SaveSettings(new(RetentionDays: 30));
            var enabled = workflow.RetainAsync(30);
            await Task.WhenAll(begin, enabled);
            Assert.NotNull(workflow.Current);
            Assert.False(workflow.Persistent);
            Assert.False(File.Exists(Path.Combine(dir.FullName, "follow-up.json")));
            Assert.Single(await service.LoadHistoryAsync(token));
            Assert.Equal(entry.ActionId, Assert.Single(await journal.LoadAsync(token)).ActionId);
            await service.ClearAsync(token);
            Assert.Empty(await service.LoadHistoryAsync(token));
            Assert.Equal(entry.ActionId, Assert.Single(await journal.LoadAsync(token)).ActionId);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            dir.Delete(true);
        }
    }

    [Fact]
    public async Task InterruptedWritesNeverReplaceTheCommittedCaseOrReviveItAfterZero()
    {
        var dir = Directory.CreateTempSubdirectory("fw-interrupted-");
        try
        {
            var store = new FollowUpStore(dir.FullName);
            var token = TestContext.Current.CancellationToken;
            var incident = UnifiedEvidenceTests.Create().Incidents.First(i => i.Category == IncidentCategory.ApplicationCrash);
            var current = FollowUpCase.Start(incident, false, DateTimeOffset.UtcNow)!;
            await store.SaveAsync(current, 30, token);
            var partial = Path.Combine(dir.FullName, $"follow-up.{Guid.NewGuid():N}.tmp");
            var unrelated = Path.Combine(dir.FullName, "follow-up.unrelated.tmp");
            File.WriteAllText(partial, "{");
            File.WriteAllText(unrelated, "unrelated");
            Assert.Equal(current.SignatureKey, (await store.LoadAsync(30, token))!.SignatureKey);
            Assert.False(File.Exists(partial));

            var settings = new DesktopServices(dir.FullName);
            settings.SaveSettings(new(RetentionDays: 0));
            // Simulate process termination after committing settings but before the queued deletion.
            File.Copy(Path.Combine(dir.FullName, "follow-up.json"), partial);
            settings = new DesktopServices(dir.FullName);
            Assert.Equal(0, settings.LoadSettings().RetentionDays);
            settings.SaveSettings(new(RetentionDays: 30));
            Assert.Null(await store.LoadAsync(30, token));
            Assert.False(File.Exists(partial));
            Assert.True(File.Exists(unrelated));

            await store.SaveAsync(current with { CreatedUtc = current.CreatedUtc.AddDays(-31) }, 90, token);
            Assert.Null(await store.LoadAsync(30, token));
            Assert.Null(await store.LoadAsync(90, token));
        }
        finally { dir.Delete(true); }
    }
}
