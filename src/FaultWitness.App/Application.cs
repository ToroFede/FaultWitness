using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using FaultWitness.Design;

namespace FaultWitness.App;

public sealed class Application : Avalonia.Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        var tokens = DesignTokenCatalog.LoadDefault();
        Resources.ThemeDictionaries[ThemeVariant.Light] = Palette(tokens, "light");
        Resources.ThemeDictionaries[ThemeVariant.Dark] = Palette(tokens, "dark");
        foreach (var key in tokens.Keys.Where(key => key.StartsWith("primitive.space.", StringComparison.Ordinal) || key.StartsWith("primitive.radius.", StringComparison.Ordinal) || key.StartsWith("primitive.fontSize.", StringComparison.Ordinal) || key.StartsWith("component.", StringComparison.Ordinal)))
            Resources[key] = tokens.Resolve(key);
        foreach (var name in new[] { "Deep", "Night", "Blue", "Teal", "Wave", "Mint", "Light", "Subtle" })
        {
            var color = Color.Parse(tokens.Text("primitive.color.trace" + name));
            Resources["Trace" + name] = new SolidColorBrush(color);
            Resources["Trace" + name + "Color"] = color;
        }
        Resources["TechnicalFont"] = new FontFamily(OperatingSystem.IsWindows() ? "Consolas" :
            OperatingSystem.IsMacOS() ? "Menlo" : "DejaVu Sans Mono, Liberation Mono, monospace");
        Resources["UiCardPadding"] = new Thickness(tokens.Number("component.redesign.cardPadding"));
        Resources["UiCompactCardPadding"] = new Thickness(tokens.Number("primitive.space.4"));
        Resources["UiStatusBadgePadding"] = new Thickness(tokens.Number("primitive.space.2"), tokens.Number("primitive.space.1"));
        Resources["UiCardRadius"] = new CornerRadius(tokens.Number("component.redesign.cardRadius"));
        Resources["UiInteractionDuration"] = TimeSpan.FromMilliseconds(tokens.Number("component.redesign.interactionMilliseconds"));
        Resources["UiSurfacePadding"] = new Thickness(tokens.Number("primitive.space.4"));
        Resources["UiSurfaceRadius"] = new CornerRadius(tokens.Number("primitive.radius.small"));
        Resources["UiActionRadius"] = new CornerRadius(tokens.Number("component.action.primary.radius"));
        Resources["UiButtonPadding"] = new Thickness(tokens.Number("primitive.space.3"), tokens.Number("primitive.space.2"));
        Resources["UiNavPadding"] = new Thickness(tokens.Number("primitive.space.2"));
        Resources["UiCommandMargin"] = new Thickness(0, 0, tokens.Number("primitive.space.3"), tokens.Number("primitive.space.2"));
        Resources["UiGroupMargin"] = new Thickness(0, tokens.Number("primitive.space.2"), 0, 0);
        Resources["UiNavMargin"] = new Thickness(tokens.Number("primitive.space.3"), tokens.Number("primitive.space.6"), tokens.Number("primitive.space.3"), tokens.Number("primitive.space.4"));
        Resources["UiDestinationsMargin"] = new Thickness(0, tokens.Number("primitive.space.8"), 0, 0);
        Resources["UiStatusMargin"] = new Thickness(0, tokens.Number("primitive.space.4"), 0, 0);
        Styles.Add(new StyleInclude(new Uri("avares://FaultWitness/")) { Source = new Uri("avares://FaultWitness/Styles/SharedStyles.axaml") });
        Styles.Add(new StyleInclude(new Uri("avares://FaultWitness/")) { Source = new Uri("avares://FaultWitness/Styles/RedesignStyles.axaml") });
    }

    private static ResourceDictionary Palette(DesignTokenCatalog tokens, string theme)
    {
        SolidColorBrush Brush(string name) => SolidColorBrush.Parse(tokens.Text($"semantic.{theme}.color.{name}"));
        var shadow = Color.Parse(tokens.Text("primitive.color.shadow"));
        return new ResourceDictionary
        {
            ["CheckBoxCheckBackgroundFillChecked"] = Brush("accent"),
            ["CheckBoxCheckBackgroundFillCheckedPointerOver"] = Brush("accentHover"),
            ["CheckBoxCheckBackgroundFillCheckedPressed"] = Brush("accentPressed"),
            ["CheckBoxCheckGlyphForegroundChecked"] = Brush("accentForeground"),
            ["CheckBoxCheckGlyphForegroundCheckedPointerOver"] = Brush("accentForeground"),
            ["CheckBoxCheckGlyphForegroundCheckedPressed"] = Brush("accentForeground"),
            ["AppBackground"] = Brush("canvas"), ["AppSurface"] = Brush("surface"), ["AppSurfaceMuted"] = Brush("surfaceMuted"),
            ["AppNavigation"] = Brush("surface"), ["AppCard"] = Brush("surface"), ["AppHero"] = Brush("surfaceMuted"),
            ["UiCardShadow"] = new BoxShadows(new BoxShadow { OffsetY = tokens.Number("component.redesign.shadowOffset"), Blur = tokens.Number("component.redesign.shadowBlur"), Color = Color.FromArgb((byte)(255 * tokens.Number("component.redesign.shadowOpacity")), shadow.R, shadow.G, shadow.B) }),
            ["AppText"] = Brush("text"), ["AppMuted"] = Brush("textMuted"), ["AppBorder"] = Brush("border"),
            ["AppAccent"] = Brush("accent"), ["AppAccentForeground"] = Brush("accentForeground"), ["AppAccentHover"] = Brush("accentHover"), ["AppAccentPressed"] = Brush("accentPressed"), ["AppAttention"] = Brush("attention"), ["AppError"] = Brush("error"),
            ["AppReady"] = Brush("ready"), ["AppContext"] = Brush("context"), ["AppUnknown"] = Brush("unknown"), ["AppSelection"] = Brush("selection")
        };
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (desktop.Args is ["--review", var file])
                window.Opened += async (_, _) => await ReportReview.OpenAsync(window, file).ConfigureAwait(true);
            else if (desktop.Args is ["--review-smoke", var input, var output])
                window.Opened += async (_, _) => desktop.Shutdown(await ReportReview.VerifyAsync(window, input, output).ConfigureAwait(true));
        }
        base.OnFrameworkInitializationCompleted();
    }
}
