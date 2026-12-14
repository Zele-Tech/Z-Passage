// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace ZPassage;

internal sealed class AccentPalette
{
    private const string BackgroundKey = "ButtonBackgroundPointerOver";
    private const string ForegroundKey = "ButtonForegroundPointerOver";
    private static readonly UISettings SystemColors = new();
    private static readonly AccessibilitySettings Accessibility = new();
    private static SolidColorBrush? hoverBackground;
    private static SolidColorBrush? hoverForeground;
    private Color? selected;

    internal StackPanel Panel { get; } = new() { Spacing = 6 };

    private static string PreferencePath(ProfileStore store) => Path.Combine(store.Root, "accent-v1.txt");

    internal static Color? Load(ProfileStore store)
    {
        try
        {
            var path = PreferencePath(store);
            if (!File.Exists(path) || new FileInfo(path).Length > 16) return null;
            string value = File.ReadAllText(path).Trim();
            return value.Length == 6 && uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)
                ? FromRgb(rgb) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static Color FromRgb(uint rgb) =>
        Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    internal static void Apply(Color? preference)
    {
        var background = preference ?? SystemColors.GetColorValue(UIColorType.Accent);
        var foreground = ContrastingText(background);
        if (Accessibility.HighContrast)
        {
            background = SystemColors.UIElementColor(UIElementType.Highlight);
            foreground = SystemColors.UIElementColor(UIElementType.HighlightText);
        }
        if (hoverBackground is null || hoverForeground is null)
        {
            // Keep our own brushes. The merged WinUI resources can return read-only theme brushes.
            hoverBackground = new SolidColorBrush(background);
            hoverForeground = new SolidColorBrush(foreground);
            Application.Current.Resources[BackgroundKey] = hoverBackground;
            Application.Current.Resources[ForegroundKey] = hoverForeground;
            return;
        }

        if (!hoverBackground.Color.Equals(background)) hoverBackground.Color = background;
        if (!hoverForeground.Color.Equals(foreground)) hoverForeground.Color = foreground;
    }

    private static Color ContrastingText(Color color)
    {
        static double Linear(byte component)
        {
            double value = component / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        double luminance = 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        return luminance >= Math.Sqrt(1.05 * 0.05) - 0.05 ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White;
    }

    internal AccentPalette(ProfileStore store, Func<string, string, string> text)
    {
        selected = Load(store);
        Panel.Children.Add(new TextBlock { Text = text("Akcentna boja", "Accent color") });
        var swatches = new StackPanel { Spacing = 4 };
        Panel.Children.Add(swatches);
        var choices = new (Color? Color, string Label)[]
        {
            (null, text("Koristi akcentnu boju Windowsa", "Use Windows accent color")),
            (FromRgb(0x2563EB), text("Plava", "Blue")),
            (FromRgb(0x0F766E), text("Tirkizna", "Teal")),
            (FromRgb(0x15803D), text("Zelena", "Green")),
            (FromRgb(0x7C3AED), text("Ljubičasta", "Purple")),
            (FromRgb(0xBE185D), text("Ružičasta", "Pink")),
            (FromRgb(0xC2410C), text("Narančasta", "Orange"))
        };
        var group = Guid.NewGuid().ToString();
        var custom = new RadioButton { GroupName = group, IsEnabled = false };
        var customBrush = new SolidColorBrush();
        custom.Content = Swatch(customBrush, text("Vlastita boja", "Custom color"));
        bool predefined = choices.Any(choice => Nullable.Equals(choice.Color, selected));
        var palette = new Grid { ColumnSpacing = 4 };
        for (int column = 0; column < 3; column++) palette.ColumnDefinitions.Add(new ColumnDefinition());
        for (int row = 0; row < 2; row++) palette.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < choices.Length; i++)
        {
            var choice = choices[i];
            var option = new RadioButton { GroupName = group, MinWidth = 0, IsChecked = Nullable.Equals(choice.Color, selected) };
            option.Content = choice.Color is Color color ? Swatch(new SolidColorBrush(color), choice.Label) : choice.Label;
            AutomationProperties.SetName(option, choice.Label);
            option.Checked += (_, _) => Select(choice.Color);
            if (i == 0) swatches.Children.Add(option);
            else
            {
                Grid.SetColumn(option, (i - 1) % 3);
                Grid.SetRow(option, (i - 1) / 3);
                palette.Children.Add(option);
            }
        }
        swatches.Children.Add(palette);
        custom.Visibility = predefined ? Visibility.Collapsed : Visibility.Visible;
        customBrush.Color = selected ?? SystemColors.GetColorValue(UIColorType.Accent);
        custom.IsChecked = !predefined;
        AutomationProperties.SetName(custom, text("Vlastita boja", "Custom color"));
        custom.Checked += (_, _) => Select(customBrush.Color);
        custom.IsEnabled = !predefined;
        swatches.Children.Add(custom);

        var picker = new ColorPicker { IsHexInputVisible = false, IsAlphaEnabled = false };
        var flyout = new Flyout();
        var pickerPanel = new StackPanel { Spacing = 8 };
        pickerPanel.Children.Add(picker);
        var useColor = new Button { Content = text("Primijeni boju", "Apply color") };
        pickerPanel.Children.Add(useColor);
        flyout.Content = pickerPanel;
        flyout.Opening += (_, _) => picker.Color = selected ?? SystemColors.GetColorValue(UIColorType.Accent);
        useColor.Click += (_, _) =>
        {
            customBrush.Color = picker.Color;
            custom.Visibility = Visibility.Visible;
            custom.IsEnabled = true;
            custom.IsChecked = true;
            Select(picker.Color);
            flyout.Hide();
        };
        Panel.Children.Add(new Button { Content = text("Odaberi drugu boju", "Choose another color"), Flyout = flyout });

        void Select(Color? color)
        {
            selected = color;
        }
    }

    private static Border Swatch(SolidColorBrush brush, string label)
    {
        var square = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(4), Background = brush };
        ToolTipService.SetToolTip(square, label);
        return square;
    }

    internal void Save(ProfileStore store)
    {
        if (Nullable.Equals(selected, Load(store))) return;
        var value = selected is Color color ? FormattableString.Invariant($"{color.R:X2}{color.G:X2}{color.B:X2}") : "system";
        ProfileStore.AtomicWrite(PreferencePath(store), System.Text.Encoding.UTF8.GetBytes(value));
        Apply(selected);
    }
}
