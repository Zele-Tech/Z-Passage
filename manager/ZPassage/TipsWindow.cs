// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using Windows.UI.ViewManagement;

namespace ZPassage;

internal sealed class TipsWindow : Window
{
    private readonly TaskCompletionSource<bool> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool accepted;

    internal TipsWindow(Window owner, FrameworkElement content, string title, string continueLabel,
        string cancelLabel, ElementTheme theme, string material)
    {
        Title = "Z-Passage — " + title;
        var root = new Grid { RequestedTheme = theme, Padding = new Thickness(22, 16, 22, 14), RowSpacing = 14, FlowDirection = content.FlowDirection };
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var scroll = new ScrollViewer { Content = content, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        var footer = new Grid { ColumnSpacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var next = new Button { Content = continueLabel };
        var cancel = new Button { Content = cancelLabel };
        next.Click += (_, _) => { accepted = true; Close(); };
        cancel.Click += (_, _) => Close();
        footer.Children.Add(next);
        Grid.SetColumn(cancel, 1);
        footer.Children.Add(cancel);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape, ScopeOwner = root };
        escape.Invoked += (_, args) => { args.Handled = true; Close(); };
        root.KeyboardAccelerators.Add(escape);
        WindowText.Attach(root);
        Content = root;
        Closed += (_, _) => result.TrySetResult(accepted);

        if (PersistentMaterialBackdrop.Supports(material))
            SystemBackdrop = new PersistentMaterialBackdrop(material);
        else
            root.Background = new SolidColorBrush(new AccessibilitySettings().HighContrast
                ? new UISettings().GetColorValue(UIColorType.Background)
                : theme == ElementTheme.Dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 249, 249, 249));

        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && AppWindowTitleBar.IsCustomizationSupported())
            AppWindow.TitleBar.PreferredTheme = theme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Z-Passage.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        PositionNearOwner(owner, content, footer);
    }

    private void PositionNearOwner(Window owner, FrameworkElement content, FrameworkElement footer)
    {
        var ownerWindow = owner.AppWindow;
        var work = DisplayArea.GetFromWindowId(ownerWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = (owner.Content as FrameworkElement)?.XamlRoot?.RasterizationScale ?? 1;
        int Pixels(double dip) => (int)Math.Ceiling(dip * scale);

        int width = Math.Min(work.Width, Pixels(472));
        double innerWidth = Math.Max(1, width / scale - 64);
        content.Measure(new Windows.Foundation.Size(innerWidth, double.PositiveInfinity));
        footer.Measure(new Windows.Foundation.Size(innerWidth, double.PositiveInfinity));
        int height = Math.Min(work.Height, Pixels(content.DesiredSize.Height + footer.DesiredSize.Height + 98));
        int x = Math.Clamp(ownerWindow.Position.X + (ownerWindow.Size.Width - width) / 2, work.X, work.X + work.Width - width);
        int y = Math.Clamp(ownerWindow.Position.Y + (ownerWindow.Size.Height - height) / 2, work.Y, work.Y + work.Height - height);
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    internal Task<bool> ShowAsync()
    {
        Activate();
        return result.Task;
    }
}
