// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Runtime.InteropServices;

namespace ZPassage;

// Normal taskbar minimize, restore, maximize, Snap and position belong to Windows.
// This class is called only by explicit tray hide/show and secondary launch activation.
// It never intercepts a window message or writes the window's position or size.
internal sealed class ManagerWindowActivation
{
    private const int SwHide = 0, SwShow = 5, SwRestore = 9;
    private readonly nint hwnd;
    private readonly string tracePath;
    public bool TraceEnabled { get; } = Environment.GetEnvironmentVariable("Z_PASSAGE_TRACE_WINDOW") == "1";

    public ManagerWindowActivation(nint hwnd, string root)
    {
        this.hwnd = hwnd;
        tracePath = Path.Combine(root, "diagnostics", $"manager-window-{Environment.ProcessId}.log");
    }
    public void Hide()
    {
        Trace("Explicit tray hide: before");
        if (IsWindowVisible(hwnd)) ShowWindow(hwnd, SwHide);
        Trace("Explicit tray hide: after");
    }
    public void Show()
    {
        Trace("Explicit activation: before");
        // A visible normal/maximized window is only brought to the foreground.
        if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);
        else if (!IsWindowVisible(hwnd)) ShowWindow(hwnd, SwShow);
        SetForegroundWindow(hwnd);
        Trace("Explicit activation: after");
    }
    // Optional, read-only diagnostic. No PLC addresses, credentials or settings contents.
    public void Trace(string reason)
    {
        if (!TraceEnabled) return;
        try {
            var p = new Placement { Length = (uint)Marshal.SizeOf<Placement>() };
            bool ok = GetWindowPlacement(hwnd, ref p);
            bool rectOk = GetWindowRect(hwnd, out var rect);
            Directory.CreateDirectory(Path.GetDirectoryName(tracePath)!);
            File.AppendAllText(tracePath, $"{DateTime.UtcNow:O} pid={Environment.ProcessId} hwnd={hwnd} {reason} visible={IsWindowVisible(hwnd)} iconic={IsIconic(hwnd)} maximized={IsZoomed(hwnd)} placementOk={ok} showCmd={p.ShowCmd} flags={p.Flags} normal=({p.Normal.Left},{p.Normal.Top},{p.Normal.Right},{p.Normal.Bottom}) rectOk={rectOk} actual=({rect.Left},{rect.Top},{rect.Right},{rect.Bottom})\n");
        } catch { /* Observation must not affect window behavior. */ }
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Placement {
        public uint Length, Flags; public int ShowCmd; public Point Min, Max; public Rect Normal;
    }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint h, ref Placement p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint h);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
}
