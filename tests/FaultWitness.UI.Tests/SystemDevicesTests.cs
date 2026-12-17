using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FaultWitness.App;
using FaultWitness.App.Presentation;
using FaultWitness.App.Views.Components;
using FaultWitness.App.Views.Pages;
using FaultWitness.Core;

namespace FaultWitness.UI.Tests;

[Trait("Suite", "Headless")]
public sealed class SystemDevicesTests
{
    private static SystemInventorySnapshot Machine() => new([
        new("InventoryGroupOperatingSystem", [new("os", [new("InventoryOperatingSystem", "Windows 11 Pro · Esempio")])]),
        new("InventoryGroupProcessorMemory", [new("cpu", [new("InventoryMemoryGiB", "32")])]),
        new("InventoryGroupGraphics", [
            new("gpu0", [new("InventoryGraphicsName", "Example Graphics 7800 · Dedicata"),
                new("InventoryGraphicsVendor", "Example"), new("InventoryGraphicsDriverVersion", "26.11.3"),
                new("InventoryGraphicsDriverDate", "2026-10-12")]),
            new("gpu1", [new("InventoryGraphicsName", "Example Graphics 120 · Integrata"),
                new("InventoryGraphicsDriverVersion", "14.2.0")])
        ]) { Source = "Win32_VideoController" },
        new("InventoryGroupDisplays", Enumerable.Range(1, 3).Select(i => new InventoryDevice($"screen{i}", [
            new("InventoryDisplayNumber", i.ToString(System.Globalization.CultureInfo.InvariantCulture)), new("InventoryDisplayName", "Example Studio 27"),
            new("InventoryDisplayRole", i == 2 ? "InventoryDisplayPrimary" : "InventoryDisplaySecondary")
                { ValueIsLocalizationKey = true, Source = "EnumDisplayDevices" },
            new("InventoryDisplayPosition", i switch { 1 => "X -2560   Y 0", 2 => "X 0   Y 0", _ => "X 2560   Y -80" }),
            new("InventoryDisplayDesktopMode", "2560 × 1440"),
            new("InventoryDisplayDesktopRefresh", $"{60 * i} Hz"),
            new("InventoryDisplaySignalRefresh", "180 Hz"),
            new("InventoryDisplayHdrActive", null, InventoryAvailability.AccessDenied),
            new("InventoryDisplaySupportedModes", "1920 × 1080 · 60 Hz / 2560 × 1440 · 120 Hz")
        ])).ToArray()) { Source = "QueryDisplayConfig", NoteKey = "InventoryDisplaysNote" },
        new("InventoryGroupStorage", Enumerable.Range(1, 4).Select(i => new InventoryDevice($"disk{i}", [
            new("InventoryStorageModel", "Example Drive Pro " + new string('X', 80)),
            new("InventoryStorageCapacityGiB", $"{512 * i}"), new("InventoryStorageBus", "NVMe")
        ])).ToArray()) { Source = "MSFT_PhysicalDisk" }
    ]);

    [Fact]
    public void MissingValuesKeepTheMeaningReportedByTheSource()
    {
        var language = new FaultWitness.Localization.LocalizationService();
        InventoryField[] gaps = [
            new("InventoryStorageFirmware", null),
            new("InventoryStorageFirmware", null, InventoryAvailability.Unavailable),
            new("InventoryStorageFirmware", null, InventoryAvailability.AccessDenied),
            new("InventoryStorageFirmware", null, InventoryAvailability.NotSupported),
            new("InventoryStorageFirmware", "InventoryNotApplicable") { ValueIsLocalizationKey = true }
        ];
        var rows = gaps.Select(field => InventoryFieldPresentation.From(field, language)).ToArray();
        Assert.All(rows, row => Assert.False(row.IsAvailable));
        Assert.Equal(gaps.Length, rows.Select(row => row.Value).Distinct().Count());
    }

