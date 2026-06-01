using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WinClicker;

internal sealed class GlobalInputMonitor : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    private const int LLKHF_INJECTED = 0x10;
    private const int LLMHF_INJECTED = 0x00000001;

    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private bool _disposed;

    public GlobalInputMonitor()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public event EventHandler<InputMonitorEvent>? InputReceived;

    public void Start()
    {
        if (_keyboardHook != IntPtr.Zero && _mouseHook != IntPtr.Zero)
        {
            return;
        }

        using var process = Process.GetCurrentProcess();
        using var module = process.MainModule;
        var moduleHandle = module is null ? IntPtr.Zero : GetModuleHandle(module.ModuleName);

        _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "键盘监听启动失败。");
        }

        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            Stop();
            throw new Win32Exception(error, "鼠标监听启动失败。");
        }
    }

    public void Stop()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
    }

    private IntPtr KeyboardHookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var message = wParam.ToInt32();
            if (message is WM_KEYDOWN or WM_KEYUP or WM_SYSKEYDOWN or WM_SYSKEYUP)
            {
                var data = Marshal.PtrToStructure<KeyboardHookData>(lParam);
                var key = (Keys)data.VirtualKey;
                var isUp = message is WM_KEYUP or WM_SYSKEYUP;
                var injected = (data.Flags & LLKHF_INJECTED) != 0;
                var action = isUp ? "抬起" : "按下";
                var source = injected ? "模拟" : "手动";

                InputReceived?.Invoke(this, new InputMonitorEvent(
                    InputMonitorEventKind.Keyboard,
                    $"键盘 {action}: {DisplayNames.Key(key)} [{source}]",
                    Injected: injected));
            }
        }

        return CallNextHookEx(_keyboardHook, code, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var message = wParam.ToInt32();
            var data = Marshal.PtrToStructure<MouseHookData>(lParam);
            var point = new Point(data.Point.X, data.Point.Y);
            var injected = (data.Flags & LLMHF_INJECTED) != 0;

            if (message == WM_MOUSEMOVE)
            {
                InputReceived?.Invoke(this, new InputMonitorEvent(
                    InputMonitorEventKind.MouseMove,
                    $"鼠标位置: {point.X}, {point.Y}",
                    point,
                    injected));
            }
            else if (TryDescribeMouseMessage(message, data.MouseData, injected, out var text, out var kind))
            {
                InputReceived?.Invoke(this, new InputMonitorEvent(kind, text, point, injected));
            }
        }

        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private static bool TryDescribeMouseMessage(
        int message,
        uint mouseData,
        bool injected,
        out string text,
        out InputMonitorEventKind kind)
    {
        var source = injected ? "模拟" : "手动";
        kind = InputMonitorEventKind.MouseButton;
        text = message switch
        {
            WM_LBUTTONDOWN => $"鼠标左键 按下 [{source}]",
            WM_LBUTTONUP => $"鼠标左键 抬起 [{source}]",
            WM_RBUTTONDOWN => $"鼠标右键 按下 [{source}]",
            WM_RBUTTONUP => $"鼠标右键 抬起 [{source}]",
            WM_MBUTTONDOWN => $"鼠标中键 按下 [{source}]",
            WM_MBUTTONUP => $"鼠标中键 抬起 [{source}]",
            WM_XBUTTONDOWN => $"鼠标侧键 {GetHighWord(mouseData)} 按下 [{source}]",
            WM_XBUTTONUP => $"鼠标侧键 {GetHighWord(mouseData)} 抬起 [{source}]",
            WM_MOUSEWHEEL => $"鼠标滚轮 {(unchecked((short)GetHighWord(mouseData)) > 0 ? "向上" : "向下")} [{source}]",
            _ => string.Empty
        };

        if (message == WM_MOUSEWHEEL)
        {
            kind = InputMonitorEventKind.MouseWheel;
        }

        return text.Length > 0;
    }

    private static ushort GetHighWord(uint value)
    {
        return (ushort)((value >> 16) & 0xFFFF);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc callback, IntPtr moduleHandle, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hookHandle);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hookHandle, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookData
    {
        public uint VirtualKey;
        public uint ScanCode;
        public int Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData
    {
        public NativePoint Point;
        public uint MouseData;
        public int Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }
}
