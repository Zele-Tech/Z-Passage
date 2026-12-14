// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ZPassage;

// XAML owns the default configuration and updates its input-active state.
// Give the material controller a separate configuration: only the visual
// input-active policy is overridden. Real window activation remains untouched.
public sealed class PersistentMaterialBackdrop : SystemBackdrop
{
    private readonly string mode;
    private ISystemBackdropControllerWithTargets? controller;
    private SystemBackdropConfiguration? visualConfig;
    private SystemBackdropConfiguration? defaultConfig;
    internal PersistentMaterialBackdrop(string mode) => this.mode = mode;

    internal static bool Supports(string mode) => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && (mode switch
    {
        "mica" or "mica-alt" => MicaController.IsSupported(),
        "acrylic" => DesktopAcrylicController.IsSupported(),
        _ => false
    });

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        if (controller is not null) throw new InvalidOperationException("Material is already attached.");
        controller = mode == "acrylic"
            ? new DesktopAcrylicController()
            : new MicaController { Kind = mode == "mica-alt" ? MicaKind.BaseAlt : MicaKind.Base };
        visualConfig = new SystemBackdropConfiguration();
        defaultConfig = GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot);
        SyncConfiguration(xamlRoot);
        try
        {
            controller.SetSystemBackdropConfiguration(visualConfig);
            controller.AddSystemBackdropTarget(connectedTarget);
        }
        catch
        {
            ((IDisposable)controller).Dispose();
            controller = null;
            visualConfig = null;
            defaultConfig = null;
            throw;
        }
    }

    private void SyncConfiguration(XamlRoot root)
    {
        if (visualConfig is null || defaultConfig is not {} defaults) return;
        visualConfig.Theme = (root.Content as FrameworkElement)?.ActualTheme switch
        {
            ElementTheme.Dark => SystemBackdropTheme.Dark,
            ElementTheme.Light => SystemBackdropTheme.Light,
            _ => defaults.Theme
        };
        visualConfig.HighContrastBackgroundColor = defaults.HighContrastBackgroundColor;
        visualConfig.IsHighContrast = defaults.IsHighContrast;
        visualConfig.IsInputActive = true;
    }

    internal void ApplyTheme(ElementTheme theme)
    {
        if (visualConfig is not null)
            visualConfig.Theme = theme == ElementTheme.Dark ? SystemBackdropTheme.Dark : SystemBackdropTheme.Light;
    }

    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        // A queued notification may arrive after WinUI has detached this target.
        // Read the configuration captured at connection without looking the target up again.
        SyncConfiguration(xamlRoot);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        var previous = controller;
        controller = null;
        visualConfig = null;
        defaultConfig = null;
        try
        {
            if (previous is not null)
            {
                try { previous.RemoveSystemBackdropTarget(disconnectedTarget); }
                finally { ((IDisposable)previous).Dispose(); }
            }
        }
        finally { base.OnTargetDisconnected(disconnectedTarget); }
    }

    // Called by the Windows GUI smoke test, not a screenshot/visual assertion.
    internal bool HasPersistentVisualConfiguration => controller is not null && visualConfig?.IsInputActive == true;
}