    [Fact]
    public void MissingDisplayRoleIsNotInferredFromDesktopOriginOrOrdinal()
    {
        var display = new InventoryDevice("display", [
            new("InventoryDisplayNumber", "1"), new("InventoryDisplayPosition", "X 0   Y 0"),
            new("InventoryDisplayRole", null, InventoryAvailability.Unavailable)
        ]);
        var language = new FaultWitness.Localization.LocalizationService();
        var labels = new SystemInventoryLabels(language);
        var card = InventoryDevicePresentation.From(display, language).ForComponent(1, labels["InventoryGroupDisplays"]);
        Assert.DoesNotContain(labels["InventoryDisplayPrimary"], card.Heading);
        Assert.DoesNotContain(labels["InventoryDisplaySecondary"], card.Heading);
        Assert.False(Assert.Single(card.Fields, field => field.Key == "InventoryDisplayRole").IsAvailable);
    }

    [AvaloniaFact]
    public async Task FilterKeepsTheOriginalOrdinalAndDisclosureOfIdenticalModels()
    {
        using var vm = new MainViewModel(new TestServices
        {
            StructuredInventory = Machine(),
            Settings = new UserSettings(Language: "it", Theme: AppTheme.Light, ReduceMotion: true)
        });
        var window = new MainWindow(vm);
        VisualRenderGeometry.ShowAtRequestedGeometry(window, 1440, 1000);
        try
        {
            vm.Navigate(AppPage.System);
            Assert.Empty(vm.SystemInventory.Groups);
            await vm.RefreshInventoryAsync();
            CaptureAxamlTests.Settle(window);
            var view = Assert.IsType<SystemView>(window.FindControl<ContentControl>("PageHost")!.Content);
            var model = Assert.IsType<SystemPresentation>(view.DataContext);
            model.CategoryIndex = 3;
            model.ShowSources = true;
            CaptureAxamlTests.Settle(window);
            Assert.Equal(2, Assert.Single(model.Inventory.Groups).Devices.Count);
            Capture(window, "system-devices", 1440, 1000);
            model.CategoryIndex = 4;
            CaptureAxamlTests.Settle(window);
            var screens = Assert.Single(model.Inventory.Groups).Devices;
            Assert.Equal(3, screens.Count);
            Assert.Contains("X -2560", screens[0].Summary);
            Assert.Contains("Principale", screens[1].Heading);
            Assert.Contains("Y -80", screens[2].Summary);
            Assert.Contains("Secondario", screens[2].Heading);
            var scroll = view.FindControl<ScrollViewer>("SystemScroll")!;
            scroll.ScrollToEnd();
            CaptureAxamlTests.Settle(window);
            Capture(window, "system-screens", 1440, 1000);
            model.InventorySearch = "Principale";
            Assert.Same(screens[1], Assert.Single(Assert.Single(model.Inventory.Groups).Devices));
            model.InventorySearch = "120 Hz";
            Assert.Equal(3, Assert.Single(model.Inventory.Groups).Devices.Count);
            model.InventorySearch = "Schermo 2";
            var second = Assert.Single(Assert.Single(model.Inventory.Groups).Devices);
            Assert.Same(screens[1], second);
            Assert.Contains("120 Hz", second.Summary);
            second.IsExpanded = true;
            model.CategoryIndex = 5;
            Assert.Empty(model.Inventory.Groups);
            model.InventorySearch = "";
            window.Width = 560;
            CaptureAxamlTests.Settle(window);
            Assert.Equal(4, Assert.Single(model.Inventory.Groups).Devices.Count);
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
            model.InventorySearch = "1536";
            Assert.StartsWith("#03", Assert.Single(Assert.Single(model.Inventory.Groups).Devices).Heading);
            model.InventorySearch = "";
            model.CategoryIndex = 4;
            Assert.True(Assert.Single(model.Inventory.Groups).Devices[1].IsExpanded);
            Assert.False(Assert.Single(model.Inventory.Groups).Devices[2].IsExpanded);
            CaptureAxamlTests.Settle(window);
            Assert.True(scroll.Extent.Width <= scroll.Viewport.Width + 1);
        }
        finally { window.Close(); }
    }

    private static void Capture(MainWindow window, string name, int width, int height)
    {
        if (Environment.GetEnvironmentVariable("FW_RENDER") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame was rendered.");
        VisualRenderGeometry.AssertFrameMatches(window, frame, width, height, name);
        frame.Save(Path.Combine(output, name + ".png"), new PngBitmapEncoderOptions());
    }
}
