// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;
namespace ZPassage;

// All illustrations are native vector paths. No raster assets, web surface or emoji dependency.
internal sealed class DonationCards
{
    public Grid Panel { get; } = new() { ColumnSpacing = 8, MaxWidth = 312, HorizontalAlignment = HorizontalAlignment.Stretch };
    public int SelectedIndex { get; private set; }
    private readonly RadioButton[] options = new RadioButton[3];
    private readonly Border[] cards = new Border[3];
    private readonly Grid[] indicators = new Grid[3];
    private readonly bool dark, highContrast;
    private static readonly string[] Accents = { "49B8F2", "48C99A", "E5BC60" };
    private static readonly string[] LightAccents = { "2479A8", "247E60", "A37B22" };
    private static readonly string[] DarkSelected = { "192A35", "192D26", "30291C" };
    private static readonly string[] LightSelected = { "E8F5FC", "E7F6EE", "FCF2D9" };
    private static SolidColorBrush Brush(string hex) => new(Color.FromArgb(255,
        Convert.ToByte(hex.Substring(0,2),16), Convert.ToByte(hex.Substring(2,2),16), Convert.ToByte(hex.Substring(4,2),16)));
    private SolidColorBrush SystemBrush(Windows.UI.ViewManagement.UIColorType type) => new(new Windows.UI.ViewManagement.UISettings().GetColorValue(type));
    private SolidColorBrush Accent(int i) => highContrast ? SystemBrush(Windows.UI.ViewManagement.UIColorType.Foreground) : Brush((dark ? Accents : LightAccents)[i]);
    private SolidColorBrush CardBackground(int i, bool selected) => highContrast ? SystemBrush(Windows.UI.ViewManagement.UIColorType.Background) : Brush(selected ? (dark ? DarkSelected : LightSelected)[i] : dark ? "202020" : "FFFFFF");

