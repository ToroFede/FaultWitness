using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using FaultWitness.App.Views.Components;

namespace FaultWitness.UI.Tests;

/// <summary>Isolated, synthetic visual study; it is not used by the application.</summary>
public sealed class UnifiedVisualStudyTests
{
    [AvaloniaFact]
    public void ExistingControls_RenderUnifiedStudyInBothThemes()
    {
        var target = Environment.GetEnvironmentVariable("FAULTWITNESS_UNIFIED_STUDY_OUTPUT");
        foreach (var dark in new[] { false, true })
        {
            var accent = Brush(dark ? "#76D0C0" : "#087B78");
            var text = Brush(dark ? "#E6EEEC" : "#203338");
            var muted = Brush(dark ? "#B4C4C0" : "#526B6B");
            var canvas = Brush(dark ? "#121B1C" : "#F1F5F3");
            var surface = Brush(dark ? "#1B2929" : "#FFFFFF");
            var border = Brush(dark ? "#3A504C" : "#D6E3DE");
            var alert = Brush(dark ? "#FFAAA0" : "#B2444B");
            var attention = Brush(dark ? "#F2C582" : "#986013");
            TextBlock Label(string value, double size = 15, IBrush? color = null, FontWeight weight = FontWeight.Normal) =>
                new() { Text = value, FontSize = size, Foreground = color ?? text, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
            var root = new StackPanel { Spacing = 18, Margin = new Thickness(48, 38), Width = 930, HorizontalAlignment = HorizontalAlignment.Center };
            root.Children.Add(Label("Panoramica", 30, text, FontWeight.SemiBold));
            root.Children.Add(Label("Ultima analisi: oggi alle 11:05  ·  10–17 novembre  ·  dati sintetici", 15, muted));
            var summary = new StackPanel { Spacing = 10 };
            summary.Children.Add(Label("Una situazione richiede attenzione", 23, text, FontWeight.SemiBold));
            summary.Children.Add(Label("È stato registrato un riavvio inatteso. Sono presenti anche due arresti applicativi; alcune fonti non coprono tutto il periodo.", 15, muted));
            var card = new SurfaceCard { Background = surface, BorderBrush = border, Padding = new Thickness(22), Content = summary };
            root.Children.Add(card);
            root.Children.Add(Label("Problemi da esaminare", 19, text, FontWeight.SemiBold));
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            header.Children.Add(new Ellipse { Width = 10, Height = 10, Fill = alert, VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(Label("Problema significativo  ·  Riavvio inatteso  ·  16 nov, 21:16", 15, text, FontWeight.SemiBold));
            var disclosure = new Expander { Header = header, IsExpanded = true, Content = Label("Il riavvio è documentato. La causa non è ancora stabilita; apri le fonti per approfondire.", 15, muted), Background = surface, BorderBrush = border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(12) };
            root.Children.Add(disclosure);
            root.Children.Add(Label("Incidenti nel periodo", 19, text, FontWeight.SemiBold));
            var timeline = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*,*"), Height = 70, ColumnSpacing = 8 };
            for (var i = 0; i < 8; i++)
            {
                var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 6 };
                var hasIncident = i is 0 or 6 or 7;
                cell.Children.Add(new Border { Height = hasIncident ? 28 : 2, Width = 30, Background = hasIncident ? (i == 6 ? alert : attention) : border, CornerRadius = new CornerRadius(3) });
                cell.Children.Add(Label((10 + i).ToString(System.Globalization.CultureInfo.InvariantCulture), 13, muted));
                Grid.SetColumn(cell, i); timeline.Children.Add(cell);
            }
            root.Children.Add(timeline);
            root.Children.Add(Label("3 incidenti distinti  ·  intervallo 10–17 novembre  ·  copertura parziale", 13, muted));
            var win = new Window { Width = 1060, Height = 740, Content = new ScrollViewer { Content = root }, Background = canvas,
                RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
            win.Resources["AppText"] = text; win.Resources["AppMuted"] = muted; win.Resources["AppAccent"] = accent;
            win.Resources["AppCard"] = surface; win.Resources["AppBorder"] = border;
            try
            {
                win.Show(); win.UpdateLayout(); Avalonia.Threading.Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(3);
                using var frame = win.CaptureRenderedFrame() ?? throw new InvalidOperationException("Unified study did not render.");
                Assert.Equal(1060, frame.PixelSize.Width); Assert.Equal(740, frame.PixelSize.Height);
                Assert.True(disclosure.IsExpanded); Assert.Equal(8, timeline.Children.Count);
                if (!string.IsNullOrWhiteSpace(target)) { Directory.CreateDirectory(target); frame.Save(System.IO.Path.Combine(target, $"avalonia-study-{(dark ? "dark" : "light")}.png"), new PngBitmapEncoderOptions()); }
            }
            finally { win.Close(); }
        }
    }
    private static SolidColorBrush Brush(string value) => SolidColorBrush.Parse(value);
}
