// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace ZPassage;

// A named object is a lifetime lease, not a thread-owned mutex. It disappears even on process failure.
// The property identifies an existing editor by profile ID, never its non-unique display name.
internal sealed class ProfileEditorSession : IDisposable
{
    private readonly Mutex lease;
    private readonly string property;
    private nint hwnd;
    private ProfileEditorSession(Mutex lease, string property) { this.lease = lease; this.property = property; }
    internal static ProfileEditorSession? TryOpen(string id)
    {
        if (id.Length != 32 || id.Any(c => !(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')))
            throw new InvalidDataException("Invalid PLC profile ID.");
        string property = "ZeleTech.ZPassage.ProfileEditor.v1." + id;
        var lease = new Mutex(false, @"Local\" + property, out bool created);
        if (created) return new ProfileEditorSession(lease, property);
        lease.Dispose();
        EnumWindows((h, _) => {
            if (GetPropW(h, property) == 0) return true;
            if (IsIconic(h)) ShowWindowAsync(h, 9); // explicit duplicate editor activation only
            if (!SetForegroundWindow(h)) FlashWindow(h, true);
            return false;
        }, 0);
        return null;
    }
    internal void Attach(Window window)
    {
        hwnd = WindowNative.GetWindowHandle(window);
        // The editor still works if property registration is unavailable. The lease still prevents duplicate edits.
        SetPropW(hwnd, property, 1);
    }
    public void Dispose()
    {
        if (hwnd != 0) { RemovePropW(hwnd, property); hwnd = 0; }
        lease.Dispose();
    }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate bool EnumProc(nint h, nint data);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint data);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern bool SetPropW(nint h, string name, nint value);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern nint GetPropW(nint h, string name);
    [DllImport("user32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)] private static extern nint RemovePropW(nint h, string name);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint h, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern bool FlashWindow(nint h, bool invert);
}
