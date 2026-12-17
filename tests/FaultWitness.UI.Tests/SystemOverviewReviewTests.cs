using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Headless")]
public sealed class SystemOverviewReviewTests
{
    [AvaloniaFact]
    public async Task OverviewKeepsRealFactsAndSourcesDiscoverableInWideAndCompactLayouts()
    {
        using var vm = new MainViewModel(new TestServices
        {
            Settings = new UserSettings(Language: "it", Theme: AppTheme.Light, ReduceMotion: true),
            StructuredInventory = Inventory()
        });
        var window = new MainWindow(vm);
        VisualRenderGeometry.ShowAtRequestedGeometry(window, 1440, 900);
        try
        {
            vm.Navigate(AppPage.System);
            await vm.RefreshInventoryAsync();
            var view = Assert.IsType<SystemView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var presentation = Assert.IsType<SystemPresentation>(view.DataContext);
            foreach (var width in new[] { 1440, 560 })
            {
                window.Width = width;
                vm.ChangeSettings(vm.Settings with { Theme = width == 560 ? AppTheme.Dark : AppTheme.Light });
                view.OpenInformation();
                Settle(window);

                Assert.Equal(width == 1440, presentation.ShowOverviewIllustration);
                Assert.Contains(presentation.OverviewFacts, fact => fact.Value == "Windows 11 Pro");
                Assert.Contains(presentation.OverviewFacts, fact => fact.Value == "32");
                Assert.Contains(presentation.OverviewFacts, fact => fact.Label == vm.Text.Get("InventoryOperatingSystem"));
                Assert.Equal(0, view.FindControl<ComboBox>("InventoryCategory")!.SelectedIndex);
                Assert.False(HasVisibleText(view, "Win32_OperatingSystem"));
                SettleAndCapture(window, "system", width);

                view.FindControl<CheckBox>("ShowInventorySources")!.IsChecked = true;
                Settle(window);
                Assert.True(presentation.ShowSources, "The provenance toggle did not update the presentation.");
                Assert.True(HasVisibleText(view, "Win32_OperatingSystem"), "The operating system source did not become visible.");
                view.FindControl<CheckBox>("ShowInventorySources")!.IsChecked = false;
                view.OpenPrograms();
                Settle(window);

                Assert.Contains(presentation.OverviewFacts, fact => fact.Value == "6");
                Assert.Contains(presentation.OverviewFacts, fact => fact.Value == presentation.Labels.Format("InventoryObservedMinimum", 2));
                Assert.Equal(width == 1440 ? 2 : 1, presentation.ProgramColumns);
                Assert.Equal(6, presentation.ProgramRows.Count);
                Assert.True(HasVisibleText(view, "RenderBench"), "The installed application did not become visible.");
                SettleAndCapture(window, "programs", width);

                var scroll = view.FindControl<ScrollViewer>("SystemScroll")!;
                Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 2,
                    $"Program view at {width} DIP extends past the viewport ({scroll.Extent.Width} > {scroll.Viewport.Width}).");
            }
        }
        finally { window.Close(); }
    }

    private static SystemInventorySnapshot Inventory() => new([
        Group("InventoryGroupOperatingSystem", "Win32_OperatingSystem",
            new("OperatingSystem", "Windows 11 Pro"), new("InventoryArchitecture", "X64"), new("InventoryDisplayVersion", "24H2")),
        Group("InventoryGroupProcessorMemory", "Win32_Processor",
            new("InventoryProcessor", "Example Core 7800"), new("InventoryProcessorCores", "8"), new("InventoryMemoryGiB", "32")),
        Group("InventoryGroupGraphics", "Win32_VideoController",
            new InventoryField("InventoryGraphicsName", "Example Graphics 7800"), new("InventoryGraphicsDriverVersion", "26.11.3")),
        Group("InventoryGroupDisplays", "QueryDisplayConfig",
            new InventoryField("InventoryDisplayNumber", "1"), new("InventoryDisplayName", "Example 27-inch"),
            new("InventoryDisplaySignalMode", "2560 × 1440"), new("InventoryDisplaySignalRefresh", "119.88 Hz")),
        Group("InventoryGroupFirmware", "Win32_BIOS", new InventoryField("InventoryBiosVersion", "1.90")),
        Group("InventoryGroupStorage", "Win32_DiskDrive",
            new InventoryField("InventoryStorageModel", "Example NVMe"), new("InventoryStorageCapacityGiB", "1024")),
        Group("InventoryGroupPower", "PowerGetActiveScheme", new InventoryField("InventoryActivePowerPlan", "Bilanciato")),
        new InventoryGroup("InventoryGroupApplications",
            ExamplePrograms
                .Select(name => new InventoryDevice(name, [
                    new("InventoryApplicationName", name), new("InventoryApplicationVersion", "1.0.0"), new("InventoryApplicationPublisher", "Example Studio")
                ])).ToArray()) { Source = "Uninstall", NoteKey = "InventoryApplicationsNote" },
        new InventoryGroup("InventoryGroupServices",
            ExampleServices.Select(name => new InventoryDevice(name,
                [new("InventoryServiceDisplayName", name)])).ToArray())
            { Source = "Win32_Service", NoteKey = "InventoryServicesNote", IsPartial = true },
        new InventoryGroup("InventoryGroupStartup", []) { Availability = InventoryAvailability.AccessDenied }
    ]);

    private static readonly string[] ExamplePrograms = ["RenderBench", "Archive Studio", "Audio Desk", "Example Browser", "Notes", "Image Editor"];

    private static readonly string[] ExampleServices = ["Example Backup", "Example Index"];

    private static InventoryGroup Group(string key, string source, params InventoryField[] fields) =>
        new(key, [new InventoryDevice(key, fields)]) { Source = source };

    private static bool HasVisibleText(SystemView view, string value) =>
        view.GetVisualDescendants().OfType<TextBlock>().Any(item => item.IsEffectivelyVisible && item.Text?.Contains(value, StringComparison.Ordinal) == true);

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static void SettleAndCapture(Window window, string name, int width)
    {
        Settle(window);
        var output = Environment.GetEnvironmentVariable("FAULTWITNESS_SYSTEM_REVIEW_OUTPUT");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No captured inventory frame.");
        VisualRenderGeometry.AssertFrameMatches(window, frame, width, 900, name);
        frame.Save(Path.Combine(output, $"{name}-{width}.png"), new PngBitmapEncoderOptions());
    }
}
