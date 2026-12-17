using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;
using FaultWitness.Platform.Disk;

namespace FaultWitness.UI.Tests;

public sealed class DiskTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("fw-disk-");
    private string Child(string name) => Path.Combine(folder.FullName, name);
    private string Temporary => Child("settings.json.tmp");

    [AvaloniaFact]
    public void ShellRoutesWithoutCollectionAndDropsFolderFiltersOnDeparture()
    {
        var services = new TestServices();
        var window = AnalyzeCaptureNavigationTests.Open(services);
        try
        {
            AnalyzeCaptureNavigationTests.Click(window, "NavStorage");
            var storage = AnalyzeCaptureNavigationTests.Current<StorageView>(window);
            storage.FindControl<TextBox>("Exclusions")!.Text = "synthetic-secret";
            AnalyzeCaptureNavigationTests.Click(window, "NavMaintenance");
            AnalyzeCaptureNavigationTests.Current<MaintenanceView>(window);
            AnalyzeCaptureNavigationTests.Click(window, "NavStorage");
            Assert.True(string.IsNullOrEmpty(storage.FindControl<TextBox>("Exclusions")!.Text));
            Assert.Equal(0, services.AnalysisCalls);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PagesAreLocalizedAndIdleAcrossCultures()
    {
        using var vm = new MainViewModel(new DesktopServices(folder.FullName));
        var storage = new StorageView();
        var maintenance = new MaintenanceView();
        var window = new Window { Width = 480, Height = 720 };
        window.Show();
        try
        {
            foreach (var culture in vm.Text.SupportedCultures)
            {
                vm.Text.SetCulture(culture.Name);
                storage.Refresh(vm);
                maintenance.Refresh(vm);
                var labels = new DiskPresentation(culture);
                window.Content = storage;
                window.UpdateLayout();
                Assert.Contains(storage.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == labels["Storage"]);
                Assert.False(storage.FindControl<Button>("StartButton")!.IsEnabled);
                Assert.Null(storage.FindControl<ItemsControl>("VolumeList")!.ItemsSource);
                window.Content = maintenance;
                window.UpdateLayout();
                Assert.Contains(maintenance.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == labels["Maintenance"]);
                Assert.False(maintenance.FindControl<StackPanel>("Candidate")!.IsVisible);
                Assert.False(maintenance.FindControl<Panel>("Confirmation")!.IsVisible);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task SelectionAndReviewAreNotConsentToRename()
    {
        var services = new DesktopServices(folder.FullName);
        services.SaveSettings(new());
        File.Copy(Child("settings.json"), Temporary);
        File.SetLastWriteTimeUtc(Temporary, DateTime.UtcNow.AddDays(-8));
        using var vm = new MainViewModel(services);
        var page = new MaintenanceView();
        page.Refresh(vm);
        page.FindControl<Button>("PreviewButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && !page.FindControl<Button>("PreviewButton")!.IsEnabled; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.True(page.FindControl<StackPanel>("Candidate")!.IsVisible);
        Assert.StartsWith("1 ", page.FindControl<TextBlock>("OtherSize")!.Text, StringComparison.Ordinal);
        Assert.True(File.Exists(Temporary));
        Assert.False(page.FindControl<Button>("ReviewButton")!.IsEnabled);
        if (!OperatingSystem.IsWindows()) return;
        page.FindControl<CheckBox>("Selected")!.IsChecked = true;
        page.FindControl<Button>("ReviewButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(page.FindControl<Panel>("Confirmation")!.IsVisible);
        page.FindControl<CheckBox>("Selected")!.IsChecked = false;
        Assert.False(page.FindControl<Panel>("Confirmation")!.IsVisible);
        Assert.True(File.Exists(Temporary));
    }

    private void Seed()
    {
        File.WriteAllText(Child("settings.json"), "{}");
        File.WriteAllText(Temporary, "{}");
        File.SetLastWriteTimeUtc(Temporary, DateTime.UtcNow.AddDays(-8));
    }

    private SettingsMaintenance? Preview() => SettingsMaintenance.Preview(folder.FullName, static bytes => bytes.AsSpan().SequenceEqual("{}"u8));

    [Fact]
    public void SurveyExposesOriginsWithoutReadingFileContents()
    {
        Directory.CreateDirectory(Child("private"));
        File.WriteAllText(Child("private/secret.txt"), "hidden");
        Directory.CreateDirectory(Child("data"));
        File.WriteAllText(Child("data/example.PDF"), "abc");
        File.WriteAllText(Child("archive.zip"), "12345");
        var result = StorageSurvey.Measure(folder.FullName, ["PRIVATE"], null, TestContext.Current.CancellationToken);
        Assert.Equal(8, result.Totals.Logical);
        Assert.Equal(1, result.Totals.Excluded);
        Assert.Equal(2, result.Items.Count);
        Assert.Contains(result.Items, item => item.Group == FileGroup.Documents && item.RelativePath == Path.Combine("data", "example.PDF"));
        Assert.Equal(result.Items.Sum(i => i.Allocated), result.Totals.Allocated);
    }

    [Fact]
    public void CancelBeforeEnumeration()
    {
        var result = StorageSurvey.Measure(folder.FullName, [], null, new CancellationToken(true));
        Assert.True(result.Cancelled);
        Assert.Empty(result.Items);
    }

    [Fact]
    public void RefuseNetworkAndRelativePaths()
    {
        foreach (var root in new[] { @"\\bad.invalid\share", "relative" })
        {
            var result = StorageSurvey.Measure(root, [], null, TestContext.Current.CancellationToken);
            Assert.Equal(1, result.Totals.Skipped);
            Assert.Empty(result.Items);
        }
    }

    [Fact]
    public void HardLinksCountOnceAndBlockMaintenance()
    {
        Seed();
        if (!OperatingSystem.IsWindows()) return;
        Assert.True(CreateHardLinkW(Child("alias.txt"), Temporary, 0));
        var result = StorageSurvey.Measure(folder.FullName, [], null, TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Totals.Duplicates);
        Assert.Equal(4, result.Totals.Logical);
        Assert.Null(Preview());
    }

    [Fact]
    public void RoundTripLeavesEvidenceAndSettingsAlone()
    {
        Seed();
        File.WriteAllText(Child("crash.dmp"), "evidence");
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.False(operation.Restore);
        if (!OperatingSystem.IsWindows())
        {
            Assert.False(operation.TryApply());
            Assert.True(File.Exists(Temporary));
            return;
        }
        Assert.True(operation.TryApply());
        Assert.False(File.Exists(Temporary));
        var undo = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.True(undo.Restore);
        Assert.True(undo.TryApply());
        Assert.Equal("{}", File.ReadAllText(Temporary));
        Assert.Equal("{}", File.ReadAllText(Child("settings.json")));
        Assert.Equal("evidence", File.ReadAllText(Child("crash.dmp")));
    }

    [Fact]
    public void ExclusiveWriterIsSkippedWithoutLosingOtherResults()
    {
        Seed();
        using var locked = File.Open(Temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        if (OperatingSystem.IsWindows()) Assert.Null(Preview());
        var result = StorageSurvey.Measure(folder.FullName, [], null, TestContext.Current.CancellationToken);
        Assert.Contains(result.Items, entry => entry.RelativePath == "settings.json");
        Assert.Equal(2, result.Items.Count + result.Totals.Skipped);
    }

    [Fact]
    public void RefuseContentChangeEvenWhenMetadataMatches()
    {
        Seed();
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        var timestamp = File.GetLastWriteTimeUtc(Temporary);
        File.WriteAllText(Temporary, "[]");
        File.SetLastWriteTimeUtc(Temporary, timestamp);
        Assert.False(operation.TryApply());
        Assert.Equal("[]", File.ReadAllText(Temporary));
    }

    [Fact]
    public void ReplacementWithMatchingSizeAndDateIsRefused()
    {
        Seed();
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        var timestamp = File.GetLastWriteTimeUtc(Temporary);
        File.Move(Temporary, Child("original"));
        File.WriteAllText(Temporary, "{}");
        File.SetLastWriteTimeUtc(Temporary, timestamp);
        Assert.False(operation.TryApply());
        Assert.True(File.Exists(Temporary));
    }

    [Fact]
    public void UntrackedParkedFileIsNotARestoreCandidate()
    {
        Seed();
        File.Move(Temporary, Child(SettingsMaintenance.Parked));
        Assert.Null(Preview());
        Assert.True(File.Exists(Child(SettingsMaintenance.Parked)));
    }

    [Fact]
    public void ReopeningRefusesAnIdenticalButDifferentParkedFile()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        Assert.True(Assert.IsType<SettingsMaintenance>(Preview()).TryApply());
        var parked = Child(SettingsMaintenance.Parked);
        var original = Child("original");
        File.Move(parked, original);
        File.Copy(original, parked);
        Assert.Equal(File.GetLastWriteTimeUtc(original), File.GetLastWriteTimeUtc(parked));
        Assert.Null(Preview());
        Assert.False(File.Exists(Temporary));
    }

    [Fact]
    public void ReopeningRefusesAnInPlaceEditEvenIfBothSettingsFilesValidate()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        Assert.True(Assert.IsType<SettingsMaintenance>(Preview()).TryApply());
        var parked = Child(SettingsMaintenance.Parked);
        var date = File.GetLastWriteTimeUtc(parked);
        File.WriteAllText(parked, "[]");
        File.SetLastWriteTimeUtc(parked, date);
        Assert.Null(SettingsMaintenance.Preview(folder.FullName, static bytes => bytes.Length == 2));
    }

    [Fact]
    public void RemovingRecoveryJournalAfterPreviewBlocksRestore()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        Assert.True(Assert.IsType<SettingsMaintenance>(Preview()).TryApply());
        var undo = Assert.IsType<SettingsMaintenance>(Preview());
        File.Move(Child("faultwitness-maintenance.v1"), Child("prior"));
        Assert.False(undo.TryApply());
        Assert.False(File.Exists(Temporary));
        Assert.True(File.Exists(Child(SettingsMaintenance.Parked)));
    }

    [Fact]
    public void ProfileFootprintCountsOnlyTopLevelMatchingOldCopiesAndHistory()
    {
        Assert.Equal(new ProfileFootprint(0, 0, 0, false), ProfileFootprint.Inspect(folder.FullName));
        const string old = "settings.json.0123456789ABCDEF0123456789abcdef.tmp";
        File.WriteAllText(Child("faultwitness.db"), "123");
        File.WriteAllText(Child("faultwitness.db-wal"), "45");
        File.WriteAllText(Child("faultwitness.db-shm"), "ignored");
        Directory.CreateDirectory(Child("nested"));
        foreach (var name in new[] { old, "nested/" + old, old + ".dmp", old.Replace('F', 'Z'), "settings.json.invalid.tmp" })
        {
            File.WriteAllText(Child(name), "abcd");
            File.SetLastWriteTimeUtc(Child(name), DateTime.UtcNow.AddDays(-8));
        }
        File.WriteAllText(Child("settings.json.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.tmp"), "fresh");
        Assert.Equal(new ProfileFootprint(5, 1, 4, false), ProfileFootprint.Inspect(folder.FullName));
        Assert.Equal("abcd", File.ReadAllText(Child(old)));
    }

    [Fact]
    public void CurrentAndLegacyDuplicateCopiesAgreeWithTheProfileCount()
    {
        Seed();
        const string generated = "settings.json.0123456789ABCDEF0123456789abcdef.tmp";
        File.Copy(Temporary, Child(generated));
        Assert.Equal(new ProfileFootprint(0, 2, 4, false), ProfileFootprint.Inspect(folder.FullName));
        var op = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.Equal(generated, op.Name);
        if (!OperatingSystem.IsWindows()) { Assert.False(op.TryApply()); return; }
        Assert.True(op.TryApply());
        Assert.Equal(new ProfileFootprint(0, 1, 2, false), ProfileFootprint.Inspect(folder.FullName));
        var restore = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.True(restore.Restore);
        Assert.Equal(generated, restore.Destination);
        Assert.True(restore.TryApply());
        Assert.Equal("{}", File.ReadAllText(Child(generated)));
        Assert.True(File.Exists(Temporary));
    }

    [Fact]
    public void GeneratedCopyCannotBeRestoredUnderADifferentName()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        var original = Child("settings.json.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.tmp");
        File.Move(Temporary, original);
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.True(operation.TryApply());
        File.Move(Child(operation.Destination), Child(SettingsMaintenance.Parked));
        Assert.Null(Preview());
        Assert.False(File.Exists(Temporary));
        Assert.True(File.Exists(Child(SettingsMaintenance.Parked)));
    }

    [Fact]
    public void TwoPreviewsCannotDisplaceEachOthersRecovery()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        var stale = Assert.IsType<SettingsMaintenance>(Preview());
        var other = Child("settings.json.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.tmp");
        File.Copy(Temporary, other);
        var current = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.True(current.TryApply());
        Assert.False(stale.TryApply());
        Assert.True(File.Exists(Temporary));
        Assert.True(Assert.IsType<SettingsMaintenance>(Preview()).TryApply());
        Assert.True(File.Exists(other));
    }

    [Fact]
    public void ProfileFootprintDistinguishesUncertainHistoryFromEmpty()
    {
        Assert.Equal(new ProfileFootprint(null, 0, 0, true), ProfileFootprint.Inspect(Child("absent")));
        Assert.Equal(new ProfileFootprint(null, 0, 0, true), ProfileFootprint.Inspect("relative"));
        File.WriteAllText(Child("faultwitness.db-wal"), "unpaired");
        Assert.Equal(new ProfileFootprint(null, 0, 0, true), ProfileFootprint.Inspect(folder.FullName));
    }

    [Fact]
    public void ProfileFootprintSkipsHardLinkedHistoryAndTemporaryFiles()
    {
        if (!OperatingSystem.IsWindows()) return;
        const string name = "settings.json.0123456789ABCDEF0123456789abcdef.tmp";
        File.WriteAllText(Child("protected"), "private");
        File.SetLastWriteTimeUtc(Child("protected"), DateTime.UtcNow.AddDays(-8));
        Assert.True(CreateHardLinkW(Child(name), Child("protected"), 0));
        Assert.True(CreateHardLinkW(Child("faultwitness.db"), Child("protected"), 0));
        Assert.Equal(new ProfileFootprint(null, 0, 0, true), ProfileFootprint.Inspect(folder.FullName));
    }

    [Fact]
    public void JournalSurvivesReopeningAndRecordsUnfinishedRename()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        Assert.True(Assert.IsType<SettingsMaintenance>(Preview()).TryApply());
        var first = Assert.Single(MaintenanceJournal.Read(folder.FullName));
        Assert.False(first.Restore);
        Assert.Equal(MaintenanceOutcome.Completed, first.Outcome);
        Assert.Equal(2, first.Bytes);
        var path = Child("faultwitness-maintenance.v1");
        var raw = File.ReadAllBytes(path);
        Assert.Equal(128, raw.Length);
        Assert.DoesNotContain("settings.json", System.Text.Encoding.UTF8.GetString(raw), StringComparison.OrdinalIgnoreCase);
        // Model termination after rename but before the outcome was flushed.
        File.WriteAllBytes(path, raw[..64]);
        Assert.Equal(MaintenanceOutcome.Pending, Assert.Single(MaintenanceJournal.Read(folder.FullName)).Outcome);
        var undo = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.True(undo.Restore);
        Assert.True(undo.TryApply());
        var history = MaintenanceJournal.Read(folder.FullName);
        Assert.Equal(2, history.Count);
        Assert.True(history[0].Restore);
        Assert.Equal(MaintenanceOutcome.Completed, history[0].Outcome);
        Assert.True(File.Exists(Temporary));
    }

    [Fact]
    public void CorruptOrLinkedJournalBlocksActionWithoutWriting()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        var journal = Child("faultwitness-maintenance.v1");
        File.WriteAllText(journal, "protected");
        Assert.False(operation.TryApply());
        Assert.Equal("protected", File.ReadAllText(journal));
        File.Move(journal, Child("protected.log"));
        Assert.True(CreateHardLinkW(journal, Child("protected.log"), 0));
        Assert.False(operation.TryApply());
        Assert.Equal("protected", File.ReadAllText(Child("protected.log")));
        Assert.True(File.Exists(Temporary));
    }

    [Fact]
    public void ReplacingParentEvenWithOriginalFilesInvalidatesPreview()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        var profile = Child("profile");
        var prior = Child("prior");
        Directory.CreateDirectory(profile);
        File.Move(Temporary, Path.Combine(profile, "settings.json.tmp"));
        File.Move(Child("settings.json"), Path.Combine(profile, "settings.json"));
        var operation = Assert.IsType<SettingsMaintenance>(SettingsMaintenance.Preview(profile, static bytes => bytes.AsSpan().SequenceEqual("{}"u8)));
        Directory.Move(profile, prior);
        Directory.CreateDirectory(profile);
        File.Move(Path.Combine(prior, "settings.json"), Path.Combine(profile, "settings.json"));
        File.Move(Path.Combine(prior, operation.Name), Path.Combine(profile, operation.Name));
        Assert.False(operation.TryApply());
        Assert.False(File.Exists(Path.Combine(profile, operation.Destination)));
        Assert.True(File.Exists(Path.Combine(profile, operation.Name)));
    }

    [Fact]
    public void NewHardLinkAfterPreviewBlocksRename()
    {
        if (!OperatingSystem.IsWindows()) return;
        Seed();
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        Assert.True(CreateHardLinkW(Child("protected.dmp"), Temporary, 0));
        Assert.False(operation.TryApply());
        Assert.True(File.Exists(Temporary));
        Assert.Equal("{}", File.ReadAllText(Child("protected.dmp")));
    }

    [Fact]
    public void ConcurrentDestinationIsNeverOverwritten()
    {
        Seed();
        var operation = Assert.IsType<SettingsMaintenance>(Preview());
        File.WriteAllText(Child(operation.Destination), "protected");
        Assert.False(operation.TryApply());
        Assert.Equal("protected", File.ReadAllText(Child(operation.Destination)));
        Assert.True(File.Exists(Temporary));
    }

    [Fact]
    public void IgnoreActiveAndNonDuplicateSettings()
    {
        Seed();
        File.SetLastWriteTimeUtc(Temporary, DateTime.UtcNow);
        Assert.Null(Preview());
        File.WriteAllText(Temporary, "private");
        File.SetLastWriteTimeUtc(Temporary, DateTime.UtcNow.AddDays(-8));
        Assert.Null(Preview());
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool CreateHardLinkW(string name, string target, nint security);

    public void Dispose() => folder.Delete(true);
}
