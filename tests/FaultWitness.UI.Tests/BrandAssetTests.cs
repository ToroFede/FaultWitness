using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using FaultWitness.App.Views.Components;

namespace FaultWitness.UI.Tests;

public sealed class BrandAssetTests
{
    [AvaloniaFact]
    public void RenderVectorMarkAtPackageSizes()
    {
        if (Environment.GetEnvironmentVariable("FW_ICON_OUTPUT") is not { Length: > 0 } output) return;
        Directory.CreateDirectory(output);
        foreach (var size in new[] { 16, 24, 32, 48, 64, 128, 256, 512, 1024 })
        {
            var mark = new BrandMark();
            var window = new Avalonia.Controls.Window { Width = size, Height = size, Content = mark };
            window.Show();
            window.UpdateLayout();
            mark.Measure(new Size(size, size));
            mark.Arrange(new Rect(0, 0, size, size));
            using var bitmap = new RenderTargetBitmap(new PixelSize(size, size));
            bitmap.Render(mark);
            window.Close();
            bitmap.Save(Path.Combine(output, $"{size}.png"), new PngBitmapEncoderOptions());
        }
    }
}
