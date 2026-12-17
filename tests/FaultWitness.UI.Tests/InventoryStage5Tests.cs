using Avalonia;
using Avalonia.Automation;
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

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Headless")]
public sealed class InventoryStage5Tests
{
    [AvaloniaTheory]
    [InlineData("en")][InlineData("it")][InlineData("es")][InlineData("fr")]
    [InlineData("de")][InlineData("pt")][InlineData("ru")][InlineData("pl")]
    public async Task SystemAndProgramsFiltersAreLocalizedAndPreserveContext(string locale)
    {
        using var vm = new MainViewModel(new TestServices
        {
            StructuredInventory = Fixture(),
            Settings = new UserSettings(Language: locale, ReduceMotion: true)
        });
        var window = new MainWindow(vm);
        VisualRenderGeometry.ShowAtRequestedGeometry(window, 1440, 900);
        try
        {
            vm.Navigate(AppPage.System);
            await vm.RefreshInventoryAsync();
            var view = Assert.IsType<SystemView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var presentation = Assert.IsType<SystemPresentation>(view.DataContext);
            Settle(window);

            var systemSearch = view.FindControl<TextBox>("InventorySearch")!;
            systemSearch.Text = "sample display";
            Settle(window);
            var group = Assert.Single(presentation.Inventory.Groups);
            Assert.Equal("InventoryGroupDisplays", group.Key);
            Assert.Contains("120 Hz", Assert.Single(group.Devices).ModeList, StringComparison.Ordinal);

            Click(view, "SystemProgramsTab");
            Settle(window);
            Assert.True(presentation.ShowPrograms);
            Assert.Equal(24, presentation.ProgramRows.Count);
            Assert.Equal(presentation.Labels["InventoryPrograms"], AutomationProperties.GetName(Find<Button>(view, "SystemProgramsTab")));
            Assert.NotEqual("InventoryPrograms", presentation.Labels["InventoryPrograms"]);
            var next = view.FindControl<Button>("NextProgramPage")!;
            Assert.True(next.IsEnabled);
            next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Settle(window);
            Assert.Equal(6, presentation.ProgramRows.Count);
            Assert.False(next.IsEnabled);

            view.FindControl<TextBox>("ProgramSearch")!.Text = "cafe sample 12";
            Settle(window);
            Assert.Equal("Café sample 12", Assert.Single(presentation.ProgramRows).Title);

            Click(view, "SystemInformationTab");
            Settle(window);
            Assert.False(presentation.ShowPrograms);
            Assert.Equal("sample display", systemSearch.Text);
            Click(view, "SystemProgramsTab");
            Settle(window);
            Assert.Equal("cafe sample 12", view.FindControl<TextBox>("ProgramSearch")!.Text);

            view.FindControl<TextBox>("ProgramSearch")!.Text = "";
            view.FindControl<ComboBox>("ProgramCategory")!.SelectedIndex = 1;
            Settle(window);
            Assert.Equal("Sample Backup", Assert.Single(presentation.ProgramRows).Title);
            Assert.Contains("Win32_Service", presentation.ProgramSource, StringComparison.Ordinal);
            Assert.Equal(presentation.Labels["InventoryPartial"], presentation.ProgramStatus);
            CaptureIfRequested(window, locale, "programs-1440", 1440);
            window.Width = 560;
            vm.ChangeSettings(vm.Settings with { Theme = AppTheme.Dark });
            Settle(window);
            Assert.True(presentation.ShowPrograms);
            Assert.Equal(1, view.FindControl<ComboBox>("ProgramCategory")!.SelectedIndex);
            Assert.Equal(1, presentation.Inventory.Columns);
            var scroll = view.FindControl<ScrollViewer>("SystemScroll")!;
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 2);
            CaptureIfRequested(window, locale, "programs-560-dark", 560);

            view.FindControl<ComboBox>("ProgramCategory")!.SelectedIndex = 2;
            Settle(window);
            Assert.Empty(presentation.ProgramRows);
            Assert.Equal(vm.Text.Get("InventoryAvailabilityAccessDenied"), presentation.ProgramStatus);
        }
        finally { window.Close(); }
    }

    private static SystemInventorySnapshot Fixture() => new([
        new("InventoryGroupOperatingSystem", [new("os", [new("InventoryOperatingSystem", "Synthetic Windows")])])
            { Source = "Win32_OperatingSystem" },
        new("InventoryGroupDisplays", [
            new("display-1", [
                new("InventoryDisplayNumber", "1"), new("InventoryDisplayName", "Sample display"),
                new("InventoryDisplaySignalMode", "2560 × 1440"), new("InventoryDisplaySignalRefresh", "119.88 Hz"),
                new("InventoryDisplayVrr", null, InventoryAvailability.NotSupported),
                new("InventoryDisplaySupportedModes", "2560 × 1440 @ 120 Hz · 1920 × 1080 @ 60 Hz")
            ])
        ]) { Source = "QueryDisplayConfig", NoteKey = "InventoryDisplaysNote", IncludeInSummary = false },
        new("InventoryGroupApplications", Enumerable.Range(1, 30).Select(index =>
            new InventoryDevice("application-" + index, [new("InventoryApplicationName", $"Café sample {index:00}"),
                new("InventoryApplicationVersion", "1.2.3"), new("InventoryApplicationPublisher", "Example Studio")])
            { Source = @"HKCU\Uninstall" }).ToArray())
            { Source = @"...\CurrentVersion\Uninstall", NoteKey = "InventoryApplicationsNote", IncludeInSummary = false },
        new("InventoryGroupServices", [new("service", [new("InventoryServiceDisplayName", "Sample Backup"),
            new("InventoryServiceState", "InventoryRunning") { ValueIsLocalizationKey = true },
            new("InventoryServiceStartMode", "InventoryManual") { ValueIsLocalizationKey = true }])])
            { Source = "Win32_Service", NoteKey = "InventoryServicesNote", IsPartial = true, IncludeInSummary = false },
        new("InventoryGroupStartup", [])
            { Source = "Run / RunOnce / Startup", NoteKey = "InventoryStartupNote", Availability = InventoryAvailability.AccessDenied, IncludeInSummary = false }
    ]);

    private static void Click(Visual root, string name) =>
        Find<Button>(root, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static T Find<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void CaptureIfRequested(Window window, string locale, string scenario, int width)
    {
        var output = Environment.GetEnvironmentVariable("FAULTWITNESS_STAGE5_VISUAL_OUTPUT");
        if (string.IsNullOrEmpty(output) || locale != "it") return;
        Directory.CreateDirectory(output);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No captured inventory frame.");
        VisualRenderGeometry.AssertFrameMatches(window, frame, width, 900, scenario);
        frame.Save(Path.Combine(output, scenario + ".png"), new PngBitmapEncoderOptions());
    }
}
