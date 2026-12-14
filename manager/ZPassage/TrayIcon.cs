// SPDX-License-Identifier: MIT OR GPL-2.0-or-later
// Original Z-Passage contribution, Zele-Tech (2026).
using System.Runtime.InteropServices;
namespace ZPassage;
// Native shell notification icon. No browser, WinForms or secondary message loop.
internal sealed class TrayIcon : IDisposable
{
    private const uint NifMessage = 1, NifIcon = 2, NifTip = 4;
    private readonly uint callbackMessage;
    private readonly nint hwnd;
    private readonly Func<Configuration> load;
    private readonly Action<PlcProfile> open;
    private readonly Action exit;
    private readonly ManagerWindowActivation activation;
    private readonly Subclass callback;
    private readonly uint taskbarCreated;
    private bool disposed;
    private readonly nint customIcon;
    public bool IsAvailable { get; private set; }
    public TrayIcon(nint hwnd, Func<Configuration> load, Action<PlcProfile> open, Action exit, ManagerWindowActivation activation)
    {
        this.hwnd = hwnd; this.load = load; this.open = open; this.exit = exit; this.activation = activation;
        // Register an application-specific message rather than sharing WinUI's WM_APP range.
        callbackMessage = RegisterWindowMessage("ZeleTech.ZPassage.TrayCallback.v1");
        if (callbackMessage == 0) throw new InvalidOperationException("Cannot register notification icon message.");
        callback = WndProc; taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        if (!SetWindowSubclass(hwnd, callback, 1, 0)) throw new InvalidOperationException("Cannot install notification icon handler.");
        try {
            customIcon = LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Assets", "Z-Passage.ico"), 1, 0, 0, 0x10 | 0x40);
            Add();
        } catch { RemoveWindowSubclass(hwnd, callback, 1); if (customIcon != 0) DestroyIcon(customIcon); throw; }
    }
    private NotifyData Data() => new() { Size = (uint)Marshal.SizeOf<NotifyData>(), Hwnd = hwnd, Id = 1,
        Flags = NifMessage | NifIcon | NifTip, Callback = callbackMessage,
        Icon = customIcon != 0 ? customIcon : LoadIcon(0, (nint)32512), Tip = "Z-Passage", Info = "", InfoTitle = "" };
    private void Add() { var data = Data(); IsAvailable = ShellNotify(0, ref data); }
    public void Hide() { if (IsAvailable) activation.Hide(); }
    public void Show() { activation.Trace("Tray show requested"); activation.Show(); }
    private nint WndProc(nint h, uint message, nuint wp, nint lp, nuint id, nuint data)
    {
        try {
            if (message == taskbarCreated && taskbarCreated != 0) { Add(); if (!IsAvailable) Show(); }
            else if (message == callbackMessage && !disposed) {
                switch ((uint)((long)lp & 0xffff)) {
                    case 0x202: Show(); break;
                    case 0x205: case 0x7b: Menu(); break;
                }
                return 0;
            }
        } catch (Exception e) { activation.Trace("Tray callback failed: " + e.GetType().Name); } // Never activate on an unrelated callback failure.
        return DefSubclassProc(h, message, wp, lp);
    }
    private void Menu()
    {
        var c = load();
        string T(string hr, string en) => UiLanguage.Translate(c.Language, hr, en);
        nint menu = CreatePopupMenu(); if (menu == 0) return;
        var profiles = c.Profiles.Take(40).ToArray(); uint command;
        try {
            AppendMenu(menu, 0, 1, T("Otvori upravitelj", "Open manager"));
            AppendMenu(menu, 0x800, 0, null);
            for (int i = 0; i < profiles.Length; i++) AppendMenu(menu, 0, (nuint)(100+i), profiles[i].Name.Replace("&", "&&"));
            if (c.Profiles.Count > profiles.Length) AppendMenu(menu, 0, 3, T("Svi PLC-ovi…", "All PLCs…"));
            AppendMenu(menu, 0x800, 0, null);
            AppendMenu(menu, 0, 2, T("Zatvori upravitelj", "Exit manager"));
            if (!GetCursorPos(out var point)) return;
            SetForegroundWindow(hwnd);
            command = TrackPopupMenu(menu, 0x100 | 0x2, point.X, point.Y, 0, hwnd, 0);
            PostMessage(hwnd, 0, 0, 0);
        } finally { DestroyMenu(menu); }
        if (command is 1 or 3) Show();
        else if (command == 2) exit();
        else if (command >= 100 && command - 100 < profiles.Length) open(profiles[(int)command-100]);
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        var data = Data(); ShellNotify(2, ref data); IsAvailable = false;
        RemoveWindowSubclass(hwnd, callback, 1);
        if (customIcon != 0) DestroyIcon(customIcon);
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyData {
        public uint Size; public nint Hwnd; public uint Id, Flags, Callback; public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst=64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public nint BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X,Y; }
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate nint Subclass(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint h, Subclass callback, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint h, Subclass callback, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint h, uint msg, nuint wp, nint lp);
    [DllImport("shell32.dll", EntryPoint="Shell_NotifyIconW", CharSet=CharSet.Unicode)] private static extern bool ShellNotify(uint msg, ref NotifyData data);
    [DllImport("user32.dll", EntryPoint="RegisterWindowMessageW", CharSet=CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint="LoadImageW", CharSet=CharSet.Unicode)] private static extern nint LoadImage(nint instance, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", EntryPoint="LoadIconW")] private static extern nint LoadIcon(nint instance, nint name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint h);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint="AppendMenuW", CharSet=CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll", EntryPoint="PostMessageW")] private static extern bool PostMessage(nint h, uint msg, nuint wp, nint lp);
}
