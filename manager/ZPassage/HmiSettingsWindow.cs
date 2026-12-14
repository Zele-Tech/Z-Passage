// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace ZPassage;

internal static class HmiSettingsWindow
{
    internal static SettingsEditorWindow? Create(ProfileStore store, Configuration config, PlcProfile profile)
    {
        var session = ProfileEditorSession.TryOpen(profile.Id);
        if (session is null) return null;
        SettingsEditorWindow? editor = null;
        MaintenanceShutdown? maintenance = null;
        try {
            string T(string hr, string en) => UiLanguage.Translate(config.Language, hr, en);
            var controls = HmiSettingsControls.BuildOverride(store, DeviceViewerSettings.LoadOverride(store, profile.Id), T);
            editor = new SettingsEditorWindow(null, 1, T("Postavke HMI-ja", "HMI settings") + " — " + profile.Name,
                T("Spremi", "Save"), T("Odustani", "Cancel"), config.Theme, AppearancePreferences.Load(store), compactProfile: true, rightToLeft: UiLanguage.IsRightToLeft(config.Language), language: config.Language, singleSection: true);
            var current = editor;
            session.Attach(current);
            current.AddSection(T("HMI postavke", "HMI settings"), controls.Panel);
            current.SaveAction = () => {
                if (!store.Load().Profiles.Any(p => p.Id == profile.Id)) throw new UserFacingError(T("PLC je uklonjen.", "PLC was removed."));
                DeviceViewerSettings.SaveOverride(store, profile.Id, controls.Read());
            };
            var handler = new MaintenanceShutdown(WindowNative.GetWindowHandle(current),
                () => current.DispatcherQueue.TryEnqueue(() => current.Close()));
            maintenance = handler;
            current.Closed += (_, _) => { handler.Dispose(); session.Dispose(); };
            return current;
        } catch {
            maintenance?.Dispose(); session.Dispose(); editor?.Close(); throw;
        }
    }
}
