using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using Avalonia.Markup.Xaml;
using FaultWitness.App.Presentation;

namespace FaultWitness.App.Views.Pages;

public sealed partial class SettingsView : UserControl
{
    private static readonly string[] SelectorNames = ["LanguageSelector", "ThemeSelector", "DefaultPeriod", "RetentionSelector"];
    private bool synchronizing;
    private int? proposedRetention;
    private (bool Wide, bool Paired)? currentLayout;
    public event Action<string, int>? SettingChanged;
    public event Action? ClearDataRequested;

    public SettingsView() => AvaloniaXamlLoader.Load(this);

    private void SettingsSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var wide = width >= 860;
        var paired = width >= 510;
        if (currentLayout == (wide, paired)) return;
        currentLayout = (wide, paired);

        this.FindControl<Border>("ThemeIllustration")!.IsVisible = wide;
        this.FindControl<Grid>("GeneralLayout")!.ColumnDefinitions = new ColumnDefinitions(wide ? "3*,2*" : "*,0");
        ArrangePair(this.FindControl<Grid>("SettingsDetails")!, this.FindControl<Border>("AboutCard")!, wide, "3*,2*");
        ArrangePair(this.FindControl<Grid>("PreferenceFields")!, this.FindControl<StackPanel>("ThemeSettingField")!, paired, "*,*");
    }

    private static void ArrangePair(Grid grid, Control second, bool paired, string columns)
    {
        grid.ColumnDefinitions = new ColumnDefinitions(paired ? columns : "*");
        grid.RowDefinitions = new RowDefinitions(paired ? "Auto" : "Auto,Auto");
        Grid.SetColumn(second, paired ? 1 : 0);
        Grid.SetRow(second, paired ? 0 : 1);
    }

    private void PolicySizeChanged(object? sender, SizeChangedEventArgs args)
    {
        var width = Math.Min(360, args.NewSize.Width);
        this.FindControl<StackPanel>("PeriodSettingField")!.Width = width;
        this.FindControl<StackPanel>("RetentionSettingField")!.Width = width;
    }

    public void Refresh(SettingsPresentation presentation)
    {
        var focused = SelectorNames.Select(name => this.FindControl<ComboBox>(name)!)
            .FirstOrDefault(control => control.IsKeyboardFocusWithin);
        synchronizing = true;
        HideRetentionConfirmation();
        DataContext = presentation;
        this.FindControl<TextBlock>("BuildCopyStatus")!.IsVisible = false;
        SetOptions("LanguageSelector", presentation.Languages, presentation.LanguageIndex);
        SetOptions("ThemeSelector", presentation.Themes, presentation.ThemeIndex);
        SetOptions("DefaultPeriod", presentation.Periods, presentation.PeriodIndex);
        SetOptions("RetentionSelector", presentation.RetentionOptions, presentation.RetentionIndex);
        synchronizing = false;
        focused?.Focus();
    }

    private void SetOptions(string name, IReadOnlyList<string> options, int selectedIndex)
    {
        var combo = this.FindControl<ComboBox>(name)!;
        combo.ItemsSource = options;
        combo.SelectedIndex = selectedIndex;
    }

    private void MotionChanged(object? sender, RoutedEventArgs args)
    {
        if (!synchronizing && sender is CheckBox check) SettingChanged?.Invoke("ReduceMotion", check.IsChecked == true ? 1 : 0);
    }
    private void BackdropChanged(object? sender, RoutedEventArgs args)
    {
        if (!synchronizing && sender is CheckBox check) SettingChanged?.Invoke("UseSystemBackdrop", check.IsChecked == true ? 1 : 0);
    }
    private void LanguageChanged(object? sender, SelectionChangedEventArgs args) => RaiseChange("LanguageSelector", "Language");
    private void ThemeChanged(object? sender, SelectionChangedEventArgs args) => RaiseChange("ThemeSelector", "Theme");
    private void PeriodChanged(object? sender, SelectionChangedEventArgs args) => RaiseChange("DefaultPeriod", "Period");
    private void RetentionChanged(object? sender, SelectionChangedEventArgs args)
    {
        if (synchronizing || sender is not ComboBox { SelectedIndex: >= 0 } combo ||
            DataContext is not SettingsPresentation model) return;
        var index = combo.SelectedIndex;
        var days = SettingsPresentation.RetentionDaysAt(index);
        var previous = SettingsPresentation.RetentionDaysAt(model.RetentionIndex);
        HideRetentionConfirmation();
        if (days == previous) return;
        if (previous > 0 && days > previous)
        {
            SettingChanged?.Invoke("Retention", index);
            return;
        }

        synchronizing = true;
        combo.SelectedIndex = model.RetentionIndex;
        synchronizing = false;
        proposedRetention = index;
        this.FindControl<TextBlock>("RetentionPolicyHelp")!.IsVisible = false;
        this.FindControl<TextBlock>("RetentionWarning")!.Text = days == 0 ? model.RetentionHelp : model.Text[previous == 0 ? "RetentionResume" : "RetentionWindowWarning"];
        this.FindControl<Button>("ConfirmRetention")!.Content = model.RetentionOptions[index];
        this.FindControl<StackPanel>("RetentionConfirmation")!.IsVisible = true;
        this.FindControl<Button>("CancelRetention")!.Focus();
    }

    private void HideRetentionConfirmation()
    {
        proposedRetention = null;
        this.FindControl<StackPanel>("RetentionConfirmation")!.IsVisible = false;
        this.FindControl<TextBlock>("RetentionPolicyHelp")!.IsVisible = true;
    }

    private void CancelRetentionClick(object? sender, RoutedEventArgs args)
    {
        HideRetentionConfirmation();
        this.FindControl<ComboBox>("RetentionSelector")!.Focus();
    }

    private void ConfirmRetentionClick(object? sender, RoutedEventArgs args)
    {
        var index = proposedRetention;
        CancelRetentionClick(sender, args);
        if (index.HasValue) SettingChanged?.Invoke("Retention", index.Value);
    }

    private void RaiseChange(string controlName, string setting)
    {
        if (!synchronizing && DataContext is SettingsPresentation presentation && this.FindControl<ComboBox>(controlName) is { SelectedIndex: >= 0 } combo)
            SettingChanged?.Invoke(setting, combo.SelectedIndex);
    }

    private async void CopyBuildIdClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not SettingsPresentation model) return;
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        var copied = false;
        if (clipboard is not null)
        {
            try
            {
                await clipboard.SetTextAsync(SettingsPresentation.FullBuild);
                copied = true;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or
                UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) { }
        }
        var status = this.FindControl<TextBlock>("BuildCopyStatus")!;
        status.Text = model.Text[copied ? "PolishUiBuildCopied" : "PolishUiBuildCopyUnavailable"];
        status.IsVisible = true;
        if (!copied && this.FindControl<TextBox>("FullBuildId") is { } field)
        {
            field.Focus();
            field.SelectAll();
        }
    }

    private void ClearRequested(object? sender, RoutedEventArgs args) => ClearDataRequested?.Invoke();
}
