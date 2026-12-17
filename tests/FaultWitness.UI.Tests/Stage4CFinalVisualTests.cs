using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Input;
using FaultWitness.App.Presentation;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using FaultWitness.App;
using FaultWitness.Core;
using FaultWitness.Storage;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "ManualVisualArtifacts")]
public sealed class Stage4CFinalVisualTests
{
    [AvaloniaFact]
    public void RenderUnifiedFixture()
    {
        var output = Environment.GetEnvironmentVariable("FAULTWITNESS_STAGE4C_FINAL_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm); window.Show();
        try
        {
            Capture(window, output, "home-no-analysis-Light", 1440, 900);
            vm.SetResult(SyntheticResults.Create(0));
            Capture(window, output, "home-empty-Light", 1440, 900);
            var fixture = Fixture();
            Assert.Equal(3, fixture.Incidents.Count);
            Assert.Equal(8, fixture.Incidents.Sum(i => i.SourceEvents.Count));
            vm.SetResult(fixture);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                vm.ChangeSettings(vm.Settings with { Language = "it", Theme = theme });
                foreach (var mode in new[] { DashboardMode.Essential, DashboardMode.Advanced })
                {
                    vm.SetDashboardMode(mode); vm.Navigate(AppPage.Home); Capture(window, output, $"home-{mode}-{theme}", 1440, 900);
                }
            }
            vm.SetDashboardMode(DashboardMode.Essential); vm.Navigate(AppPage.Home);
            Capture(window, output, "home-narrow", 560, 900);
            vm.ChangeSettings(vm.Settings with { Language = "en", Theme = AppTheme.Light });
            vm.SetDashboardMode(DashboardMode.Advanced);
            Capture(window, output, "home-Advanced-en-1280", 1280, 800);
            vm.SetResult(fixture with { Coverage = [fixture.Coverage[0]] });
            Capture(window, output, "home-Advanced-complete", 1440, 900);
            vm.ChangeSettings(vm.Settings with { Language = "de", Theme = AppTheme.Light });
            vm.SetResult(SyntheticResults.Create(800));
            Capture(window, output, "home-Advanced-many-de", 1440, 900);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void HealthSelectionAndExpansionRemainIndependentInTheRenderedView()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm) { Width = 1440, Height = 900 };
        window.Show();
        try
        {
            vm.SetResult(Fixture());
            vm.Navigate(AppPage.Health);
            window.UpdateLayout();
            var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var presentation = Assert.IsType<HealthPresentation>(health.DataContext);
            Assert.Equal(2, presentation.Groups.Count);
            var initial = presentation.SelectedGroup!;
            Assert.True(initial.IsSelected);
            Assert.True(initial.IsExpanded);
            var secondKey = presentation.Groups.Single(group => group.Key != initial.Key).Key;
            var expand = health.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => button.Name == "HealthGroupExpandButton" && button.DataContext is HealthGroupPresentation group && group.Key == secondKey);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(expand)));
            Assert.True(expand.Focus());
            window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, null);
            window.UpdateLayout();
            Assert.Equal(initial.Key, presentation.SelectedGroup?.Key);
            Assert.True(presentation.Groups.Single(group => group.Key == secondKey).IsExpanded);
            Assert.True(presentation.Groups.Single(group => group.Key == initial.Key).IsSelected);
            Assert.False(presentation.Groups.Single(group => group.Key == secondKey).IsSelected);

            var expandPoint = expand.TranslatePoint(new Avalonia.Point(expand.Bounds.Width / 2, expand.Bounds.Height / 2), window)!.Value;
            window.MouseMove(expandPoint);
            window.MouseDown(expandPoint, MouseButton.Left);
            window.MouseUp(expandPoint, MouseButton.Left);
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(presentation.Groups.Single(group => group.Key == secondKey).IsExpanded);
            Assert.Equal(initial.Key, presentation.SelectedGroup?.Key);

            var select = health.GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "HealthGroupSelectButton" && button.DataContext is HealthGroupPresentation group && group.Key == secondKey);
            var selectPoint = select.TranslatePoint(new Avalonia.Point(select.Bounds.Width / 2, select.Bounds.Height / 2), window)!.Value;
            window.MouseMove(selectPoint);
            window.MouseDown(selectPoint, MouseButton.Left);
            window.MouseUp(selectPoint, MouseButton.Left);
            window.UpdateLayout();
            Assert.Equal(secondKey, presentation.SelectedGroup?.Key);
            Assert.True(presentation.Groups.Single(group => group.Key == secondKey).IsSelected);
            Assert.False(presentation.Groups.Single(group => group.Key == secondKey).IsExpanded);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ReturningFromHealthIncidentRestoresOccurrenceFocus()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm) { Width = 1440, Height = 900 };
        window.Show();
        try
        {
            vm.SetResult(Fixture());
            vm.Navigate(AppPage.Health);
            window.UpdateLayout();
            var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            health.FindControl<Expander>("HealthGroupOccurrencesDisclosure")!.IsExpanded = true;
            window.UpdateLayout();
            var occurrence = health.GetVisualDescendants().OfType<Button>()
                .First(button => button.DataContext is IncidentRow);
            var incident = Assert.IsType<IncidentRow>(occurrence.DataContext);
            Assert.True(occurrence.Focus());
            occurrence.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Equal(AppPage.Detail, vm.Page);

            var detail = Assert.IsType<FaultWitness.App.Views.Pages.IncidentDetailView>(window.FindControl<ContentControl>("PageHost")!.Content);
            detail.FindControl<Button>("DetailBack")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal(AppPage.Health, vm.Page);
            Assert.Same(health, window.FindControl<ContentControl>("PageHost")!.Content);
            var restored = health.GetVisualDescendants().OfType<Button>()
                .Single(button => button.DataContext is IncidentRow row && row.Incident.Id == incident.Incident.Id);
            Assert.True(restored.IsFocused);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void HealthRowsSwitchBetweenWideAndCompactLayoutsWhileThePageStaysOpen()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm) { Width = 1440, Height = 900 };
        window.Show();
        try
        {
            vm.SetResult(Fixture());
            vm.Navigate(AppPage.Health);
            window.UpdateLayout();
            var host = window.FindControl<ContentControl>("PageHost")!;
            var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(host.Content);
            var presentation = Assert.IsType<HealthPresentation>(health.DataContext);
            Assert.All(presentation.Groups, group => Assert.False(group.IsCompactLayout));
            Assert.False(presentation.IsCompactLayout);
            Assert.True(health.FindControl<Border>("HealthColumnHeaders")!.IsVisible);
            AssertHealthColumnGeometry(health, presentation.SelectedGroup!);
            AssertDisclosureReachable(health, presentation.SelectedGroup!);

            window.Width = 900;
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Same(health, host.Content);
            Assert.All(presentation.Groups, group => Assert.True(group.IsCompactLayout));
            Assert.True(presentation.IsCompactLayout);
            Assert.False(health.FindControl<Border>("HealthColumnHeaders")!.IsVisible);
            AssertCompactHealthRowGeometry(health, presentation.SelectedGroup!);

            window.Width = 1280;
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Same(health, host.Content);
            Assert.All(presentation.Groups, group => Assert.False(group.IsCompactLayout));
            Assert.False(presentation.IsCompactLayout);
            Assert.True(health.FindControl<Border>("HealthColumnHeaders")!.IsVisible);

            var list = health.FindControl<ListBox>("HealthGroupList")!;
            list.MaxHeight = 140;
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var scrollbar = list.GetVisualDescendants().OfType<ScrollBar>()
                .Single(item => item.Orientation == Avalonia.Layout.Orientation.Vertical);
            Assert.True(scrollbar.IsVisible);
            Assert.True(scrollbar.Bounds.Width > 0);
            var headers = health.FindControl<Border>("HealthColumnHeaders")!;
            Assert.InRange(Math.Abs(headers.Padding.Right - (1 + scrollbar.Bounds.Width)), 0, 1);
            AssertHealthColumnGeometry(health, presentation.SelectedGroup!);
        }
        finally { window.Close(); }
    }

    private static void AssertHealthColumnGeometry(FaultWitness.App.Views.Pages.HealthView health, HealthGroupPresentation group)
    {
        var pairs = new (string Header, string Row)[]
        {
            ("HealthHeaderFamily", "HealthRowFamily"),
            ("HealthHeaderSeverity", "HealthRowSeverity"),
            ("HealthHeaderIncidents", "HealthRowIncidentCount"),
            ("HealthHeaderLastOccurrence", "HealthRowLastOccurrence"),
            ("HealthHeaderRecurrence", "HealthRowRecurrence")
        };
        foreach (var (headerName, rowName) in pairs)
        {
            var controls = health.GetVisualDescendants().OfType<Control>().ToArray();
            var header = controls.Single(control => control.Name == headerName);
            var row = controls.Single(control => control.Name == rowName && ReferenceEquals(control.DataContext, group));
            var selectButton = row.GetVisualAncestors().OfType<Button>().First(button => button.Name == "HealthGroupSelectButton");
            var listItem = row.GetVisualAncestors().OfType<ListBoxItem>().Single();
            var contentGrid = Assert.IsType<Grid>(selectButton.Content);
            var headerX = header.TranslatePoint(new Avalonia.Point(0, 0), health)!.Value.X;
            var rowX = row.TranslatePoint(new Avalonia.Point(0, 0), health)!.Value.X;
            Assert.InRange(Math.Abs(headerX - rowX), 0, 1);
            Assert.True(Math.Abs(header.Bounds.Width - row.Bounds.Width) <= 1,
                $"{headerName}/{rowName}: header={header.Bounds.Width} row={row.Bounds.Width}; header grid={health.FindControl<Grid>("HealthHeaderGrid")!.Bounds.Width}, list={health.FindControl<ListBox>("HealthGroupList")!.Bounds.Width}, item={listItem.Bounds.Width}, button={selectButton.Bounds.Width}, content={contentGrid.Bounds.Width}, parent={row.Parent?.GetType().Name}");
        }
    }

    private static void AssertDisclosureReachable(FaultWitness.App.Views.Pages.HealthView health, HealthGroupPresentation group)
    {
        var disclosure = health.GetVisualDescendants().OfType<ToggleButton>()
            .Single(button => button.Name == "HealthGroupExpandButton" && ReferenceEquals(button.DataContext, group));
        Assert.True(disclosure.IsEffectivelyVisible);
        Assert.True(disclosure.Bounds.Width >= 36);
        Assert.True(disclosure.Bounds.Height >= 36);
        Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(disclosure)));
    }

    private static void AssertCompactHealthRowGeometry(FaultWitness.App.Views.Pages.HealthView health, HealthGroupPresentation group)
    {
        var controls = health.GetVisualDescendants().OfType<Control>().ToArray();
        var compact = controls.Single(control => control.Name == "HealthCompactDetails" && ReferenceEquals(control.DataContext, group));
        var select = compact.GetVisualAncestors().OfType<Button>().Single(button => button.Name == "HealthGroupSelectButton");
        Assert.True(compact.Bounds.Width >= select.Bounds.Width * 0.8,
            $"Compact family details use {compact.Bounds.Width:0.##} of {select.Bounds.Width:0.##} row pixels.");
    }

    [AvaloniaFact]
    public void LostDisclosureFocusRestoresKeyboardSelection()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm) { Width = 1440, Height = 900 };
        window.Show();
        try
        {
            vm.SetResult(Fixture());
            vm.Navigate(AppPage.Health);
            window.UpdateLayout();
            var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var presentation = Assert.IsType<HealthPresentation>(health.DataContext);
            var selected = presentation.SelectedGroup!;
            var next = presentation.Groups.Single(group => group.Key != selected.Key);
            var disclosure = health.GetVisualDescendants().OfType<ToggleButton>()
                .Single(button => button.Name == "HealthGroupExpandButton" && button.DataContext is HealthGroupPresentation group && group.Key == next.Key);
            var list = health.FindControl<ListBox>("HealthGroupList")!;
            var selectedItem = list.GetVisualDescendants().OfType<ListBoxItem>()
                .Single(item => item.DataContext is HealthGroupPresentation group && group.Key == selected.Key);
            Assert.True(disclosure.Focus());
            var suppressField = typeof(FaultWitness.App.Views.Pages.HealthView).GetField("suppressExpansionSelection", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            var pressed = typeof(FaultWitness.App.Views.Pages.HealthView).GetMethod("ExpansionPointerPressed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            pressed.Invoke(health, [disclosure, null]); // Begin the disclosure interaction before its focus is interrupted.
            Assert.True((bool)suppressField.GetValue(health)!);
            Assert.True(selectedItem.Focus()); // Cancel the pending disclosure activation by moving focus.
            Assert.False((bool)suppressField.GetValue(health)!);
            window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            window.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
            window.UpdateLayout();

            Assert.Equal(next.Key, presentation.SelectedGroup?.Key);
            Assert.False(next.IsExpanded);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CompactNavigationCanReopenAndKeepsAccessibleDestinationNames()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it", WindowWidth: 900, WindowHeight: 800) });
        var window = new MainWindow(vm) { Width = 900, Height = 800 };
        window.Show();
        try
        {
            window.UpdateLayout();
            var toggle = window.FindControl<Button>("NavigationToggle")!;
            var health = window.FindControl<Button>("NavHealth")!;
            Assert.True(toggle.IsVisible);
            Assert.Equal(vm.Text.Get("ExpandNavigation"), AutomationProperties.GetName(toggle));
            Assert.Equal(vm.Text.Get("Health"), AutomationProperties.GetName(health));
            Assert.Equal(vm.Text.Get("Health"), ToolTip.GetTip(health));

            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Equal(vm.Text.Get("CollapseNavigation"), AutomationProperties.GetName(toggle));
            Assert.True(window.FindControl<TextBlock>("NavHealthLabel")!.IsVisible);

            health.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.Equal(AppPage.Health, vm.Page);
            Assert.Equal(vm.Text.Get("NavigationCurrent"), AutomationProperties.GetHelpText(health));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    [Trait("Suite", "ManualVisualArtifacts")]
    public void RenderHealthCheckpointScreens()
    {
        var output = Environment.GetEnvironmentVariable("FAULTWITNESS_FW_4CF_02_OUTPUT");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm); window.Show();
        try
        {
            vm.Navigate(AppPage.Health);
            window.UpdateLayout();
            var noAnalysis = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            Assert.False(noAnalysis.FindControl<Expander>("HealthCoverage")!.IsVisible);
            Capture(window, output, "health-no-analysis-it-Light-1440x900", 1440, 900);

            vm.SetResult(SyntheticResults.Create(0));
            window.UpdateLayout();
            Capture(window, output, "health-zero-incidents-it-Light-1440x900", 1440, 900);

            var importEnd = new DateTimeOffset(2026, 11, 17, 11, 5, 0, TimeSpan.FromHours(1));
            vm.SetResult(new ScanResult([], [new(SourceType.Imported, CoverageState.Partial, null, null, "synthetic-import")],
                importEnd, importEnd), imported: true);
            window.UpdateLayout();
            Capture(window, output, "health-import-unknown-window-it-Light-1440x900", 1440, 900);

            vm.SetResult(Fixture());
            window.UpdateLayout();
            var analyzed = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            Assert.True(analyzed.FindControl<Expander>("HealthCoverage")!.IsVisible);
            foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
            {
                vm.ChangeSettings(vm.Settings with { Language = "it", Theme = theme });
                vm.Navigate(AppPage.Health);
                var health = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
                var presentation = Assert.IsType<HealthPresentation>(health.DataContext);
                Assert.NotNull(presentation.SelectedGroup);
                presentation.SetExpanded(presentation.SelectedGroup!.Key);
                window.UpdateLayout();
                Assert.Contains(health.GetVisualDescendants().OfType<ToggleButton>(), button =>
                    button.Name == "HealthGroupExpandButton" && button.DataContext is HealthGroupPresentation { IsExpanded: true });
                Capture(window, output, $"health-it-{theme}-1440x900", 1440, 900);
            }

            vm.ChangeSettings(vm.Settings with { Language = "it", Theme = AppTheme.Light });
            Capture(window, output, "health-it-Light-900x1000", 900, 1000);
            Capture(window, output, "health-it-Light-1280x800", 1280, 800);
            vm.ChangeSettings(vm.Settings with { Language = "it", Theme = AppTheme.System });
            vm.Navigate(AppPage.Health);
            Capture(window, output, "health-it-System-1440x900", 1440, 900);
            vm.ChangeSettings(vm.Settings with { Language = "de", Theme = AppTheme.Light });
            vm.SetResult(DenseFixture());
            vm.Navigate(AppPage.Health);
            var manyHealth = Assert.IsType<FaultWitness.App.Views.Pages.HealthView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var manyPresentation = Assert.IsType<HealthPresentation>(manyHealth.DataContext);
            var largeGroup = manyPresentation.Groups.OrderByDescending(group => group.Occurrences.Count).First();
            Assert.True(largeGroup.Occurrences.Count > 100);
            manyPresentation.Select(largeGroup);
            window.Width = 560;
            window.Height = 900;
            window.UpdateLayout();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(manyPresentation.IsCompactLayout);
            var count = manyHealth.FindControl<TextBlock>("HealthGroupCountCompact")!;
            Assert.True(count.IsEffectivelyVisible);
            Assert.True(count.Bounds.Width >= 100);
            var timeline = manyHealth.FindControl<ListBox>("HealthTimeline")!;
            Assert.Equal(largeGroup.Occurrences.Count, timeline.Items.Count);
            Assert.True(timeline.GetVisualDescendants().OfType<ListBoxItem>().Count() < timeline.Items.Count);
            Assert.Equal(800, manyPresentation.TrendBuckets.Sum(bucket => bucket.Count));
            Capture(window, output, "health-dense-de-Light-560x900", 560, 900);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void UnifiedBucketsAndGroupsRemainSelectableAndDistinct()
    {
        using var vm = new MainViewModel(new TestServices { Settings = new UserSettings(Language: "it") });
        var window = new MainWindow(vm) { Width = 1440, Height = 900 }; window.Show();
        try
        {
            vm.SetResult(Fixture()); window.UpdateLayout();
            var home = Assert.IsType<FaultWitness.App.Views.Pages.HomeView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var presentation = Assert.IsType<HomePresentation>(home.DataContext);
            Assert.Equal(3, presentation.DashboardIncidentCount);
            Assert.Equal(2, presentation.DashboardGroupCount);
            Assert.Equal(8, presentation.AssociatedRecordCount);
            Assert.Equal(3, presentation.TrendBuckets.Sum(bucket => bucket.Count));
            Assert.Equal(3, presentation.TrendBuckets.Count(bucket => bucket.Count == 1));
            Assert.Equal(2, presentation.DashboardGroups.Count);
            Assert.All(presentation.TrendBuckets.Where(bucket => bucket.AxisLabel.Length > 0).GroupBy(bucket => bucket.AxisLabel),
                group => Assert.Single(group));
            vm.SetDashboardMode(DashboardMode.Advanced);
            window.UpdateLayout();
            var chart = home.FindControl<ItemsControl>("DashboardChart")!;
            var buttons = chart.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("trend-overlay")).ToArray();
            Assert.Equal(8, buttons.Length);
            Assert.All(buttons, button => Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button))));
            Assert.True(buttons[0].Focus());
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(0, vm.SelectedDashboardBucketIndex);
            window.UpdateLayout();
            Assert.Contains(vm.Text.Get("DashboardSelectionCurrent"), presentation.TrendBuckets[0].AccessibleName, StringComparison.Ordinal);
            vm.SetDashboardMode(DashboardMode.Essential);
            window.UpdateLayout();
            Assert.Equal(0, vm.SelectedDashboardBucketIndex);
            var expected = presentation.DashboardGroups[0].Occurrences.Select(row => row.Incident.Id).ToHashSet();
            home.FindControl<ListBox>("RecentSignificantList")!.SelectedIndex = 0;
            Assert.Equal(AppPage.Incidents, vm.Page);
            Assert.NotNull(vm.Filter.Occurrences);
            Assert.True(expected.SetEquals(vm.Filter.Occurrences));
        }
        finally { window.Close(); }
    }

    private static ScanResult Fixture()
    {
        var offset = TimeSpan.FromHours(1);
        var end = new DateTimeOffset(2026, 11, 17, 11, 5, 0, offset);
        var time1 = new DateTimeOffset(2026, 11, 10, 18, 20, 0, offset);
        var time2 = new DateTimeOffset(2026, 11, 17, 10, 42, 0, offset);
        var restart = new DateTimeOffset(2026, 11, 16, 21, 16, 0, offset);
        var application = new[] { MakeIncident(time1, false, 3), MakeIncident(time2, false, 3) };
        var power = MakeIncident(restart, true, 2);
        return new ScanResult([.. application, power],
        [new(SourceType.EventLog, CoverageState.Complete, end.AddDays(-7), end, "synthetic", "System"),
         new(SourceType.Wer, CoverageState.Partial, end.AddDays(-4), end, "synthetic"),
         new(SourceType.Reliability, CoverageState.Unavailable, null, null, "synthetic")], end.AddDays(-7), end)
        { Patterns = [new("synthetic-app", IncidentCategory.ApplicationCrash, application.Select(i => i.Id).ToArray())] };
    }

    private static Incident MakeIncident(DateTimeOffset time, bool power, int records)
    {
        var seed = SyntheticResults.Incident(power ? 0 : 1, time);
        var first = seed.AnchorEvent with { TimestampUtc = time, Process = power ? null : "RenderBench.exe", Module = power ? null : "CanvasRuntime.dll" };
        var events = Enumerable.Range(0, records).Select(_ => first with { Id = Guid.NewGuid() }).ToArray();
        var finding = seed.Findings[0] with
        {
            RuleId = power ? "power.unclean_shutdown" : "application.repeated_signature",
            Severity = power ? IncidentSeverity.High : IncidentSeverity.Medium,
            ObservedKey = power ? "rule.power.unclean_shutdown.observed" : "rule.application.crash.observed",
            InterpretationKey = power ? "rule.power.unclean_shutdown.interpretation" : seed.Findings[0].InterpretationKey,
            NotEstablishedKey = power ? "rule.power.unclean_shutdown.not_established" : seed.Findings[0].NotEstablishedKey,
            RecommendedActionKeys = [power ? "action.Power.investigate" : "action.ApplicationCrash.investigate"]
        };
        return seed with { StartTimeUtc = time, EndTimeUtc = time, Category = power ? IncidentCategory.Power : IncidentCategory.ApplicationCrash,
            Severity = finding.Severity, AnchorEvent = first, SourceEvents = events, Findings = [finding] };
    }

    private static ScanResult DenseFixture()
    {
        var baseline = SyntheticResults.Create(800);
        var from = new DateTimeOffset(2026, 10, 18, 11, 5, 0, TimeSpan.Zero);
        var to = new DateTimeOffset(2026, 11, 17, 11, 5, 0, TimeSpan.Zero);
        var incidents = baseline.Incidents.Select((incident, index) =>
        {
            var stamp = from.AddTicks((long)((to - from).Ticks * (index / 799d)));
            var sources = incident.SourceEvents.Select(source => source with { TimestampUtc = stamp }).ToArray();
            return incident with
            {
                StartTimeUtc = stamp,
                EndTimeUtc = stamp,
                AnchorEvent = incident.AnchorEvent with { TimestampUtc = stamp },
                SourceEvents = sources
            };
        }).ToArray();
        return baseline with
        {
            Incidents = incidents,
            Coverage =
            [
                new(SourceType.EventLog, CoverageState.Complete, from, to, "synthetic", "System"),
                new(SourceType.Wer, CoverageState.Partial, from.AddDays(15), to, "synthetic"),
                new(SourceType.Reliability, CoverageState.Unavailable, null, null, "synthetic")
            ],
            StartedUtc = from,
            FinishedUtc = to
        };
    }

    private static void Capture(MainWindow window, string output, string name, int width, int height)
    {
        window.Width = width; window.Height = height; window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("The synthetic dashboard did not render.");
        frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
