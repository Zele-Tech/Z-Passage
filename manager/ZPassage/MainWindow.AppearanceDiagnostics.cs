// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ZPassage;

public sealed partial class MainWindow
{
    private async Task VerifySettingsAppearanceAsync(Action<string> log)
    {
        foreach (var (selectedIndex, expected) in new[]
        {
            (2, ElementTheme.Dark), (1, ElementTheme.Light),
            (0, ElementTheme.Default), (2, ElementTheme.Dark)
        })
        {
            var saved = Settings();
            var editor = settingsEditor ?? throw new InvalidOperationException("Settings did not open.");
            var surface = (Grid)editor.Content;
            await NextLayout();
            var selector = Descendants<ComboBox>(surface).Single(c => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c) == T("Tema", "Theme"));

            if (surface.ActualTheme != ChromeRoot.ActualTheme)
                throw new InvalidOperationException("Settings opened with a different theme from Manager.");
            VerifyTextContrast(Descendants<TextBlock>(surface).First(t => t.Text == T("Općenito", "General")), surface.ActualTheme);
            surface.UpdateLayout();
            if (AccentPalette.Load(store) is null)
                Descendants<RadioButton>(surface).First(b => b.Content is Border).IsChecked = true;

            editor.SelectSection(2);
            await NextLayout();
            surface.UpdateLayout();
            var signIn = Descendants<Button>(surface).Single(b =>
                Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(b) == T("Prijavi se s Google računom", "Sign in with Google"));
            var signInLabel = ((StackPanel)signIn.Content).Children.OfType<TextBlock>().Single();
            if (!accessibility.HighContrast)
            {
                VerifyTextContrast(signInLabel, ElementTheme.Light);
                var presenter = (ContentPresenter)VisualTreeHelper.GetParent((StackPanel)signIn.Content);
                foreach (string state in new[] { "Normal", "PointerOver", "Pressed", "Disabled" })
                {
                    if (!VisualStateManager.GoToState(signIn, state, false) ||
                        presenter.Background is not SolidColorBrush background ||
                        background.Color.R < 224 || background.Color.G < 224 || background.Color.B < 224)
                        throw new InvalidOperationException($"Unexpected Google sign-in background in {surface.ActualTheme} ({state}): {presenter.Background}.");
                }
                VisualStateManager.GoToState(signIn, "Normal", false);
            }
            log($"PASS: Google sign-in contrast in {surface.ActualTheme}");
            editor.SelectSection(0);
            await NextLayout();

            var previous = ChromeRoot.ActualTheme;
            selector.SelectedIndex = selectedIndex;
            await NextLayout();
            if (surface.ActualTheme != previous || ChromeRoot.ActualTheme != previous)
                throw new InvalidOperationException("Theme changed before saving.");

            editor.SaveAndClose();
            await saved.WaitAsync(TimeSpan.FromSeconds(10));
            await NextLayout();
            if (settingsEditor is not null || ChromeRoot.RequestedTheme != expected ||
                (expected != ElementTheme.Default && ChromeRoot.ActualTheme != expected))
                throw new InvalidOperationException("Saved theme did not reach the Manager.");
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && AppWindowTitleBar.IsCustomizationSupported())
            {
                var titleTheme = expected switch
                {
                    ElementTheme.Dark => TitleBarTheme.Dark,
                    ElementTheme.Light => TitleBarTheme.Light,
                    _ => TitleBarTheme.UseDefaultAppMode
                };
                if (AppWindow.TitleBar.PreferredTheme != titleTheme)
                    throw new InvalidOperationException("Native title bar theme did not apply.");
            }
            VerifyTextContrast(Heading, ChromeRoot.ActualTheme);
            if (AccentPalette.Load(store) is null)
                throw new InvalidOperationException("Accent from the Settings palette was not saved.");
            log($"PASS: Settings saved {expected}, Manager text contrast verified");
            if (expected != ElementTheme.Default)
                await VerifyTipsLayoutAsync(log);
        }
    }

    private async Task VerifySettingsApplyAsync(Action<string> log)
    {
        var shown = Settings();
        var editor = settingsEditor ?? throw new InvalidOperationException("Settings did not open.");
        var surface = (Grid)editor.Content;
        await NextLayout();
        surface.UpdateLayout();
        var theme = Descendants<ComboBox>(surface).Single(c =>
            Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(c) == T("Tema", "Theme"));
        if (!Descendants<Button>(surface).Any(b => Equals(b.Content, T("Primijeni", "Apply"))))
            throw new InvalidOperationException("Settings Apply is missing.");
        store.Update(c => c with { Theme = "light", RetryLimit = 10 });
        ReloadSyncedConfiguration();
        if (theme.SelectedIndex != 1 || !ReferenceEquals(settingsEditor, editor))
            throw new InvalidOperationException("Incoming settings did not update the open editor.");
        theme.SelectedIndex = 2;
        store.Update(c => c with { Theme = "system", RetryLimit = 20 });
        ReloadSyncedConfiguration();
        if (theme.SelectedIndex != 2)
            throw new InvalidOperationException("Incoming sync overwrote an unsaved theme edit.");
        editor.ApplyChanges();
        if (!ReferenceEquals(settingsEditor, editor) || store.Load() is not { Theme: "dark", RetryLimit: 20 })
            throw new InvalidOperationException("Apply did not save the merged settings in the open editor.");
        await NextLayout();
        if (surface.ActualTheme != ElementTheme.Dark)
            throw new InvalidOperationException("Apply did not update the open editor's theme.");
        theme.SelectedIndex = 1;
        editor.Close();
        await shown;
        if (store.Load().Theme != "dark")
            throw new InvalidOperationException("Closing without saving undid a previous Apply.");
        log("PASS: Incoming sync refreshed Settings, preserved drafts, and Apply saved without closing");
    }

    private async Task VerifySettingsLanguageAsync(Action<string> log)
    {
        var shown = Settings();
        var editor = settingsEditor ?? throw new InvalidOperationException("Settings did not open.");
        var surface = (Grid)editor.Content;
        var originalSize = editor.AppWindow.Size;
        var originalPosition = editor.AppWindow.Position;
        foreach (var (code, label) in new[] { ("en", "Apply"), ("de", "Übernehmen"), ("ar", "تطبيق"), ("hr", "Primijeni") })
        {
            editor.SelectSection(0);
            await NextLayout();
            surface.UpdateLayout();
            var language = Descendants<ComboBox>(surface).Single(c => c.Items.OfType<string>().Contains("Deutsch (German)"));
            language.SelectedItem = UiLanguage.Names[Array.IndexOf(UiLanguage.Codes, code)];
            editor.SelectSection(2);
            editor.ApplyChanges();
            await NextLayout();
            surface.UpdateLayout();
            if (store.Load().Language != code || !ReferenceEquals(settingsEditor, editor) ||
                editor.Title != "Z-Passage — " + T("Postavke", "Settings") ||
                surface.FlowDirection != (UiLanguage.IsRightToLeft(code) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight) ||
                editor.AppWindow.Size.Width != originalSize.Width || editor.AppWindow.Size.Height != originalSize.Height ||
                editor.AppWindow.Position.X != originalPosition.X || editor.AppWindow.Position.Y != originalPosition.Y ||
                !Descendants<Button>(surface).Any(b => Equals(b.Content, label)) ||
                !Descendants<TextBlock>(surface).Any(t => t.Text == T("Google sinkronizacija", "Google sync")))
                throw new InvalidOperationException($"Apply did not localize the open Settings window in {code}.");
        }
        editor.SelectSection(3);
        await NextLayout();
        surface.UpdateLayout();
        if (VersionLabel.Text != DisplayUpdateVersion(InstalledUpdateVersion) ||
            !Descendants<TextBlock>(surface).Any(t => t.Text == $"Z-Passage {VersionLabel.Text} — Zele-Tech"))
            throw new InvalidOperationException("Manager and About show different versions.");
        editor.Close();
        await shown;
        log("PASS: Apply relocalized the same Settings window and Manager and About show the installed version");
    }

    private async Task VerifyHmiLayoutAsync(Action<string> log)
    {
        var generalTask = Settings();
        var general = settingsEditor ?? throw new InvalidOperationException("Global settings did not open.");
        general.SelectSection(1);
        string[] groups = await ReadHmiLayoutAsync(general, hasInheritance: false);
        general.Close();
        await generalTask;

        var editTask = Edit(null);
        var profileEditor = settingsEditor ?? throw new InvalidOperationException("PLC editor did not open.");
        profileEditor.SelectSection(1);
        string[] profileGroups = await ReadHmiLayoutAsync(profileEditor, hasInheritance: true);
        profileEditor.Close();
        await editTask;

        var profile = new PlcProfile { Name = "Smoke HMI", Ip = "127.0.0.1" };
        var hmi = HmiSettingsWindow.Create(store, config, profile)
            ?? throw new InvalidOperationException("Direct HMI settings did not open.");
        var hmiTask = hmi.ShowAsync();
        string[] directGroups = await ReadHmiLayoutAsync(hmi, hasInheritance: true);
        hmi.Close();
        await hmiTask;

        if (!groups.SequenceEqual(profileGroups) || !groups.SequenceEqual(directGroups))
            throw new InvalidOperationException("Global, PLC profile and direct HMI settings layouts differ.");
        log("PASS: Same HMI groups and compact rows in global settings, PLC profile and direct HMI settings");
    }

    private async Task<string[]> ReadHmiLayoutAsync(SettingsEditorWindow editor, bool hasInheritance)
    {
        await NextLayout();
        var root = (FrameworkElement)editor.Content;
        root.UpdateLayout();
        var groups = Descendants<Expander>(root).ToArray();
        if (groups.Length != 5 || !groups[0].IsExpanded)
            throw new InvalidOperationException("HMI settings groups are missing.");
        var expectedIcons = new[] { Symbol.View, Symbol.Pictures, Symbol.Keyboard, Symbol.Permissions, Symbol.Sync };
        for (int i = 0; i < groups.Length; i++)
        {
            if (groups[i].Header is not Grid header ||
                header.Children.OfType<SymbolIcon>().SingleOrDefault()?.Symbol != expectedIcons[i] ||
                header.Children.OfType<Border>().Any())
                throw new InvalidOperationException("An HMI settings heading did not use a native WinUI symbol.");
        }
        string Name(DependencyObject element) => Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(element);
        var inherit = Descendants<ToggleSwitch>(root).FirstOrDefault(x => Name(x) == T("Koristi globalne postavke", "Use global settings"));
        if ((inherit is not null) != hasInheritance)
            throw new InvalidOperationException("Profile inheritance switch was shown in the wrong editor.");
        if (inherit is not null) inherit.IsOn = false;

        var viewOnly = Descendants<ToggleSwitch>(root).Single(x => Name(x) == T("Samo prikaz (bez upravljanja)", "View only (no input)"));
        if (!viewOnly.IsEnabled || viewOnly.ActualHeight <= 0)
            throw new InvalidOperationException("The shared View Only row was not usable.");
        groups[3].IsExpanded = true;
        await NextLayout();
        root.UpdateLayout();
        var protocol = Descendants<CheckBox>(root).First(x => Equals(x.Content, AdvancedViewerPreferences.SupportedSecurity[0]));
        if (VisualTreeHelper.GetParent(protocol) is not Grid layout || layout.ColumnDefinitions.Count < 2)
            throw new InvalidOperationException("Security protocols did not flow into multiple columns.");
        return groups.Select(Name).ToArray();
    }

    private async Task VerifyTipsLayoutAsync(Action<string> log)
    {
        var (window, cards) = CreateTipsWindow();
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cards.Panel.Loaded += (_, _) => loaded.TrySetResult();
        var outcome = window.ShowAsync();
        try
        {
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(8));
            cards.Panel.UpdateLayout();
            var options = cards.Panel.Children.OfType<RadioButton>().ToArray();
            if (window.Title != "Z-Passage — " + T("Napojnice", "Tips") ||
                window.ExtendsContentIntoTitleBar || options.Length != 3 || cards.SelectedIndex != 0)
                throw new InvalidOperationException("Unexpected tips title bar or default selection.");
            var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            var position = window.AppWindow.Position;
            var size = window.AppWindow.Size;
            if (position.X < work.X || position.Y < work.Y ||
                position.X + size.Width > work.X + work.Width || position.Y + size.Height > work.Y + work.Height)
                throw new InvalidOperationException("Tips window extends outside the owner monitor.");
            if (cards.Panel.ActualWidth is <= 0 or > 313 ||
                options.Any(option => option.ActualHeight is <= 0 or > 167) ||
                options.Max(option => option.ActualWidth) - options.Min(option => option.ActualWidth) > 1)
                throw new InvalidOperationException("Tips cards did not fit the window.");
            foreach (var card in options)
                VerifyTextContrast(Descendants<TextBlock>(card).First(), ChromeRoot.ActualTheme);
            options[2].IsChecked = true;
            if (cards.SelectedIndex != 2)
                throw new InvalidOperationException("Tips amount selection did not update.");
            log($"PASS: separate Tips window with native title bar and three cards in {ChromeRoot.ActualTheme}");
        }
        finally
        {
            window.Close();
            if (await outcome) throw new InvalidOperationException("Closing Tips accepted a payment.");
        }
    }

    private async Task VerifySearchGeometryAsync()
    {
        // Exercise the compact branch without changing the test window's saved geometry.
        double previousWidth = HeaderGrid.Width;
        try
        {
            HeaderGrid.Width = 500;
            await NextLayout();
            HeaderGrid.UpdateLayout();
            double initial = HeaderGrid.ActualHeight;
            SetSearchOpen(true, false);
            await NextLayout();
            HeaderGrid.UpdateLayout();
            if (initial <= 0 || Math.Abs(HeaderGrid.ActualHeight - initial) > 0.5)
                throw new InvalidOperationException("Search changed the height of the main header.");
        }
        finally
        {
            HeaderGrid.Width = previousWidth;
            SetSearchOpen(false, false);
        }
    }

    private Task NextLayout()
    {
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => next.SetResult()))
            throw new InvalidOperationException("Window dispatcher unavailable.");
        return next.Task;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var matchBelow in Descendants<T>(child)) yield return matchBelow;
        }
    }

    private void VerifyTextContrast(TextBlock text, ElementTheme theme)
    {
        if (accessibility.HighContrast) return;
        if (text.Foreground is not SolidColorBrush brush)
            throw new InvalidOperationException("Theme did not provide a readable text brush.");
        var color = brush.Color;
        bool lightText = color.R >= 192 && color.G >= 192 && color.B >= 192;
        bool darkText = color.R <= 80 && color.G <= 80 && color.B <= 80;
        if (theme == ElementTheme.Dark ? !lightText : !darkText)
            throw new InvalidOperationException($"Unexpected text color {color} in {theme}.");
    }
}
