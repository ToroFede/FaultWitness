using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Markup.Xaml;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;
using FaultWitness.App.Views.Components;
using FaultWitness.Core;

namespace FaultWitness.App;

public sealed partial class MainWindow : Window
{
    private readonly Grid shell;
    private readonly ContentControl pageHost;
    private readonly TextBlock statusText;
    private readonly Grid statusArea;
    private readonly ProgressBar progress;
    private readonly Button cancelButton;
    private readonly Expander technicalDetails;
    private readonly DispatcherTimer activityTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private HomeView? homeView;
    private HomePresentation? homePresentation;
    private HealthView? healthView;
    private HealthPresentation? healthPresentation;
    private readonly Dictionary<AnalysisMode, (AnalyzeView View, AnalyzePresentation Presentation)> analyzePages = [];
    private IncidentsView? incidentsView;
    private IncidentListPresentation? incidentsPresentation;
    private HistoryView? historyView;
    private AppPage followUpReturn = AppPage.History;
    private Incident? followUpCandidate;
    private HistoryPresentation? historyPresentation;
    private StorageView? storageView;
    private MaintenanceView? maintenanceView;
    private SystemView? systemView;
    private AnalyzeCaptureView? analyzeCaptureView;
    private SystemPresentation? systemPresentation;
    private DiagnosticReadinessView? readinessView;
    private ReadinessPresentation? readinessPresentation;
    private SettingsView? settingsView;
    private SettingsPresentation? settingsPresentation;
    private string layoutClass = "large";
    private bool rebuildingShell;
    private bool navigationExpanded;
    private IncidentDetailView? detailView;
    private IncidentDetailPresentation? detailPresentation;
    private GuidedIncidentSearch? detailSearch;
    private ScanResult? detailResult;
    private string? detailCulture;
    private double normalWidth;
    private double normalHeight;
    private int normalSizeRevision;
    public MainViewModel ViewModel { get; }
    public long ResponsiveTicks { get; private set; }
    public MainWindow() : this(new MainViewModel(Avalonia.Controls.Design.IsDesignMode ? new IncidentDetailDesignServices() : new DesktopServices())) { }
    public MainWindow(MainViewModel viewModel)
    {
        AvaloniaXamlLoader.Load(this);
        shell = this.FindControl<Grid>("Shell")!;
        pageHost = this.FindControl<ContentControl>("PageHost")!;
        statusText = this.FindControl<TextBlock>("StatusText")!;
        statusArea = this.FindControl<Grid>("StatusArea")!;
        progress = this.FindControl<ProgressBar>("AnalysisProgress")!;
        cancelButton = this.FindControl<Button>("CancelAnalysis")!;
        technicalDetails = this.FindControl<Expander>("TechnicalError")!;
        ViewModel = viewModel;
        DataContext = viewModel;
        Title = "FaultWitness";
        var settings = ViewModel.Settings;
        Width = settings.WindowWidth; Height = settings.WindowHeight; MinWidth = WindowLifecyclePolicy.MinimumWidth; MinHeight = WindowLifecyclePolicy.MinimumHeight;
        ViewModel.ReadMotionPreference();
        Activated += (_, _) =>
        {
            ReadContrastPreference();
            var previous = ViewModel.MotionReduced;
            ViewModel.ReadMotionPreference();
            if (previous != ViewModel.MotionReduced) { ApplyVisualPreferences(); RenderPage(); }
        };
        normalWidth = Width; normalHeight = Height;
        var restoreMaximized = settings.WindowState == AppWindowState.Maximized;
        FontSize = D("primitive.fontSize.body");
        BuildShell();
        ViewModel.Changed += OnChanged;
        ViewModel.FollowUp.Changed += RefreshInvestigationLink;
        activityTimer.Tick += (_, _) => { if (ViewModel.IsBusy) ResponsiveTicks++; };
        Opened += (_, _) =>
        {
            activityTimer.Start(); RecoverWindowGeometry(); ReadContrastPreference(); RefreshBackdrop();
            if (restoreMaximized) Dispatcher.UIThread.Post(() => WindowState = WindowState.Maximized);
        };
        SizeChanged += (_, args) =>
        {
            StopTrace();
            var settledSize = args.NewSize;
            var revision = ++normalSizeRevision;
            // Avalonia can raise the maximized size before WindowState changes. Defer
            // normal-bounds tracking until the native transition has settled.
            DispatcherTimer.RunOnce(() =>
            {
                if (revision == normalSizeRevision && WindowState == WindowState.Normal)
                { normalWidth = settledSize.Width; normalHeight = settledSize.Height; }
            }, TimeSpan.FromMilliseconds(300));
            if (rebuildingShell || args.NewSize.Width < MinWidth) return;
            var next = LayoutFor(args.NewSize.Width); if (next != layoutClass) { layoutClass = next; BuildShell(refreshPageData: false); }
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == ActualThemeVariantProperty) ReadContrastPreference();
            if (args.Property == ActualThemeVariantProperty || args.Property == ActualTransparencyLevelProperty) RefreshBackdrop();
        };
        Closed += (_, _) => { generating?.Cancel(); StopTrace(); StopPageAnimation(); activityTimer.Stop(); ViewModel.Changed -= OnChanged; ViewModel.FollowUp.Changed -= RefreshInvestigationLink; SaveWindowSettings(); ViewModel.Dispose(); };
    }
    private string T(string key) => ViewModel.Text.Get(key);
    private void OnChanged(ViewChange change)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => OnChanged(change)); return; }
        switch (change)
        {
            case ViewChange.Language:
                PreserveActiveAnalyzePeriod();
                BuildShell();
                return;
            case ViewChange.Theme:
                PreserveActiveAnalyzePeriod();
                ApplyTheme();
                RenderPage();
                return;
            case ViewChange.TimelineSelection:
                if (pageHost.Content is HomeView) homePresentation?.UpdateInterval();
                return;
            case ViewChange.Results:
                var stayedOnHome = pageHost.Content is HomeView;
                RenderPage();
                if (stayedOnHome && pageHost.Content is HomeView home) RevealRegion(home.FindControl<StackPanel>("HomeResults"));
                return;
            case ViewChange.Page or ViewChange.Presentation or ViewChange.Dump:
            case ViewChange.State when ViewModel.Page is AppPage.System or AppPage.Readiness:
            case ViewChange.Filter when ViewModel.Page is AppPage.Home or AppPage.Health:
                RenderPage();
                return;
            case ViewChange.HistorySelection when historyPresentation is not null:
                historyView?.RefreshSelection(historyPresentation, ViewModel);
                break;
            case ViewChange.Filter when incidentsPresentation is not null:
                incidentsView?.Refresh(incidentsPresentation);
                break;
        }
        UpdateStatus();
    }
    private void ApplyTheme()
    {
        RequestedThemeVariant = ViewModel.Settings.Theme switch
        { AppTheme.Light => ThemeVariant.Light, AppTheme.Dark => ThemeVariant.Dark, _ => ThemeVariant.Default };
        ApplyVisualPreferences();
    }
    private void BuildShell(bool refreshPageData = true)
    {
        rebuildingShell = true;
        try
        {
        ApplyTheme();
        var compact = layoutClass != "large";
        var expandedNavigation = !compact || navigationExpanded;
        var navigationWidth = D(expandedNavigation ? "component.navigation.width" : "component.navigation.compactMinWidth");
        shell.ColumnDefinitions[0].Width = new GridLength(navigationWidth);
        var side = this.FindControl<Border>("NavigationSurface")!;
        side.MinWidth = navigationWidth;
        side.MaxWidth = navigationWidth;
        var gutter = D(compact ? "component.layout.gutterSmall" : "component.layout.gutterNormal");
        this.FindControl<Grid>("MainRegion")!.Margin = new Thickness(0);
        pageHost.Margin = new Thickness(gutter, D("primitive.space.4"), gutter, D("primitive.space.3"));
        this.FindControl<Border>("PageHeaderSurface")!.Padding = new Thickness(gutter, D("primitive.space.2"), gutter, D("primitive.space.2"));
        statusArea.Margin = new Thickness(gutter, 0, gutter, D("primitive.space.3"));
        pageHost.MaxWidth = layoutClass == "large" ? D("component.layout.readingWidth") : double.PositiveInfinity;
        statusArea.MaxWidth = pageHost.MaxWidth;
        var navigationToggle = this.FindControl<Button>("NavigationToggle")!;
        navigationToggle.IsVisible = compact;
        AutomationProperties.SetName(navigationToggle, T(expandedNavigation ? "CollapseNavigation" : "ExpandNavigation"));
        this.FindControl<StackPanel>("NavigationBrandPanel")!.IsVisible = expandedNavigation;
        this.FindControl<TextBlock>("LocalFirstLabel")!.Text = T("LocalFirst");
        this.FindControl<TextBlock>("ReleaseLabel")!.Text = ReleaseIdentity.Label;
        this.FindControl<TextBlock>("ReleaseLabel")!.IsVisible = expandedNavigation;
        this.FindControl<TextBlock>("QuickSearchLabel")!.Text = T("FindProblem");
        AutomationProperties.SetName(this.FindControl<Button>("QuickSearch")!, T("FindProblem"));
        ToolTip.SetTip(this.FindControl<Button>("QuickSearch")!, OperatingSystem.IsMacOS() ? "⌘ F" : "Ctrl + F");
        foreach (var key in NavigationKeys)
        {
            var label = this.FindControl<TextBlock>("Nav" + key + "Label")!;
            label.Text = T(key);
            label.IsVisible = expandedNavigation;
            var button = this.FindControl<Button>("Nav" + key)!;
            AutomationProperties.SetName(button, T(key));
            ToolTip.SetTip(button, expandedNavigation ? null : T(key));
        }
        if (OperatingSystem.IsMacOS()) NativeMenu.SetMenu(this, DesktopMenu());
        this.FindControl<TextBlock>("CancelLabel")!.Text = T("Cancel");
        AutomationProperties.SetName(cancelButton, T("Cancel"));
        AutomationProperties.SetName(progress, T("AnalysisInProgress"));
        technicalDetails.Header = T("TechnicalDetails");
        RenderPage(refreshPageData);
        }
        finally { rebuildingShell = false; }
    }
    private Control? busyPage;
    private bool busyState;

    private void UpdateStatus()
    {
        var local = ViewModel.HasLocalFeedback;
        var captureAway = ViewModel.Page != AppPage.Capture && ViewModel.Capture?.IsBusy == true &&
            (local || !ViewModel.HasVisibleStatus);
        // One visible live owner; the shell resumes ownership away from the origin.
        AutomationProperties.SetLiveSetting(statusText, local && !captureAway ? AutomationLiveSetting.Off : AutomationLiveSetting.Polite);
        statusText.Text = captureAway ? T("CaptureOperationRunning") : ViewModel.StatusText;
        statusText.IsVisible = captureAway || ViewModel.HasVisibleStatus && !local;
        statusArea.IsVisible = captureAway || (ViewModel.IsBusy || ViewModel.HasVisibleStatus) && !local;
        this.FindControl<Border>("StatusSurface")!.IsVisible = statusArea.IsVisible;
        progress.IsVisible = !ViewModel.MotionReduced && (captureAway || ViewModel.IsBusy && !local);
        AutomationProperties.SetName(progress, T(captureAway ? "CaptureOperationRunning" : "AnalysisInProgress"));
        cancelButton.IsVisible = ViewModel.IsBusy && !local;
        ToolTip.SetTip(statusText, string.IsNullOrEmpty(ViewModel.TechnicalError) ? null : ViewModel.TechnicalError);
        technicalDetails.IsVisible = ViewModel.HasVisibleStatus && !local && !string.IsNullOrEmpty(ViewModel.TechnicalError);
        if (technicalDetails.Content is TextBlock detail) detail.Text = ViewModel.TechnicalError;
        if (pageHost.Content is AnalyzeView analyze) CommandFeedback.Refresh(analyze, "Analyze", ViewModel);
        if (pageHost.Content is ExportSupportView export) CommandFeedback.Refresh(export, "Export", ViewModel);
        if (pageHost.Content is HistoryView history)
        {
            historyPresentation?.RefreshFeedback();
            CommandFeedback.Refresh(history, "History", ViewModel);
            history.FindControl<Button>("RetryHistory")!.IsVisible = local && ViewModel.StatusKey == "HistoryError";
        }
        // Only a busy-state change or a page switch can change which operation buttons need disabling.
        if (pageHost.Content is Control current && (busyPage != current || busyState || ViewModel.IsBusy))
        {
            busyPage = current;
            var wasBusy = busyState;
            busyState = ViewModel.IsBusy;
            if (wasBusy != busyState && (busyState || ViewModel.StatusKey == "AnalysisCancelled"))
            {
                var feedback = local && current is AnalyzeView owner
                    ? owner.FindControl<StackPanel>("AnalyzeFeedbackRegion") : (Control?)statusArea;
                if (feedback is { IsEffectivelyVisible: true }) RevealRegion(feedback);
            }
            if (current is StorageView or MaintenanceView) current.IsEnabled = !busyState;
            var buttons = current.GetLogicalDescendants().OfType<Button>();
            if (wasBusy || busyState)
                buttons = buttons.Concat(current.GetVisualDescendants().OfType<Button>()).Distinct();
            foreach (var button in buttons)
                if (button.Classes.Contains("operation")) button.IsEnabled = !busyState;
        }
        RefreshCapture();
    }
    private static readonly string[] NavigationKeys = ["Home", "Health", "Analyze", "Incidents", "History", "System", "Storage", "Maintenance", "Settings"];

    private void RenderPage(bool refreshPageData = true)
    {
        var previousPage = pageHost.Content;
        if (ViewModel.Page != AppPage.Export) generating?.Cancel();
        var reverse = previousPage is IncidentDetailView detail && ViewModel.Page != AppPage.Detail ? DetailMark(detail) : null;
        if (previousPage is IncidentDetailView && ViewModel.Page == AppPage.Home &&
            returnPoint is { Page: HomeView } saved && ReferenceEquals(saved.Filtered, ViewModel.FilteredRows) &&
            saved.Mode == ViewModel.DashboardMode && saved.Range == ViewModel.DashboardRangeDays &&
            saved.Interval == ViewModel.SelectedDashboardBucketIndex)
            refreshPageData = false;
        var quick = this.FindControl<Button>("QuickSearch")!;
        var searchTitle = T(ViewModel.IsImported ? "SearchReport" : "FindProblem");
        this.FindControl<TextBlock>("QuickSearchLabel")!.Text = searchTitle;
        AutomationProperties.SetName(quick, searchTitle);
        quick.IsVisible = ViewModel.Page != AppPage.Analyze && (ViewModel.HasAnalysis || ViewModel.Page != AppPage.Home);
        var context = ViewModel.Page is AppPage.FollowUp or AppPage.Storage or AppPage.Maintenance or AppPage.System or AppPage.Readiness or AppPage.Settings or AppPage.Capture;
        this.FindControl<TextBlock>("PageHeaderTitle")!.Text = layoutClass == "small" ? T(PageHeaderKey(ViewModel.Page)) :
            context || !ViewModel.HasAnalysis ? T("LocalFirst") + "   /   " + T("LocalSystem") :
            ViewModel.Origin + (ViewModel.LastRun is { } time ? "   /   " + T("LastRun") + "  " + time.ToLocalTime().ToString("g", ViewModel.Text.Culture) : "");
        var toolLabel = this.FindControl<TextBlock>("FindToolLabel")!;
        toolLabel.Text = T("GuideOpenTools");
        toolLabel.IsVisible = layoutClass != "small" || !quick.IsVisible;
        var tools = this.FindControl<Button>("FindTool")!;
        AutomationProperties.SetName(tools, toolLabel.Text);
        ToolTip.SetTip(tools, toolLabel.Text + (OperatingSystem.IsMacOS() ? "   ⌘ K" : "   Ctrl + K"));
        if (ToolsVisible && (toolsOrigin != ViewModel.Page || ViewModel.IsBusy)) CloseTools(false);
        this.FindControl<Grid>("ToolPanel")!.Margin = pageHost.Margin;

        pageHost.Content = ViewModel.Page switch
        {
            AppPage.Storage => DiskPage(false),
            AppPage.Maintenance => DiskPage(true),
            AppPage.Health => HealthPage(refreshPageData),
            AppPage.Analyze => AnalyzePage(ViewModel.AnalysisMode, refreshPageData),
            AppPage.Capture => AnalyzeCapturePage(),
            AppPage.Incidents => IncidentsPage(refreshPageData),
            AppPage.History => HistoryPage(refreshPageData),
            AppPage.FollowUp => previousPage as FollowUpView ?? CreateFollowUpView(),
            AppPage.Detail => DetailPage(), AppPage.Readiness => ReadinessPage(), AppPage.System => SystemPage(),
            AppPage.Settings => SettingsPage(), AppPage.Export => ExportSupportPage(), _ => HomePage(refreshPageData)
        };
        if (!ReferenceEquals(previousPage, pageHost.Content))
        {
            StopTrace();
            AnimateCurrentPage();
            RestorePageContext(previousPage, reverse);
        }
        var destination = ViewModel.Page switch { AppPage.FollowUp => AppPage.History, AppPage.Detail => ViewModel.DetailReturnPage, AppPage.Readiness => AppPage.System, AppPage.Capture => AppPage.Analyze, _ => ViewModel.Page };
        foreach (var key in NavigationKeys)
            SetNavigationSelected(this.FindControl<Button>("Nav" + key)!, key == destination.ToString());
        UpdateStatus();
    }

    private Control DiskPage(bool maintenance)
    {
        if (maintenance)
        {
            maintenanceView ??= new MaintenanceView();
            maintenanceView.Refresh(ViewModel);
            return maintenanceView;
        }
        storageView ??= new StorageView();
        storageView.Refresh(ViewModel);
        return storageView;
    }

    private void QuickSearchClick(object? sender, RoutedEventArgs args)
    {
        if (ToolsVisible) CloseTools(false);
        OpenSearch();
    }

    private void OpenSearch()
    {
        ViewModel.OpenAnalyze(AnalysisMode.Around);
        if (pageHost.Content is AnalyzeView view) view.FindControl<ComboBox>("GuidedSymptom")?.Focus();
    }

    private void ImportShortcut()
    {
        if (ViewModel.IsBusy) return;
        ViewModel.OpenAnalyze(AnalysisMode.Files);
        _ = RunGuardedAsync(BrowseImportsAsync);
    }

    internal NativeMenu DesktopMenu()
    {
        var menu = new NativeMenu();
        var actions = new NativeMenu();
        var pages = new NativeMenu();
        NativeMenuItem Item(string key, Action action, Avalonia.Input.Key? gesture = null)
        {
            var item = new NativeMenuItem { Header = T(key) };
            if (gesture.HasValue) item.Gesture = new Avalonia.Input.KeyGesture(gesture.Value, Avalonia.Input.KeyModifiers.Meta);
            item.Click += (_, _) => action();
            return item;
        }
        actions.Items.Add(Item("Import", ImportShortcut, Avalonia.Input.Key.O));
        actions.Items.Add(Item("FindProblem", OpenSearch, Avalonia.Input.Key.F));
        actions.Items.Add(Item("Export", () => ViewModel.Navigate(AppPage.Export)));
        foreach (var destination in new[] { AppPage.Home, AppPage.Health, AppPage.Incidents })
            pages.Items.Add(Item(destination.ToString(), () => ViewModel.Navigate(destination)));
        pages.Items.Add(Item("Settings", () => ViewModel.Navigate(AppPage.Settings), Avalonia.Input.Key.OemComma));
        menu.Items.Add(new NativeMenuItem { Header = T("Analyze"), Menu = actions });
        menu.Items.Add(new NativeMenuItem { Header = T("Overview"), Menu = pages });
        return menu;
    }

    protected override void OnKeyDown(Avalonia.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var command = OperatingSystem.IsMacOS() ? Avalonia.Input.KeyModifiers.Meta : Avalonia.Input.KeyModifiers.Control;
        if (e.KeyModifiers == command && e.Key == Avalonia.Input.Key.K)
        {
            ToggleTools(this, e);
            e.Handled = true;
            return;
        }
        if (ToolsVisible)
        {
            if (e.Key == Avalonia.Input.Key.Escape) { CloseTools(true); e.Handled = true; return; }
            if (e.KeyModifiers != command) return;
            if (e.Key is Avalonia.Input.Key.F or Avalonia.Input.Key.O or Avalonia.Input.Key.OemComma) CloseTools(false);
        }
        if (e.KeyModifiers == command && e.Key == Avalonia.Input.Key.F) { OpenSearch(); e.Handled = true; }
        else if (e.KeyModifiers == command && e.Key == Avalonia.Input.Key.O) { ImportShortcut(); e.Handled = true; }
        else if (e.KeyModifiers == command && e.Key == Avalonia.Input.Key.OemComma) { ViewModel.Navigate(AppPage.Settings); e.Handled = true; }
        else if (ViewModel.Page is AppPage.Detail or AppPage.FollowUp && (e.Key == Avalonia.Input.Key.Escape ||
            e.Key == Avalonia.Input.Key.Left && e.KeyModifiers == (OperatingSystem.IsMacOS() ? command : Avalonia.Input.KeyModifiers.Alt)))
        {
            if (ViewModel.Page == AppPage.FollowUp) ReturnFromFollowUp();
            else ViewModel.BackFromDetail();
            e.Handled = true;
        }
    }

    private SystemView SystemPage()
    {
        if (systemView is null)
        {
            systemPresentation = new SystemPresentation();
            systemView = new SystemView();
            systemView.RefreshRequested += async () => await RunGuardedAsync(ViewModel.RefreshInventoryAsync).ConfigureAwait(true);
            systemView.InformationRequested += () => ViewModel.Navigate(AppPage.System);
            systemView.ReadinessRequested += () => ViewModel.Navigate(AppPage.Readiness);
        }
        systemView.Refresh(systemPresentation!, ViewModel, layoutClass);
        return systemView;
    }

    private AnalyzeCaptureView AnalyzeCapturePage()
    {
        if (analyzeCaptureView is null)
        {
            analyzeCaptureView = new AnalyzeCaptureView();
            analyzeCaptureView.AnalyzeRequested += () => SwitchAnalyzeDestination(AppPage.Analyze);
        }
        analyzeCaptureView.Refresh(new(ViewModel.Text), CapturePage());
        return analyzeCaptureView;
    }

    private void SwitchAnalyzeDestination(AppPage destination)
    {
        var tabName = destination == AppPage.Capture ? "AnalyzeCaptureTab" : "AnalyzeWorkflowTab";
        var keepTabFocus = (pageHost.Content as Control)?.GetVisualDescendants().OfType<Button>()
            .Any(button => button.Name == tabName && button.IsFocused) == true;
        ViewModel.Navigate(destination);
        if (keepTabFocus)
        {
            UpdateLayout();
            (pageHost.Content as Control)?.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == tabName).Focus();
        }
    }

    private DiagnosticReadinessView ReadinessPage()
    {
        if (readinessView is null)
        {
            readinessPresentation = new ReadinessPresentation();
            readinessView = new DiagnosticReadinessView();
            readinessView.RefreshRequested += async () => await RunGuardedAsync(ViewModel.RefreshReadinessAsync).ConfigureAwait(true);
            readinessView.InformationRequested += () => { ViewModel.Navigate(AppPage.System); systemView?.OpenInformation(); };
            readinessView.ProgramsRequested += () => { ViewModel.Navigate(AppPage.System); systemView?.OpenPrograms(); };
            readinessView.ReadinessRequested += () => ViewModel.Navigate(AppPage.Readiness);
        }
        readinessView.Refresh(readinessPresentation!, ViewModel);
        return readinessView;
    }

    private SettingsView SettingsPage()
    {
        if (settingsView is null)
        {
            settingsPresentation = new SettingsPresentation();
            settingsView = new SettingsView();
            settingsView.SettingChanged += ApplySetting;
            settingsView.ClearDataRequested += async () => await RunGuardedAsync(ConfirmClearAsync).ConfigureAwait(true);
        }
        settingsPresentation!.Refresh(ViewModel);
        settingsView.Refresh(settingsPresentation);
        return settingsView;
    }

    private void ApplySetting(string setting, int index)
    {
        var presentation = settingsPresentation;
        if (presentation is null) return;
        var current = ViewModel.Settings;
        var updated = setting switch
        {
            "Language" when index >= 0 && index < presentation.Languages.Count => current with { Language = SettingsPresentation.LanguageCodeAt(index) },
            "ReduceMotion" => current with { ReduceMotion = index == 1 },
            "UseSystemBackdrop" => current with { UseSystemBackdrop = index == 1 },
            "Theme" when index >= 0 && index < presentation.Themes.Count => current with { Theme = SettingsPresentation.ThemeAt(index) },
            "Period" when index >= 0 && index < presentation.Periods.Count => current with { Period = SettingsPresentation.PeriodAt(index) },
            "Retention" when index >= 0 && index < presentation.RetentionOptions.Count => current with { RetentionDays = SettingsPresentation.RetentionDaysAt(index) },
            _ => current
        };
        if (updated != current) ViewModel.ChangeSettings(updated);
    }

    private HomeView HomePage(bool refresh)
    {
        if (homeView is null)
        {
            homePresentation = new HomePresentation(ViewModel);
            homeView = new HomeView();
            homeView.RecentAnalysisRequested += () => ViewModel.OpenAnalyze(AnalysisMode.Recent);
            homeView.DashboardAnalysisRequested += () => _ = RunGuardedAsync(ViewModel.AnalyzeDashboardAsync);
            homeView.AnalysisModeRequested += ViewModel.OpenAnalyze;
            homeView.DashboardModeRequested += mode =>
            {
                if (mode == ViewModel.DashboardMode) return;
                StopTrace();
                ViewModel.SetDashboardMode(mode);
                RevealRegion(homeView.FindControl<StackPanel>("HomeResults"));
            };
            homeView.DashboardRangeRequested += ViewModel.SetDashboardRange;
            homeView.CategoryFilterRequested += category => ViewModel.SetFilter(ViewModel.Filter with { Category = category });
            homeView.PriorityFilterRequested += priority => ViewModel.SetFilter(ViewModel.Filter with { Priority = priority });
            homeView.TrendBucketSelectionRequested += index =>
            {
                var previous = ViewModel.SelectedDashboardBucketIndex;
                if (previous == index) return;
                ViewModel.SelectDashboardBucket(index);
                HighlightInterval(homeView.FindControl<TrendPlot>("DashboardPlot"), previous, index);
                RevealRegion(homeView.FindControl<Border>("DashboardTrendInspector"));
            };
            homeView.DashboardBucketIncidentsRequested += ids =>
            {
                ViewModel.SetFilter(ViewModel.Filter with { Occurrences = ids.ToHashSet() });
                ViewModel.Navigate(AppPage.Incidents);
            };
            homeView.HealthRequested += () => ViewModel.Navigate(AppPage.Health);
            homeView.PriorityRequested += priority => ViewModel.ShowDashboardIncidents(priority);
            homeView.ClearFiltersRequested += () => ViewModel.SetFilter(new());
            homeView.ViewAllRequested += () => ViewModel.ShowPriority(null);
            homeView.HistoryRequested += async () =>
            {
                ViewModel.Navigate(AppPage.History);
                await ViewModel.RefreshHistoryAsync().ConfigureAwait(true);
            };
            homeView.ExportRequested += () => ViewModel.Navigate(AppPage.Export);
            homeView.IncidentRequested += OpenRow;
            homeView.FindControl<Button>("ResumeTrial")!.Click += (_, _) => OpenFollowUp(null);
            homeView.FindControl<Button>("CheckChange")!.Click += (_, _) =>
            {
                if (homePresentation is { CanBeginTrial: true, TrialCandidate: { } candidate })
                    OpenFollowUp(candidate.Incident);
            };
        }
        if (refresh) homeView.Refresh(homePresentation!, layoutClass);
        else homeView.SetLayout(layoutClass);
        RefreshTrialLink();
        return homeView;
    }

    private HealthView HealthPage(bool refresh)
    {
        if (healthView is null)
        {
            healthPresentation = new HealthPresentation(ViewModel);
            healthView = new HealthView();
            healthView.GroupRequested += group => healthPresentation!.Select(group);
            healthView.RegionChanged += RevealRegion;
            healthView.IntervalChanged += (previous, current) =>
                HighlightInterval(healthView.FindControl<TrendPlot>("HealthTrendPlot"), previous, current);
            healthView.IncidentRequested += OpenRow;
            healthView.ViewIncidentsRequested += ids =>
            {
                ViewModel.SetFilter(ViewModel.Filter with { Occurrences = ids.ToHashSet() });
                ViewModel.Navigate(AppPage.Incidents);
            };
        }
        if (refresh) healthView.Refresh(healthPresentation!, layoutClass);
        else healthView.SetLayout(layoutClass);
        return healthView;
    }

    private AnalyzeView AnalyzePage(AnalysisMode mode, bool refresh)
    {
        if (!analyzePages.TryGetValue(mode, out var pair))
        {
            var presentation = new AnalyzePresentation(ViewModel);
            var view = new AnalyzeView();
            view.BrowseRequested += async () => await RunGuardedAsync(BrowseImportsAsync).ConfigureAwait(true);
            view.ImportAnalysisRequested += async () => await RunGuardedAsync(ViewModel.AnalyzeImportsAsync).ConfigureAwait(true);
            view.ImportsDropped += ViewModel.AddImports;
            view.RemoveRequested += ViewModel.RemoveImport;
            view.GuidedIncidentRequested += row =>
            {
                departure = SearchMark(view, row.Incident.Id);
                searchReturnId = row.Incident.Id;
                searchScroll = view.GetVisualDescendants().OfType<ScrollViewer>().First().Offset;
                ViewModel.Select(row);
            };
            view.RunRequested += request => _ = RunAnalysisAsync(request);
            view.CancelRequested += ViewModel.Cancel;
            view.CaptureRequested += () => SwitchAnalyzeDestination(AppPage.Capture);
            pair = (view, presentation);
            analyzePages.Add(mode, pair);
        }
        if (refresh)
        {
            pair.Presentation.SyncPeriodFromViewModel();
            pair.View.Refresh(pair.Presentation);
        }
        return pair.View;
    }

    private IncidentsView IncidentsPage(bool refresh)
    {
        if (incidentsView is null)
        {
            incidentsPresentation = new IncidentListPresentation(ViewModel);
            incidentsView = new IncidentsView();
            incidentsView.FilterRequested += ViewModel.SetFilter;
            incidentsView.ResetRequested += () => ViewModel.SetFilter(new());
            incidentsView.IncidentRequested += OpenRow;
        }
        if (refresh) incidentsView.Refresh(incidentsPresentation!);
        // Wait until the user actually opens the populated list. No work on app startup.
        if (detailView is null && ViewModel.FilteredRows.Count > 0)
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsVisible || ViewModel.Page != AppPage.Incidents || detailView != null) return;
                detailView = CreateDetailShell();
                if (ViewModel.FilteredRows is [var first, ..])
                    _ = PrepareFirstRowAsync(first);
            }, DispatcherPriority.ApplicationIdle);
        return incidentsView;
    }

    // Bound speculation to one already displayed row. A click never waits for this
    // work. The projection uses an immutable snapshot and cannot open files or sources.
    private async Task PrepareFirstRowAsync(IncidentRow first)
    {
        var result = ViewModel.Result;
        var culture = ViewModel.Text.Culture.Name;
        var origin = ViewModel.Origin;
        var canInspect = ViewModel.CanInspectDumps;
        var motion = !ViewModel.MotionReduced;
        var imported = ViewModel.IsImported;
        if (first.Incident.SourceEvents.Count > 64 || result.Incidents.Count > 2000) return;
        try
        {
            var prepared = await Task.Run(() =>
            {
                var text = new FaultWitness.Localization.LocalizationService();
                text.SetCulture(culture);
                var model = new IncidentDetailPresentation();
                model.Refresh(first, result, text, origin, canInspect, motion, imported: imported);
                return model;
            }).ConfigureAwait(true);
            if (!IsVisible || ViewModel.Page != AppPage.Incidents || detailPresentation != null ||
                !ReferenceEquals(result, ViewModel.Result) || ViewModel.FilteredRows.Count == 0 || !ReferenceEquals(first, ViewModel.FilteredRows[0]) ||
                culture != ViewModel.Text.Culture.Name || imported != ViewModel.IsImported || canInspect != ViewModel.CanInspectDumps ||
                origin != ViewModel.Origin || motion == ViewModel.MotionReduced) return;
            detailPresentation = prepared;
            detailResult = result;
            detailCulture = culture;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException or IOException)
        {
            // Fall back to the normal guarded path for a record that cannot be prepared.
        }
    }

    private HistoryView HistoryPage(bool refresh)
    {
        if (historyView is null)
        {
            historyPresentation = new HistoryPresentation(ViewModel);
            historyView = new HistoryView();
            historyView.RefreshRequested += async () => await RunGuardedAsync(ViewModel.RefreshHistoryAsync).ConfigureAwait(true);
            historyView.CopyRequested += async () => await RunGuardedAsync(CopyHistoryAsync).ConfigureAwait(true);
            historyView.SaveRequested += async () => await RunGuardedAsync(SaveHistoryAsync).ConfigureAwait(true);
            historyView.SelectionRequested += ViewModel.SelectHistory;
            historyView.FindControl<Button>("ResumeFollowUp")!.Click += (_, _) => OpenFollowUp(null);
        }
        historyView.Refresh(historyPresentation!, ViewModel, refreshItems: refresh, layoutClass: layoutClass);
        RefreshInvestigationLink();
        return historyView;
    }

    private async Task RunAnalysisAsync(AnalyzeRunRequest request)
    {
        await RunGuardedAsync(async () =>
        {
            ViewModel.CustomFrom = DateTimeInput.Combine(request.From, TimeSpan.Zero);
            ViewModel.CustomTo = DateTimeInput.Combine(request.To, new TimeSpan(23, 59, 59));
            if (request.Around)
            {
                if (request.AroundDate is null || request.AroundTime is null) { ViewModel.Notify("InvalidTimeRange"); return; }
                try { ViewModel.AroundTime = DateTimeInput.Combine(request.AroundDate, request.AroundTime, request.SecondOccurrence); }
                catch (ArgumentException) { ViewModel.Notify("InvalidTimeRange"); return; }
                ViewModel.WindowMinutes = request.WindowMinutes;
            }
            var guided = request.Around ? new GuidedIncidentSearch(request.Symptom, request.Application,
                ViewModel.AroundTime, request.WindowMinutes) : null;
            if (ViewModel.IsImported && guided is not null) ViewModel.SearchCurrentReport(guided);
            else await ViewModel.AnalyzeAsync(request.Around, guided).ConfigureAwait(true);
            if (guided is not null && ViewModel.GuidedSearch == guided && pageHost.Content is AnalyzeView view)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!ReferenceEquals(pageHost.Content, view) || !ReferenceEquals(ViewModel.GuidedSearch, guided) || ViewModel.IsBusy) return;
                    view.UpdateLayout();
                    // A visible heading may still leave the first action below the viewport.
                    var first = view.GetVisualDescendants().OfType<Button>()
                        .FirstOrDefault(button => button.DataContext is GuidedResultPresentation && button.IsEffectivelyVisible);
                    RevealRegion(view.FindControl<Border>("GuidedResultsPanel"));
                    var action = first ?? view.FindControl<Button>("WidenSearch");
                    if (action is { IsEffectivelyVisible: true })
                    {
                        action.Focus(Avalonia.Input.NavigationMethod.Tab);
                        // Allow the focus outline and the card padding to clear the viewport edge.
                        action.BringIntoView(new Rect(0, -8, action.Bounds.Width, action.Bounds.Height + 24));
                    }
                    else view.FindControl<Border>("GuidedResultsPanel")?.BringIntoView();
                }, DispatcherPriority.Loaded);
            }
        }).ConfigureAwait(true);
    }

    private async Task RunGuardedAsync(Func<Task> action)
    {
        var origin = ViewModel.Page;
        var revision = ViewModel.FeedbackRevision;
        try
        {
            var pending = action();
            revision = ViewModel.FeedbackRevision;
            await pending.ConfigureAwait(true);
        }
        catch (Exception exception) { ViewModel.Fail("OperationError", exception, origin, revision); }
    }
    private IncidentDetailView CreateDetailShell()
    {
        var view = new IncidentDetailView();
        view.BackRequested += (_, _) => ViewModel.BackFromDetail();
        view.GuidedFollowRequested += () => OpenFollowUp(ViewModel.Selected?.Incident);
        view.SupportRequested += (_, _) => { exportSelectedOnly = true; ViewModel.Navigate(AppPage.Export); };
        view.OccurrencesRequested += (_, _) => ViewModel.ViewOccurrences();
        view.DumpRequested += artifact => _ = RunGuardedAsync(() => ViewModel.InspectDumpAsync(artifact));
        view.DumpCancelRequested += ViewModel.CancelDumpRead;
        view.FindControl<RecommendedActionCard>("NextStepRegion")!.FollowRequested += () =>
            OpenFollowUp(ViewModel.Selected?.Incident);
        return view;
    }

    private Control DetailPage()
    {
        if (ViewModel.Selected is not { } row) return new IncidentUnavailableView { DataContext = new IncidentUnavailablePresentation(new(ViewModel.Text), T(ViewModel.HasAnalysis ? "CheckCoverage" : "NoHistory")) };
        if (detailPresentation?.Incident.Id != row.Incident.Id)
        {
            // A different incident must never inherit an open disclosure or a scroll position.
            if (detailView is not null && detailPresentation is not null &&
                (detailView.FindControl<ScrollViewer>("DetailScroll")!.Offset != default ||
                 detailView.GetLogicalDescendants().OfType<Expander>().Any(e => e.IsExpanded || e.Tag != null && e.Content != null)))
                detailView = null;
            detailView ??= CreateDetailShell();
            detailResult = null;
            detailPresentation = new IncidentDetailPresentation();
        }
        var search = ViewModel.DetailReturnPage == AppPage.Analyze ? ViewModel.GuidedSearch : null;
        if (!ReferenceEquals(search, detailSearch) || !ReferenceEquals(detailResult, ViewModel.Result) || detailCulture != ViewModel.Text.Culture.Name ||
            !ReferenceEquals(detailPresentation.Incident, row.Incident) ||
            detailPresentation.AnimateDumpProgress == ViewModel.MotionReduced)
        {
            detailPresentation.Refresh(row, ViewModel.Result, ViewModel.Text, ViewModel.Origin, ViewModel.CanInspectDumps,
                !ViewModel.MotionReduced, search?.Find(ViewModel.AllRows).Select(m => m.Row.Incident.Id).ToHashSet(), ViewModel.IsImported);
            detailSearch = search;
            detailResult = ViewModel.Result;
            detailCulture = ViewModel.Text.Culture.Name;
        }
        detailPresentation.SetDumpReading(ViewModel.DumpReading);
        if (!ReferenceEquals(detailView!.DataContext, detailPresentation)) detailView.DataContext = detailPresentation;
        detailView.SetGuided(ViewModel.DashboardMode == DashboardMode.Essential &&
            ViewModel.DetailReturnPage is AppPage.Home or AppPage.Analyze);
        return detailView;
    }

    private void PreserveActiveAnalyzePeriod()
    {
        if (ViewModel.Page == AppPage.Analyze && analyzePages.TryGetValue(ViewModel.AnalysisMode, out var pair))
            ViewModel.Period = pair.Presentation.SelectedPeriod;
    }
    private async void NavigateFromShell(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { Name: { } name } || !Enum.TryParse<AppPage>(name[3..], out var page)) return;
        if (ToolsVisible) CloseTools(false);
        if (page == AppPage.Analyze) page = ViewModel.AnalyzeDestination;
        ViewModel.Navigate(page);
        if (page == AppPage.History) await ViewModel.RefreshHistoryAsync();
    }
    private void CancelFromShell(object? sender, RoutedEventArgs args) => ViewModel.Cancel();
    private void ToggleNavigation(object? sender, RoutedEventArgs args)
    {
        if (layoutClass == "large") return;
        navigationExpanded = !navigationExpanded;
        BuildShell(refreshPageData: false);
    }
    private static string PageHeaderKey(AppPage page) => page switch
    {
        AppPage.Home => "Home", AppPage.Health => "Health", AppPage.Analyze or AppPage.Capture => "Analyze", AppPage.Incidents or AppPage.Detail => "Incidents",
        AppPage.Storage => "Storage", AppPage.Maintenance => "Maintenance", AppPage.History => "History", AppPage.FollowUp => "TrackTitle", AppPage.System or AppPage.Readiness => "System", AppPage.Settings => "Settings", _ => "Export"
    };
    private static string LayoutFor(double width) => width <= 640 ? "small" : width <= 1007 ? "medium" : "large";
    private void RecoverWindowGeometry()
    {
        var area = Screens.Primary?.WorkingArea;
        if (area is null) return;
        var (width, height) = WindowLifecyclePolicy.ClampSize(normalWidth, normalHeight, area.Value.Width, area.Value.Height);
        normalWidth = width; normalHeight = height;
        Width = width; Height = height;
        var placement = WindowLifecyclePolicy.SafePlacement(Position.X, Position.Y, width, height, area.Value.X, area.Value.Y, area.Value.Width, area.Value.Height);
        Position = new PixelPoint((int)Math.Round(placement.X), (int)Math.Round(placement.Y));
    }
    private void SaveWindowSettings()
    {
        var state = WindowState == WindowState.Maximized ? AppWindowState.Maximized : AppWindowState.Normal;
        var size = WindowLifecyclePolicy.ClampSize(normalWidth, normalHeight, double.MaxValue, double.MaxValue);
        try { ViewModel.ChangeSettings(ViewModel.Settings with { WindowWidth = size.Width, WindowHeight = size.Height, WindowState = state }); } catch { /* shutdown persistence must not prevent closing */ }
    }
    private static double D(string key) => Convert.ToDouble(Avalonia.Application.Current?.Resources[key] ?? 0, System.Globalization.CultureInfo.InvariantCulture);
    private void SetNavigationSelected(Button button, bool selected)
    {
        button.Classes.Set("selected", selected);
        AutomationProperties.SetHelpText(button, selected ? T("NavigationCurrent") : string.Empty);
        if (button.Content is Grid content)
        {
            content.Children[0].Opacity = selected ? 1 : 0;
            ((TextBlock)content.Children[2]).FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }
}
