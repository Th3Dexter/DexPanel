using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DexPanel.Companion;

internal static partial class NativeMethods
{
    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>Full path of a process's executable, or null (needs only limited query rights).</summary>
    public static string? ProcessImagePath(uint pid)
    {
        using var handle = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (handle.IsInvalid) return null;
        unsafe
        {
            const int capacity = 1024;
            var buffer = stackalloc char[capacity];
            var size = capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
        }
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool QueryFullProcessImageName(SafeProcessHandle process, int flags, char* buffer, ref int size);

    // ── keyboard input (Stream Deck "keys" and "media" buttons) ──

    private const uint InputKeyboard = 1;
    private const uint KeyEventExtendedKey = 0x1;
    private const uint KeyEventKeyUp = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public nuint ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Union;
    }

    /// <summary>Presses the keys in order, then releases them in reverse (a chord like Win+Shift+S).</summary>
    public static bool SendChord(IReadOnlyList<KeyChord.Key> keys)
    {
        var inputs = new Input[keys.Count * 2];
        for (var i = 0; i < keys.Count; i++)
        {
            inputs[i] = KeyEvent(keys[i], up: false);
            inputs[keys.Count * 2 - 1 - i] = KeyEvent(keys[i], up: true);
        }
        unsafe
        {
            fixed (Input* p = inputs)
                return SendInput((uint)inputs.Length, p, sizeof(Input)) == inputs.Length;
        }
    }

    private static Input KeyEvent(KeyChord.Key key, bool up) => new()
    {
        Type = InputKeyboard,
        Union = new InputUnion
        {
            Keyboard = new KeyboardInput
            {
                Vk = key.Vk,
                Flags = (key.Extended ? KeyEventExtendedKey : 0) | (up ? KeyEventKeyUp : 0),
            },
        },
    };

    [LibraryImport("user32.dll", SetLastError = true)]
    private static unsafe partial uint SendInput(uint count, Input* inputs, int size);

    // ── displays (Stream Deck "display" buttons): what Win+P does ──

    private const uint SdcApply = 0x80;

    /// <summary>Switches like Win+P (external = second screen only, extend, clone, internal); null on success, else the Windows error.</summary>
    public static int? SetDisplayTopology(string mode)
    {
        uint topology = mode switch
        {
            "internal" => 0x1,
            "clone" => 0x2,
            "extend" => 0x4,
            _ => 0x8, // external
        };
        var result = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, SdcApply | topology);
        return result == 0 ? null : result;
    }

    [LibraryImport("user32.dll")]
    private static partial int SetDisplayConfig(uint pathCount, IntPtr paths, uint modeCount, IntPtr modes, uint flags);

    // ── windows that don't respond ("Not responding") ──

    /// <summary>Visible top-level windows that Windows considers hung: (process id, title).</summary>
    public static List<(uint Pid, string Title)> HungWindows()
    {
        var found = new List<(uint, string)>();
        var handle = GCHandle.Alloc(found);
        try
        {
            unsafe { _ = EnumWindows(&OnWindow, GCHandle.ToIntPtr(handle)); }
        }
        finally
        {
            handle.Free();
        }
        return found;
    }

    [UnmanagedCallersOnly]
    private static int OnWindow(nint hwnd, nint state)
    {
        if (!IsWindowVisible(hwnd) || !IsHungAppWindow(hwnd)) return 1;
        var len = GetWindowTextLengthW(hwnd);
        if (len <= 0) return 1;
        string title;
        unsafe
        {
            var buffer = stackalloc char[Math.Min(len, 255) + 1];
            var n = GetWindowTextW(hwnd, buffer, Math.Min(len, 255) + 1);
            title = new string(buffer, 0, n);
        }
        _ = GetWindowThreadProcessId(hwnd, out var pid);
        if (GCHandle.FromIntPtr(state).Target is List<(uint, string)> list) list.Add((pid, title));
        return 1;
    }

    [LibraryImport("user32.dll")]
    private static unsafe partial int EnumWindows(delegate* unmanaged<nint, nint, int> callback, nint state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowTextLengthW(nint hwnd);

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetWindowTextW(nint hwnd, char* text, int max);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hwnd, out uint pid);

    // ── the full-screen app in front (game detection) ──

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct MonitorInfoEx
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        public fixed char Device[32];
    }

    /// <summary>
    /// The window in front, if it covers its whole monitor (full screen or borderless, as games
    /// run): its process id, title and the monitor's refresh rate. Null for the desktop, the
    /// taskbar or a normal window.
    /// </summary>
    public static unsafe (uint Pid, string Title, int? RefreshHz)? FullScreenForeground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || hwnd == GetShellWindow()) return null;
        if (ClassName(hwnd) is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;
        if (!GetWindowRect(hwnd, out var r)) return null;
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        if (!GetMonitorInfoW(MonitorFromWindow(hwnd, 2 /* nearest */), ref info)) return null;
        var m = info.Monitor;
        if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return null;

        _ = GetWindowThreadProcessId(hwnd, out var pid);
        var buffer = stackalloc char[256];
        var title = new string(buffer, 0, GetWindowTextW(hwnd, buffer, 256));

        int? hz = null;
        var dc = CreateDCW(info.Device, null, null, 0);
        if (dc != 0)
        {
            var v = GetDeviceCaps(dc, 116 /* VREFRESH */);
            _ = DeleteDC(dc);
            if (v is > 1 and <= 1000) hz = v; // 0 and 1 mean "hardware default"
        }
        return (pid, title, hz);
    }

    private static string ClassName(nint hwnd)
    {
        unsafe
        {
            var buffer = stackalloc char[64];
            return new string(buffer, 0, GetClassNameW(hwnd, buffer, 64));
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();

    [LibraryImport("user32.dll")]
    private static unsafe partial int GetClassNameW(nint hwnd, char* name, int max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hwnd, out Rect rect);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor, ref MonitorInfoEx info);

    [LibraryImport("gdi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial nint CreateDCW(char* driver, string? device, string? output, nint devMode);

    [LibraryImport("gdi32.dll")]
    private static partial int GetDeviceCaps(nint dc, int index);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint dc);
}
