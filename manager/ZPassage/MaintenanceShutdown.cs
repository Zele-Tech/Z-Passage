// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Runtime.InteropServices;

namespace ZPassage;

// Shutdown and resume notifications; never activation, minimize, restore or geometry.
internal sealed class MaintenanceShutdown : IDisposable
{
    private const uint WmQueryEndSession = 0x0011, WmEndSession = 0x0016;
    private const uint WmPowerBroadcast = 0x0218, PbtApmResumeAutomatic = 0x0012;
    internal event Action? Resumed;
    private static readonly nuint SubclassId = 0x5a46;
    private readonly nint hwnd;
    private readonly Action requestExit;
    private readonly Subclass callback;
    private readonly uint shutdownMessage;
    private bool disposed;

    internal MaintenanceShutdown(nint hwnd, Action requestExit)
    {
        this.hwnd = hwnd; this.requestExit = requestExit;
        shutdownMessage = RegisterWindowMessage("ZeleTech.ZPassage.MaintenanceClose.v1");
        callback = WndProc;
        if (shutdownMessage == 0 || !SetWindowSubclass(hwnd, callback, SubclassId, 0))
            throw new InvalidOperationException("Unable to register application shutdown handler.");
    }
    private nint WndProc(nint h, uint message, nuint wp, nint lp, nuint id, nuint data)
    {
        if (!disposed) {
            // Only the automatic resume broadcast; the subsequent user-resume message is redundant.
            // Forward all power messages to Windows/WinUI and never bring the window to the foreground.
            if (message == WmPowerBroadcast && wp == PbtApmResumeAutomatic)
            {
                try { Resumed?.Invoke(); }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine("Update resume: " + ex.GetType().Name); }
            }
            // QUERY is not permission to close: another application may cancel shutdown.
            if (message == WmQueryEndSession) return 1;
            if (message == shutdownMessage || (message == WmEndSession && wp != 0)) {
                requestExit();
                return 0;
            }
        }
        return DefSubclassProc(h, message, wp, lp);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        RemoveWindowSubclass(hwnd, callback, SubclassId);
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate nint Subclass(nint h, uint message, nuint wp, nint lp, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint h, Subclass callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint h, Subclass callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint h, uint message, nuint wp, nint lp);
    [DllImport("user32.dll", EntryPoint="RegisterWindowMessageW", CharSet=CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
}