    public DonationCards(string[] labels, int[] amounts, bool dark, bool highContrast)
    {
        this.dark = dark; this.highContrast = highContrast;
        var foreground = highContrast
            ? SystemBrush(Windows.UI.ViewManagement.UIColorType.Foreground)
            : Brush(dark ? "F5F5F5" : "1A1A1A");
        const string template = """
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="RadioButton">
                <ContentPresenter Content="{TemplateBinding Content}" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Stretch" />
            </ControlTemplate>
            """;
        for (int i = 0; i < 3; i++)
        {
            int index = i;
            Panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var stack = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
            stack.Children.Add(VectorIcon(i));
            stack.Children.Add(new TextBlock { Text = labels[i], Foreground = foreground, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
            var amount = amounts[i].ToString(System.Globalization.CultureInfo.InvariantCulture) + " €";
            stack.Children.Add(new TextBlock { Text = amount, Foreground = foreground, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, FlowDirection = FlowDirection.LeftToRight, TextAlignment = TextAlignment.Center });
            var indicator = new Grid { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) };
            indicator.Children.Add(new Ellipse { Width = 14, Height = 14, Fill = Accent(i), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            var check = new FontIcon { Glyph = "\uE73E", FontSize = 9, Foreground = highContrast ? SystemBrush(Windows.UI.ViewManagement.UIColorType.Background) : Brush(dark ? "202020" : "FFFFFF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            indicator.Children.Add(check); indicators[i] = indicator; stack.Children.Add(indicator);
            var card = new Border { CornerRadius = new CornerRadius(10), BorderBrush = Accent(i), BorderThickness = new Thickness(1), Padding = new Thickness(7,12,7,10), Background = CardBackground(i,false), Child = stack };
            cards[i] = card;
            var option = new RadioButton { GroupName = "ZPassageDonationAmount", Content = card, MinWidth = 0, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, UseSystemFocusVisuals = true, Template = (ControlTemplate)XamlReader.Load(template) };
            AutomationProperties.SetName(option, labels[i] + " " + amount);
            option.Checked += (_, _) => Select(index);
            option.PointerEntered += (_, _) => { if (!highContrast && SelectedIndex != index) card.Background = CardBackground(index,true); };
            option.PointerExited += (_, _) => card.Background = CardBackground(index,SelectedIndex == index);
            options[i] = option; Grid.SetColumn(option,i); Panel.Children.Add(option);
        }
        options[0].IsChecked = true;
        Select(0);
    }
    private void Select(int selected)
    {
        SelectedIndex = selected;
        for (int i = 0; i < 3; i++)
        {
            if (cards[i] is null) continue;
            bool active = i == selected;
            cards[i].BorderThickness = new Thickness(active ? 2 : 1);
            // Keep identical geometry when the border width changes.
            cards[i].Padding = active ? new Thickness(6,11,6,9) : new Thickness(7,12,7,10);
            cards[i].Background = CardBackground(i,active);
            indicators[i].Children[1].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }
    }
    private static Viewbox VectorIcon(int i)
    {
        // Static XAML only; never parse user input. Canvas coordinates match the approved 64x64 concept.
        string[] art = {
            """
            <Path Data="M45,23 H52 A9,9 0 0 1 52,41 H44" Stroke="#49B8F2" StrokeThickness="4" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
            <Path Data="M10,19 H46 V40 A13,13 0 0 1 33,53 H23 A13,13 0 0 1 10,40 Z" Fill="#A8DAF5" Stroke="#49B8F2" StrokeThickness="2"/>
            <Ellipse Canvas.Left="10" Canvas.Top="15" Width="36" Height="10" Fill="#9A6346"/>
            <Path Data="M28,36 C19,29 16,39 28,46 C40,39 37,29 28,36" Fill="#398EC2"/>
            <Path Data="M20,13 C15,7 25,6 20,1 M34,13 C29,7 39,6 34,1" Stroke="#B6D8EB" StrokeThickness="2.5" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
            <Path Data="M5,57 H55" Stroke="#49B8F2" StrokeThickness="3" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
            """,
            """
            <Path Data="M7,44 H57 V49 Q57,56 48,56 H16 Q7,56 7,49 Z" Fill="#D99B53" Stroke="#AC713C" StrokeThickness="1.5"/>
            <Path Data="M5,39 Q10,34 16,39 Q21,44 26,39 Q32,34 37,39 Q43,44 48,39 Q54,34 59,39 V46 Q53,51 47,46 Q41,41 36,46 Q30,51 25,46 Q19,41 14,46 Q8,51 5,46 Z" Fill="#48C99A"/>
            <Rectangle Canvas.Left="7" Canvas.Top="33" Width="50" Height="7" RadiusX="3.5" RadiusY="3.5" Fill="#D77761"/>
            <Path Data="M8,29 H56 V35 H39 L30,42 L22,35 H8 Z" Fill="#F5D477"/>
            <Path Data="M6,29 C6,14 17,8 32,8 S58,14 58,29 Z" Fill="#E8B16C" Stroke="#BE874A" StrokeThickness="1.5"/>
            <Ellipse Canvas.Left="17" Canvas.Top="17" Width="5" Height="2" Fill="#FFF0CE"><Ellipse.RenderTransform><RotateTransform Angle="-25" CenterX="2.5" CenterY="1"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="28" Canvas.Top="12" Width="5" Height="2" Fill="#FFF0CE"><Ellipse.RenderTransform><RotateTransform Angle="20" CenterX="2.5" CenterY="1"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="40" Canvas.Top="19" Width="5" Height="2" Fill="#FFF0CE"><Ellipse.RenderTransform><RotateTransform Angle="-35" CenterX="2.5" CenterY="1"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="30" Canvas.Top="22" Width="5" Height="2" Fill="#FFF0CE"><Ellipse.RenderTransform><RotateTransform Angle="30" CenterX="2.5" CenterY="1"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="45" Canvas.Top="13" Width="5" Height="2" Fill="#FFF0CE"><Ellipse.RenderTransform><RotateTransform Angle="20" CenterX="2.5" CenterY="1"/></Ellipse.RenderTransform></Ellipse>
            """,
            """
            <Ellipse Canvas.Left="3" Canvas.Top="3" Width="58" Height="58" Fill="#D49B4C" Stroke="#E5BC60" StrokeThickness="1.5"/>
            <Ellipse Canvas.Left="8" Canvas.Top="8" Width="48" Height="48" Fill="#CD6443"/>
            <Ellipse Canvas.Left="10.5" Canvas.Top="10.5" Width="43" Height="43" Fill="#F4D178"/>
            <Ellipse Canvas.Left="15" Canvas.Top="14" Width="10" Height="10" Fill="#C95742"/><Ellipse Canvas.Left="38" Canvas.Top="15" Width="10" Height="10" Fill="#C95742"/><Ellipse Canvas.Left="27" Canvas.Top="26" Width="10" Height="10" Fill="#C95742"/><Ellipse Canvas.Left="13" Canvas.Top="37" Width="10" Height="10" Fill="#C95742"/><Ellipse Canvas.Left="37" Canvas.Top="38" Width="10" Height="10" Fill="#C95742"/>
            <Ellipse Canvas.Left="18" Canvas.Top="17" Width="2.4" Height="2.4" Fill="#E88F70"/><Ellipse Canvas.Left="41" Canvas.Top="18" Width="2.4" Height="2.4" Fill="#E88F70"/><Ellipse Canvas.Left="30" Canvas.Top="29" Width="2.4" Height="2.4" Fill="#E88F70"/><Ellipse Canvas.Left="16" Canvas.Top="40" Width="2.4" Height="2.4" Fill="#E88F70"/><Ellipse Canvas.Left="40" Canvas.Top="41" Width="2.4" Height="2.4" Fill="#E88F70"/>
            <Ellipse Canvas.Left="28" Canvas.Top="10" Width="5" Height="10" Fill="#409A68"><Ellipse.RenderTransform><RotateTransform Angle="25" CenterX="2.5" CenterY="5"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="46" Canvas.Top="27" Width="5" Height="10" Fill="#409A68"><Ellipse.RenderTransform><RotateTransform Angle="-30" CenterX="2.5" CenterY="5"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="28" Canvas.Top="42" Width="5" Height="10" Fill="#409A68"><Ellipse.RenderTransform><RotateTransform Angle="45" CenterX="2.5" CenterY="5"/></Ellipse.RenderTransform></Ellipse><Ellipse Canvas.Left="12" Canvas.Top="26" Width="5" Height="10" Fill="#409A68"><Ellipse.RenderTransform><RotateTransform Angle="-20" CenterX="2.5" CenterY="5"/></Ellipse.RenderTransform></Ellipse>
            """
        };
        var canvas = (Canvas)XamlReader.Load("<Canvas xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" Width=\"64\" Height=\"64\">" + art[i] + "</Canvas>");
        return new Viewbox { Width = 42, Height = 42, Stretch = Stretch.Uniform, Child = canvas, HorizontalAlignment = HorizontalAlignment.Center };
    }
}
