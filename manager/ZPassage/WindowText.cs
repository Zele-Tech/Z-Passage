// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace ZPassage;

// Text blocks constructed before entering a window can retain the app's
// default foreground instead of acquiring the window's requested theme.
internal static class WindowText
{
    internal static Action<ElementTheme> Attach(FrameworkElement root)
    {
        var foreground = new SolidColorBrush();
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, foreground));
        root.Resources[typeof(TextBlock)] = style;

        var accessibility = new AccessibilitySettings();
        var colors = new UISettings();
        void Refresh(ElementTheme theme)
        {
            foreground.Color = accessibility.HighContrast
                ? colors.GetColorValue(UIColorType.Foreground)
                : theme == ElementTheme.Dark
                    ? Color.FromArgb(255, 245, 245, 245)
                    : Color.FromArgb(255, 26, 26, 26);
        }
        root.ActualThemeChanged += (_, _) => Refresh(root.ActualTheme);
        Refresh(root.ActualTheme);
        return Refresh;
    }
}
