// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Windows.Graphics;

namespace ZPassage;

// A real, independent WinUI window. Windows alone owns minimize/restore/Snap.
// Every editor has its own native backdrop target, not a ContentDialog acrylic brush.
internal sealed class SettingsEditorWindow : Window
{
    private readonly Grid surface = new();
    private readonly ListView navigation = new() { SelectionMode = ListViewSelectionMode.Single };
    private readonly ComboBox compactNavigation = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Visibility = Visibility.Collapsed };
    private readonly ColumnDefinition navigationColumn = new() { Width = new GridLength(240) };
    private readonly TextBlock heading = new() { FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock navigationTitle = new() {
        FontSize = 20, TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(8, 0, 8, 0), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
    };
    private readonly Button save = new() { MinWidth = 120 };
    private readonly Button cancel = new() { MinWidth = 120 };
    private readonly Button? apply;
    private readonly TextBlock error = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, IsTextSelectionEnabled = true };
    private readonly ContentControl sectionHost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top };
    private readonly ScrollViewer scroll;
    private readonly Action<ElementTheme> refreshWindowText;
    private readonly List<(string Name, UIElement Content)> sections = new();
    private readonly TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Windows.UI.ViewManagement.AccessibilitySettings accessibility = new();
    private string? appliedMaterial;
    private string language;
    private bool accepted;
    private bool switching;
    private bool closed;
    internal Action? SaveAction { get; set; }
    internal Action<Configuration>? RefreshSyncedSettings { get; set; }

    internal SettingsEditorWindow(Window? owner, double scale, string title, string saveLabel, string cancelLabel, string theme, string material, bool compactProfile = false, bool rightToLeft = false, string language = "system", bool singleSection = false, string? applyLabel = null)
    {
        Title = "Z-Passage — " + title;
        this.language = language;
        surface.FlowDirection = rightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        surface.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        surface.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        compactNavigation.Margin = new Thickness(20, 12, 24, 0);
        surface.Children.Add(compactNavigation);
        var body = new Grid { ColumnSpacing = 16, Padding = new Thickness(16, 12, 24, 0) };
        body.ColumnDefinitions.Add(navigationColumn);
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var side = new Grid { RowSpacing = 8 };
        side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        side.RowDefinitions.Add(new RowDefinition());
        navigationTitle.Text = title;
        side.Children.Add(navigationTitle);
        Grid.SetRow(navigation, 1);
        side.Children.Add(navigation);
        body.Children.Add(side);
        var content = new StackPanel { Spacing = 16, Padding = new Thickness(4, 0, 12, 24), MaxWidth = 850, HorizontalAlignment = HorizontalAlignment.Stretch };
        if (!compactProfile && !singleSection) content.Children.Add(heading);
        content.Children.Add(sectionHost);
        scroll = new ScrollViewer { HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetColumn(scroll, 1); body.Children.Add(scroll);
        Grid.SetRow(body, 1); surface.Children.Add(body);
        var footer = new StackPanel { Padding = new Thickness(24, 12, 24, 18), Spacing = 8 };
        footer.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right };
        save.Content = saveLabel;
        cancel.Content = cancelLabel;
        void CommitFromButton(Action commit)
        {
            try { error.Visibility = Visibility.Collapsed; commit(); }
            catch (Exception e) { error.Text = UserFacingError.Describe(e, this.language); error.Visibility = Visibility.Visible; }
        }
        save.Click += (_, _) => CommitFromButton(SaveAndClose);
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(save);
        if (applyLabel is not null)
        {
            apply = new Button { Content = applyLabel, MinWidth = 100 };
            apply.Click += (_, _) => CommitFromButton(ApplyChanges);
            buttons.Children.Add(apply);
        }
        buttons.Children.Add(cancel); footer.Children.Add(buttons);
        Grid.SetRow(footer, 2); surface.Children.Add(footer);
        navigation.SelectionChanged += (_, _) => SelectSection(navigation.SelectedIndex);
        compactNavigation.SelectionChanged += (_, _) => SelectSection(compactNavigation.SelectedIndex);
        surface.SizeChanged += (_, e) => {
            bool compact = compactProfile || e.NewSize.Width < 680;
            side.Visibility = compact || singleSection ? Visibility.Collapsed : Visibility.Visible;
            navigationColumn.Width = new GridLength(compact || singleSection ? 0 : 240);
            compactNavigation.Visibility = compact && !singleSection ? Visibility.Visible : Visibility.Collapsed;
            body.ColumnSpacing = compact || singleSection ? 0 : 20;
        };
        if (compactProfile) { side.Visibility = Visibility.Collapsed; navigationColumn.Width = new GridLength(0); compactNavigation.Visibility = singleSection ? Visibility.Collapsed : Visibility.Visible; body.ColumnSpacing = 0; }
        refreshWindowText = WindowText.Attach(surface);
        Content = surface;
        surface.ActualThemeChanged += (_, _) =>
        {
            ApplySolidBackground();
            if (SystemBackdrop is PersistentMaterialBackdrop materialBackdrop)
                materialBackdrop.ApplyTheme(surface.ActualTheme);
        };
        Closed += (_, _) => { closed = true; completion.TrySetResult(accepted); };
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Z-Passage.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        ApplyAppearance(theme, material);
        // Initial size only; use the owner's or this window's monitor/work area and DPI, never repair geometry.
        if (owner is null) {
            uint dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
            if (dpi != 0) scale = dpi / 96.0;
        }
        var work = DisplayArea.GetFromWindowId(owner?.AppWindow.Id ?? AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min(work.Width, (int)Math.Round((compactProfile ? 480 : 1050) * scale));
        int height = Math.Min(work.Height, (int)Math.Round((compactProfile ? 620 : 800) * scale));
        AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    internal void ApplyLanguage(string code)
    {
        language = code;
        navigationTitle.Text = UiLanguage.Translate(code, "Postavke", "Settings");
        Title = "Z-Passage — " + navigationTitle.Text;
        surface.FlowDirection = UiLanguage.IsRightToLeft(code) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        save.Content = UiLanguage.Translate(code, "Spremi", "Save");
        cancel.Content = UiLanguage.Translate(code, "Odustani", "Cancel");
        if (apply is not null) apply.Content = UiLanguage.Translate(code, "Primijeni", "Apply");
    }

    internal void ReplaceSections(Action populate)
    {
        int selected = Math.Max(0, navigation.SelectedIndex);
        switching = true;
        try
        {
            sectionHost.Content = null;
            sections.Clear();
            navigation.Items.Clear();
            compactNavigation.Items.Clear();
            populate();
        }
        finally { switching = false; }
        SelectSection(Math.Min(selected, sections.Count - 1));
    }

    internal void AddSection(string name, UIElement content, Symbol? symbol = null)
    {
        sections.Add((name, content));
        navigation.Items.Add(CreateLabel());
        compactNavigation.Items.Add(name);
        UIElement CreateLabel()
        {
            var label = new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
            if (symbol is null) return label;
            var row = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new SymbolIcon(symbol.Value) { Width = 20, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(row, name);
            return row;
        }
        if (sections.Count == 1) SelectSection(0);
    }
    internal void SelectSection(int index)
    {
        if (switching || index < 0 || index >= sections.Count) return;
        switching = true;
        try {
            navigation.SelectedIndex = compactNavigation.SelectedIndex = index;
            heading.Text = sections[index].Name;
            sectionHost.Content = sections[index].Content;
            if (scroll.XamlRoot is not null) scroll.ChangeView(null, 0, null, true);
        } finally { switching = false; }
    }
    private void ApplySolidBackground()
    {
        var color = accessibility.HighContrast
            ? new Windows.UI.ViewManagement.UISettings().GetColorValue(Windows.UI.ViewManagement.UIColorType.Background)
            : surface.ActualTheme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 249, 249, 249);
        surface.Background = SystemBackdrop is null ? new SolidColorBrush(color) : null;
    }
    internal void ApplyAppearance(string theme, string material)
    {
        surface.RequestedTheme = theme switch { "dark" => ElementTheme.Dark, "light" => ElementTheme.Light, _ => ElementTheme.Default };
        refreshWindowText(surface.RequestedTheme == ElementTheme.Default ? surface.ActualTheme : surface.RequestedTheme);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && AppWindowTitleBar.IsCustomizationSupported())
            AppWindow.TitleBar.PreferredTheme = theme switch { "dark" => TitleBarTheme.Dark, "light" => TitleBarTheme.Light, _ => TitleBarTheme.UseDefaultAppMode };
        if (appliedMaterial != material) {
            SystemBackdrop = PersistentMaterialBackdrop.Supports(material) ? new PersistentMaterialBackdrop(material) : null;
            appliedMaterial = material;
        }
        ApplySolidBackground();
    }
    internal void ApplyChanges() => SaveAction?.Invoke();

    internal void SaveAndClose()
    {
        ApplyChanges();
        accepted = true;
        Close();
    }

    internal Task<bool> ShowAsync() { Reveal(); return completion.Task; }
    internal void Reveal()
    {
        if (closed) return;
        if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized) presenter.Restore();
        Activate();
    }
}
