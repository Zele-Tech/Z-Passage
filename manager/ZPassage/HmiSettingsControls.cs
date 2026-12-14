// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ZPassage;

// One set of HMI controls for global defaults, PLC profile editing and direct HMI settings.
internal static class HmiSettingsControls
{
    internal static (StackPanel Panel, Func<DeviceViewerSettings?> Read) BuildOverride(ProfileStore store, DeviceViewerSettings? savedOverride, Func<string, string, string> T)
    {
        var inherit = SettingsLayout.Switch(T("Koristi globalne postavke", "Use global settings"), savedOverride is null);
        var resetViewer = new Button { Content = T("Vrati na zadano", "Reset to defaults") };
        var viewerHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        var viewerEditor = BuildViewerEditor(savedOverride ?? DeviceViewerSettings.Global(store), T);
        void ShowViewerEditor() {
            viewerHost.Content = viewerEditor.Panel;
            viewerHost.IsEnabled = !inherit.IsOn;
        }
        ShowViewerEditor();
        inherit.Toggled += (_, _) => {
            if (inherit.IsOn)
                viewerEditor = BuildViewerEditor(DeviceViewerSettings.Global(store), T);
            ShowViewerEditor();
        };
        resetViewer.Click += (_, _) => {
            if (inherit.IsOn) {
                viewerEditor = BuildViewerEditor(DeviceViewerSettings.Global(store), T);
                ShowViewerEditor();
            } else inherit.IsOn = true;
        };
        var viewerPanel = new StackPanel { Spacing = 4 };
        viewerPanel.Children.Add(SettingsLayout.Row(inherit));
        viewerPanel.Children.Add(resetViewer);
        viewerPanel.Children.Add(viewerHost);
        return (viewerPanel, () => inherit.IsOn ? null : viewerEditor.Read());
    }
    internal static (StackPanel Panel, Func<DeviceViewerSettings> Read, Action<Configuration, Configuration> RefreshRetry) BuildViewerEditor(DeviceViewerSettings initial, Func<string, string, string> T)
    {
        var panel = new StackPanel { Spacing = 12 };
        var viewer = initial.Viewer;
        var cursorModes = new[] { "system", "dot", "remote" };
        var cursor = new ComboBox { Header = T("Pokazivač miša", "Mouse cursor"), ItemsSource = new[] { T("Windows pokazivač", "System cursor"), T("Točka", "Dot cursor"), T("Pokazivač PLC-a", "Remote cursor") }, SelectedIndex = Array.IndexOf(cursorModes, viewer.Cursor), HorizontalAlignment = HorizontalAlignment.Stretch };
        var viewOnly = SettingsLayout.Switch(T("Samo prikaz (bez upravljanja)", "View only (no input)"), viewer.ViewOnly);
        var autoQuality = SettingsLayout.Switch(T("Automatska kvaliteta prikaza", "Automatic display quality"), viewer.AutoQuality);
        var acceptClipboard = SettingsLayout.Switch(T("Primaj međuspremnik", "Receive clipboard"), viewer.AcceptClipboard);
        var sendClipboard = SettingsLayout.Switch(T("Šalji međuspremnik", "Send clipboard"), viewer.SendClipboard);
        var advanced = initial.Advanced;
        var scaling = new ComboBox { Header = T("Skaliranje HMI-ja", "HMI scaling"), ItemsSource = new[] { T("Prilagodi prozoru (proporcionalno)", "Fit to window (keep aspect ratio)"), T("Izvorna veličina (100 %)", "Original size (100%)") }, SelectedIndex = advanced.FitWindow ? 0 : 1, HorizontalAlignment = HorizontalAlignment.Stretch };
        var maximize = SettingsLayout.Switch(T("Otvori u maksimiziranom Windows prozoru", "Open in a maximized Windows window"), advanced.StartMaximized);
        var display = new StackPanel { Spacing = 4 };
        display.Children.Add(SettingsLayout.Row(scaling));
        display.Children.Add(SettingsLayout.Row(viewOnly));
        display.Children.Add(SettingsLayout.Row(maximize));
        display.Children.Add(new TextBlock { Text = T("Zadržava naslovnu traku i Windows programsku traku.", "Keeps the title bar and Windows taskbar."), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
        panel.Children.Add(Group(T("Veličina i skaliranje prikaza", "Window size and scaling"), Symbol.View, display, expanded: true));
        var picture = new StackPanel { Spacing = 4 };
        var enc = new ComboBox { Header = T("Kodiranje slike", "Image encoding"), ItemsSource = AdvancedViewerPreferences.Encodings, SelectedIndex = Array.IndexOf(AdvancedViewerPreferences.Encodings, advanced.Encoding), HorizontalAlignment = HorizontalAlignment.Stretch };
        var colors = new ComboBox { Header = T("Dubina boje", "Color level"), ItemsSource = new[] { "8 (3 bit)", "64 (6 bit)", "256 (8 bit)", T("Puna boja", "Full color") }, SelectedIndex = advanced.ColorLevel, HorizontalAlignment = HorizontalAlignment.Stretch };
        var jpeg = SettingsLayout.Switch(T("Dopusti JPEG kompresiju", "Allow JPEG compression"), advanced.AllowJpeg);
        var jpegQuality = new ComboBox { Header = T("JPEG kvaliteta (0–9)", "JPEG quality (0–9)"), ItemsSource = Enumerable.Range(0,10).ToArray(), SelectedIndex = advanced.JpegQuality, HorizontalAlignment = HorizontalAlignment.Stretch };
        var customCompression = SettingsLayout.Switch(T("Ručna razina kompresije", "Custom compression level"), advanced.CustomCompression);
        var compression = new ComboBox { Header = T("Kompresija (0–9)", "Compression (0–9)"), ItemsSource = Enumerable.Range(0,10).ToArray(), SelectedIndex = advanced.Compression, HorizontalAlignment = HorizontalAlignment.Stretch };
        void UpdatePictureOptions() { enc.IsEnabled = colors.IsEnabled = !autoQuality.IsOn; jpegQuality.IsEnabled = jpeg.IsOn && !autoQuality.IsOn; compression.IsEnabled = customCompression.IsOn; }
        autoQuality.Toggled += (_, _) => UpdatePictureOptions();
        jpeg.Toggled += (_, _) => UpdatePictureOptions();
        customCompression.Toggled += (_, _) => UpdatePictureOptions(); UpdatePictureOptions();
        picture.Children.Add(SettingsLayout.Row(autoQuality));
        picture.Children.Add(new TextBlock { Text = T("Automatski odabire kodiranje, dubinu boje i JPEG kvalitetu.", "Automatically chooses encoding, color depth and JPEG quality."), TextWrapping = TextWrapping.Wrap, Opacity = 0.75 });
        picture.Children.Add(SettingsLayout.Row(enc));
        picture.Children.Add(SettingsLayout.Row(colors));
        picture.Children.Add(SettingsLayout.Row(jpeg));
        picture.Children.Add(SettingsLayout.Row(jpegQuality));
        picture.Children.Add(SettingsLayout.Row(customCompression));
        picture.Children.Add(SettingsLayout.Row(compression));
        panel.Children.Add(Group(T("Slika i kompresija", "Image and compression"), Symbol.Pictures, picture));
        var inputPanel = new StackPanel { Spacing = 4 };
        var shared = SettingsLayout.Switch(T("Dijeli vezu s drugim klijentima", "Share connection with other viewers"), advanced.Shared);
        var middle = SettingsLayout.Switch(T("Emuliraj srednju tipku miša", "Emulate middle mouse button"), advanced.EmulateMiddleButton);
        var systemKeys = SettingsLayout.Switch(T("Šalji sistemske tipke u fullscreenu", "Pass system keys in fullscreen"), advanced.FullscreenSystemKeys);
        var intervalMs = new NumberBox { Header = T("Interval miša (ms)", "Pointer interval (ms)"), Minimum = 0, Maximum = 1000, Value = advanced.PointerInterval, SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact };
        inputPanel.Children.Add(SettingsLayout.Row(cursor));
        inputPanel.Children.Add(SettingsLayout.Row(acceptClipboard));
        inputPanel.Children.Add(SettingsLayout.Row(sendClipboard));
        inputPanel.Children.Add(SettingsLayout.Row(shared));
        inputPanel.Children.Add(SettingsLayout.Row(middle));
        inputPanel.Children.Add(SettingsLayout.Row(systemKeys));
        var pointerLabel = (string)intervalMs.Header;
        intervalMs.Header = null;
        inputPanel.Children.Add(SettingsLayout.Row(pointerLabel, intervalMs));
        inputPanel.Children.Add(new TextBlock { Text = T("Modifikatori VNC kratica", "VNC shortcut modifiers") });
        var modifierChecks = AdvancedViewerPreferences.Modifiers.Select(x => new CheckBox { Content = x, IsChecked = advanced.ShortcutModifiers.Split(',').Contains(x) }).ToArray();
        foreach (var check in modifierChecks) inputPanel.Children.Add(check);
        panel.Children.Add(Group(T("Miš, tipkovnica i veza", "Mouse, keyboard and connection"), Symbol.Keyboard, inputPanel));
        var securityPanel = new StackPanel { Spacing = 4 };
        var customSecurity = SettingsLayout.Switch(T("Ručno odaberi sigurnosne protokole", "Choose security protocols manually"), advanced.SecurityTypes.Length != 0);
        securityPanel.Children.Add(SettingsLayout.Row(customSecurity));
        var secChecks = AdvancedViewerPreferences.SupportedSecurity.Select(x => new CheckBox { Content = x, IsChecked = advanced.SecurityTypes.Length == 0 || advanced.SecurityTypes.Split(',').Contains(x), IsEnabled = customSecurity.IsOn }).ToArray();
        var protocols = new Grid { ColumnSpacing = 8 };
        void ArrangeProtocols(double width)
        {
            int columns = Math.Clamp((int)(width / 126), 1, 4);
            if (protocols.ColumnDefinitions.Count == columns) return;
            protocols.ColumnDefinitions.Clear();
            protocols.RowDefinitions.Clear();
            for (int column = 0; column < columns; column++)
                protocols.ColumnDefinitions.Add(new ColumnDefinition());
            for (int row = 0; row < (secChecks.Length + columns - 1) / columns; row++)
                protocols.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < secChecks.Length; i++)
            {
                Grid.SetRow(secChecks[i], i / columns);
                Grid.SetColumn(secChecks[i], i % columns);
            }
        }
        foreach (var check in secChecks)
        {
            check.MinWidth = 0;
            protocols.Children.Add(check);
        }
        ArrangeProtocols(0);
        protocols.SizeChanged += (_, args) => ArrangeProtocols(args.NewSize.Width);
        securityPanel.Children.Add(protocols);
        void UpdateSecurity() { foreach (var check in secChecks) check.IsEnabled = customSecurity.IsOn; }
        customSecurity.Toggled += (_, _) => UpdateSecurity();
        var ca = new TextBox { Text = advanced.X509CA, MaxLength = 4096 };
        var crl = new TextBox { Text = advanced.X509CRL, MaxLength = 4096 };
        securityPanel.Children.Add(SettingsLayout.Row("X.509 CA (PEM)", ca));
        securityPanel.Children.Add(SettingsLayout.Row("X.509 CRL (PEM)", crl));
        panel.Children.Add(Group(T("Sigurnost veze", "Connection security"), Symbol.Permissions, securityPanel));
        var retryEnabled = SettingsLayout.Switch(T("Automatsko ponovno povezivanje", "Automatic reconnection"), initial.AutoReconnect);
        int[] retrySeconds = { 2, 5, 10 }, retryLimits = { 5, 10, 20, 0 };
        var interval = new ComboBox { Header = T("Vrijeme između pokušaja (s)", "Time between attempts (s)"), ItemsSource = retrySeconds, SelectedIndex = Array.IndexOf(retrySeconds, initial.RetrySeconds), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = initial.AutoReconnect };
        var limit = new ComboBox { Header = T("Maksimalan broj pokušaja", "Maximum attempts"), ItemsSource = new[] { "5", "10", "20", T("Neograničeno", "Unlimited") }, SelectedIndex = Array.IndexOf(retryLimits, initial.RetryLimit), HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = initial.AutoReconnect };
        void UpdateRetryControls() { interval.IsEnabled = limit.IsEnabled = retryEnabled.IsOn; }
        retryEnabled.Toggled += (_, _) => UpdateRetryControls();
        var connection = new StackPanel { Spacing = 4 };
        connection.Children.Add(SettingsLayout.Row(retryEnabled));
        connection.Children.Add(SettingsLayout.Row(interval));
        connection.Children.Add(SettingsLayout.Row(limit));
        panel.Children.Add(Group(T("Veza", "Connection"), Symbol.Sync, connection));
        panel.Children.Add(new TextBlock { Text = T("F8: prikaži ili sakrij HMI alatnu traku", "F8: show or hide HMI toolbar"), TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
        panel.Children.Add(new TextBlock { Text = T("Sigurnosni protokoli, dijeljenje veze i početna veličina vrijede pri ponovnom otvaranju HMI-ja. Ostale postavke primjenjuju se odmah.", "Security protocols, sharing and initial window size require reopening the HMI. Other supported settings apply immediately."), TextWrapping = TextWrapping.Wrap, Opacity = 0.7 });
        DeviceViewerSettings Read()
        {
            var advancedNew = new AdvancedViewerPreferences {
                FitWindow = scaling.SelectedIndex != 1, StartMaximized = maximize.IsOn, Encoding = AdvancedViewerPreferences.Encodings[Math.Max(0, enc.SelectedIndex)], ColorLevel = Math.Max(0, colors.SelectedIndex),
                AllowJpeg = jpeg.IsOn, JpegQuality = Math.Max(0, jpegQuality.SelectedIndex), CustomCompression = customCompression.IsOn, Compression = Math.Max(0, compression.SelectedIndex),
                Shared = shared.IsOn, EmulateMiddleButton = middle.IsOn, FullscreenSystemKeys = systemKeys.IsOn, PointerInterval = double.IsNaN(intervalMs.Value) ? 17 : (int)intervalMs.Value,
                SecurityTypes = customSecurity.IsOn ? string.Join(",", secChecks.Where(x => x.IsChecked == true).Select(x => (string)x.Content)) : "",
                X509CA = ca.Text.Trim(), X509CRL = crl.Text.Trim(), ShortcutModifiers = string.Join(",", modifierChecks.Where(x => x.IsChecked == true).Select(x => (string)x.Content))
            };
            if (customSecurity.IsOn && advancedNew.SecurityTypes.Length == 0) throw new UserFacingError(T("Odaberi najmanje jedan sigurnosni protokol.", "Select at least one security protocol."));
            if (advancedNew.ShortcutModifiers.Length == 0) throw new UserFacingError(T("Odaberi najmanje jedan modifikator kratice.", "Select at least one shortcut modifier."));
            advancedNew.Validate();
            var result = new DeviceViewerSettings {
                Viewer = new ViewerPreferences { Cursor = cursorModes[Math.Max(0, cursor.SelectedIndex)], ViewOnly = viewOnly.IsOn, AutoQuality = autoQuality.IsOn, AcceptClipboard = acceptClipboard.IsOn, SendClipboard = sendClipboard.IsOn },
                Advanced = advancedNew, AutoReconnect = retryEnabled.IsOn,
                RetrySeconds = retrySeconds[Math.Max(0, interval.SelectedIndex)], RetryLimit = retryLimits[Math.Max(0, limit.SelectedIndex)]
            };
            result.Validate(); return result;
        }
        void RefreshRetry(Configuration before, Configuration after)
        {
            if (retryEnabled.IsOn == before.AutoReconnect) retryEnabled.IsOn = after.AutoReconnect;
            if (interval.SelectedIndex == Array.IndexOf(retrySeconds, before.RetrySeconds))
                interval.SelectedIndex = Array.IndexOf(retrySeconds, after.RetrySeconds);
            if (limit.SelectedIndex == Array.IndexOf(retryLimits, before.RetryLimit))
                limit.SelectedIndex = Array.IndexOf(retryLimits, after.RetryLimit);
            UpdateRetryControls();
        }
        return (panel, Read, RefreshRetry);
    }

    private static Expander Group(string title, Symbol symbol, StackPanel content, bool expanded = false)
    {
        var section = new Expander {
            Header = SettingsLayout.Heading(title, symbol), Content = content,
            IsExpanded = expanded, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(section, title);
        return section;
    }
}
