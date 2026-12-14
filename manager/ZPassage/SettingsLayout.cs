// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ZPassage;

internal static class SettingsLayout
{
    internal static Grid Row(string label, Control control)
    {
        const double minimumTwoColumnWidth = 355;
        bool isSwitch = control is ToggleSwitch;
        var row = new Grid { ColumnSpacing = 12, RowSpacing = 4, MinHeight = 40 };
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var valueColumn = new ColumnDefinition();
        row.ColumnDefinitions.Add(valueColumn);
        var title = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(control, label);
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(title);
        row.Children.Add(control);
        void Arrange(double width)
        {
            bool inline = isSwitch || width >= minimumTwoColumnWidth;
            valueColumn.Width = !inline ? new GridLength(0) : isSwitch ? GridLength.Auto : new GridLength(188);
            Grid.SetColumn(control, inline ? 1 : 0);
            Grid.SetRow(control, inline ? 0 : 1);
        }
        Arrange(0);
        if (!isSwitch) row.SizeChanged += (_, args) => Arrange(args.NewSize.Width);
        return row;
    }

    internal static Grid Row(ComboBox control)
    {
        var label = (string)control.Header;
        control.Header = null;
        return Row(label, control);
    }

    internal static Grid Row(ToggleSwitch control)
    {
        var label = (string)control.Header;
        control.Header = null;
        return Row(label, control);
    }

    internal static ToggleSwitch Switch(string label, bool isOn) => new()
    {
        Header = label, IsOn = isOn, MinWidth = 0, OnContent = null, OffContent = null
    };

    internal static FrameworkElement Heading(string label, Symbol? symbol = null)
    {
        var title = new TextBlock {
            Text = label, FontSize = 16, TextWrapping = TextWrapping.Wrap,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
        };
        if (symbol is null) return title;
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = new SymbolIcon(symbol.Value) { Width = 20, VerticalAlignment = VerticalAlignment.Center };
        icon.SetBinding(IconElement.ForegroundProperty, new Binding
        {
            Source = title,
            Path = new PropertyPath(nameof(TextBlock.Foreground))
        });
        header.Children.Add(icon);
        Grid.SetColumn(title, 1);
        header.Children.Add(title);
        return header;
    }
}
