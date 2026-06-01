using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Security.Principal;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace WinClicker;

internal static class NativeMethods
{
    public const int WM_HOTKEY = 0x0312;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;

    private const int MK_LBUTTON = 0x0001;
    private const int MK_RBUTTON = 0x0002;
    private const int MK_MBUTTON = 0x0010;

    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_NOREPEAT = 0x4000;
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MAPVK_VK_TO_VSC = 0;

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

    public static bool RegisterToggleHotkey(IntPtr handle, int id, Keys key, out int error)
    {
        UnregisterHotKey(handle, id);
        var ok = RegisterHotKey(handle, id, GetHotkeyModifiers(key), (uint)(key & Keys.KeyCode));
        error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    public static void UnregisterToggleHotkey(IntPtr handle, int id)
    {
        UnregisterHotKey(handle, id);
    }

    public static InputSendResult SendKeyboard(Keys key, bool keyUp)
    {
        var keyCode = key & Keys.KeyCode;
        var scanCode = (ushort)MapVirtualKey((uint)keyCode, MAPVK_VK_TO_VSC);
        var flags = KEYEVENTF_SCANCODE;
        if (keyUp)
        {
            flags |= KEYEVENTF_KEYUP;
        }

        if (IsExtendedKey(keyCode))
        {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }

        var input = new Input
        {
            Type = INPUT_KEYBOARD,
            Data = new InputUnion
            {
                Keyboard = new KeyboardInput
                {
                    VirtualKey = 0,
                    ScanCode = scanCode,
                    Flags = flags
                }
            }
        };

        return SendSingleInput(input);
    }

    public static InputSendResult SendMouse(MouseButtonChoice button, bool buttonUp)
    {
        var input = new Input
        {
            Type = INPUT_MOUSE,
            Data = new InputUnion
            {
                Mouse = new MouseInput
                {
                    Flags = GetMouseInputFlag(button, buttonUp)
                }
            }
        };

        return SendSingleInput(input);
    }

    public static Point? GetCursorScreenPoint()
    {
        return GetCursorPos(out var point)
            ? new Point(point.X, point.Y)
            : null;
    }

    public static void PostKeyboard(IntPtr handle, Keys key, bool keyUp)
    {
        var message = keyUp ? WM_KEYUP : WM_KEYDOWN;
        var wParam = (IntPtr)(key & Keys.KeyCode);
        var lParam = MakeKeyboardLParam(key, keyUp);
        ThrowIfPostFailed(handle, message, wParam, lParam);
    }

    public static void PostMouse(IntPtr handle, MouseButtonChoice button, bool buttonUp, int clientX, int clientY)
    {
        var (message, buttonState) = GetMousePostMessage(button, buttonUp);
        var wParam = buttonUp ? IntPtr.Zero : (IntPtr)buttonState;
        var lParam = MakeMouseLParam(clientX, clientY);
        ThrowIfPostFailed(handle, message, wParam, lParam);
    }

    public static List<WindowInfo> GetOpenWindows()
    {
        var windows = new List<WindowInfo>();

        EnumWindows((handle, _) =>
        {
            if (!IsWindowVisible(handle))
            {
                return true;
            }

            var title = GetWindowTitle(handle);
            if (string.IsNullOrWhiteSpace(title))
            {
                return true;
            }

            windows.Add(GetWindowInfo(handle, title));
            return true;
        }, IntPtr.Zero);

        return windows
            .OrderBy(window => window.ProcessName)
            .ThenBy(window => window.Title)
            .ToList();
    }

    public static WindowInfo GetWindowInfo(IntPtr handle)
    {
        var title = GetWindowTitle(handle);
        if (string.IsNullOrWhiteSpace(title))
        {
            title = "未命名窗口";
        }

        return GetWindowInfo(handle, title);
    }

    public static IntPtr GetForegroundWindowHandle()
    {
        return GetForegroundWindow();
    }

    public static FocusTargetInfo GetForegroundTargetInfo()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
        {
            return new FocusTargetInfo("无焦点", "没有检测到前台窗口", IntPtr.Zero);
        }

        var title = GetWindowTitle(handle);
        var className = GetWindowClassName(handle);
        var window = GetWindowInfo(handle, string.IsNullOrWhiteSpace(title) ? "无标题窗口" : title);
        var locationName = GetFriendlyFocusName(window, className);
        var titlePart = string.IsNullOrWhiteSpace(title) ? "无标题" : title;
        var selfElevated = IsCurrentProcessElevated();
        var targetElevated = IsForegroundProcessElevated();
        var permissionText = targetElevated is null
            ? $"本程序管理员:{FormatBool(selfElevated)}, 目标权限:未知"
            : $"本程序管理员:{FormatBool(selfElevated)}, 目标管理员:{FormatBool(targetElevated.Value)}";
        var riskText = targetElevated == true && !selfElevated ? " | 权限可能不足" : string.Empty;
        var detail = $"{locationName} | {window.ProcessName} | {titlePart} | 0x{handle.ToInt64():X} | {permissionText}{riskText}";

        return new FocusTargetInfo(locationName, detail, handle);
    }

    public static bool IsWindowValid(IntPtr handle)
    {
        return handle != IntPtr.Zero && IsWindow(handle);
    }

    public static bool TryGetCursorClientPoint(IntPtr handle, out Point clientPoint)
    {
        clientPoint = Point.Empty;

        if (!GetCursorPos(out var point))
        {
            return false;
        }

        if (!GetWindowRect(handle, out var rect) ||
            point.X < rect.Left ||
            point.X > rect.Right ||
            point.Y < rect.Top ||
            point.Y > rect.Bottom)
        {
            return false;
        }

        if (!ScreenToClient(handle, ref point))
        {
            return false;
        }

        clientPoint = new Point(point.X, point.Y);
        return true;
    }

    public static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool? IsForegroundProcessElevated()
    {
        var handle = GetForegroundWindow();
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        GetWindowThreadProcessId(handle, out var processId);
        if (processId == 0)
        {
            return null;
        }

        try
        {
            using var process = Process.GetProcessById((int)processId);
            return IsProcessElevated(process);
        }
        catch
        {
            return null;
        }
    }

    private static bool? IsProcessElevated(Process process)
    {
        try
        {
            if (!OpenProcessToken(process.Handle, 0x0008, out var tokenHandle))
            {
                return null;
            }

            using var token = new SafeTokenHandle(tokenHandle);
            var elevation = new TokenElevation();
            var size = Marshal.SizeOf<TokenElevation>();
            var buffer = Marshal.AllocHGlobal(size);

            try
            {
                if (!GetTokenInformation(token.DangerousGetHandle(), TokenInformationClass.TokenElevation, buffer, size, out _))
                {
                    return null;
                }

                elevation = Marshal.PtrToStructure<TokenElevation>(buffer);
                return elevation.TokenIsElevated != 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return null;
        }
    }

    private static WindowInfo GetWindowInfo(IntPtr handle, string title)
    {
        GetWindowThreadProcessId(handle, out var processId);
        var processName = "unknown";

        try
        {
            processName = Process.GetProcessById((int)processId).ProcessName;
        }
        catch
        {
            // Some protected system windows do not allow process lookup.
        }

        return new WindowInfo(handle, title, processName);
    }

    private static string GetWindowTitle(IntPtr handle)
    {
        var length = GetWindowTextLength(handle);
        if (length <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(length + 1);
        GetWindowText(handle, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string GetWindowClassName(IntPtr handle)
    {
        var builder = new StringBuilder(256);
        var length = GetClassName(handle, builder, builder.Capacity);
        return length <= 0 ? string.Empty : builder.ToString();
    }

    private static string GetFriendlyFocusName(WindowInfo window, string className)
    {
        if (window.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            if (className is "Progman" or "WorkerW")
            {
                return "桌面";
            }

            if (className == "Shell_TrayWnd")
            {
                return "任务栏";
            }
        }

        if (window.ProcessName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(window.Title))
        {
            return "系统应用窗口";
        }

        return string.IsNullOrWhiteSpace(window.Title)
            ? window.ProcessName
            : $"{window.ProcessName}: {window.Title}";
    }

    private static string FormatBool(bool value)
    {
        return value ? "是" : "否";
    }

    private static uint GetHotkeyModifiers(Keys key)
    {
        var modifiers = MOD_NOREPEAT;

        if ((key & Keys.Control) == Keys.Control)
        {
            modifiers |= MOD_CONTROL;
        }

        if ((key & Keys.Alt) == Keys.Alt)
        {
            modifiers |= MOD_ALT;
        }

        if ((key & Keys.Shift) == Keys.Shift)
        {
            modifiers |= MOD_SHIFT;
        }

        return modifiers;
    }

    private static InputSendResult SendSingleInput(Input input)
    {
        var inputs = new[] { input };
        var sent = SendInput(1, inputs, Marshal.SizeOf<Input>());
        if (sent != 1)
        {
            var error = Marshal.GetLastWin32Error();
            return InputSendResult.Failed((int)sent, error, new Win32Exception(error).Message);
        }

        return InputSendResult.Ok((int)sent);
    }

    private static void ThrowIfPostFailed(IntPtr handle, int message, IntPtr wParam, IntPtr lParam)
    {
        if (!PostMessage(handle, message, wParam, lParam))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "PostMessage failed.");
        }
    }

    private static uint GetMouseInputFlag(MouseButtonChoice button, bool buttonUp)
    {
        return button switch
        {
            MouseButtonChoice.Left => buttonUp ? MOUSEEVENTF_LEFTUP : MOUSEEVENTF_LEFTDOWN,
            MouseButtonChoice.Right => buttonUp ? MOUSEEVENTF_RIGHTUP : MOUSEEVENTF_RIGHTDOWN,
            MouseButtonChoice.Middle => buttonUp ? MOUSEEVENTF_MIDDLEUP : MOUSEEVENTF_MIDDLEDOWN,
            _ => throw new InvalidOperationException("Unsupported mouse button.")
        };
    }

    private static bool IsExtendedKey(Keys key)
    {
        return key is Keys.RMenu or Keys.RControlKey or Keys.Insert or Keys.Delete
            or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown
            or Keys.Up or Keys.Down or Keys.Left or Keys.Right
            or Keys.NumLock or Keys.Divide or Keys.PrintScreen;
    }

    private static (int Message, int ButtonState) GetMousePostMessage(MouseButtonChoice button, bool buttonUp)
    {
        return button switch
        {
            MouseButtonChoice.Left => (buttonUp ? WM_LBUTTONUP : WM_LBUTTONDOWN, MK_LBUTTON),
            MouseButtonChoice.Right => (buttonUp ? WM_RBUTTONUP : WM_RBUTTONDOWN, MK_RBUTTON),
            MouseButtonChoice.Middle => (buttonUp ? WM_MBUTTONUP : WM_MBUTTONDOWN, MK_MBUTTON),
            _ => throw new InvalidOperationException("Unsupported mouse button.")
        };
    }

    private static IntPtr MakeKeyboardLParam(Keys key, bool keyUp)
    {
        var scanCode = (int)MapVirtualKey((uint)(key & Keys.KeyCode), MAPVK_VK_TO_VSC);
        var value = 1 | (scanCode << 16);
        if (keyUp)
        {
            value |= 1 << 30;
            value |= unchecked((int)0x80000000);
        }

        return (IntPtr)value;
    }

    private static IntPtr MakeMouseLParam(int x, int y)
    {
        var value = (x & 0xFFFF) | ((y & 0xFFFF) << 16);
        return (IntPtr)value;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, Input[] inputs, int inputSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hWnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        TokenInformationClass tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private enum TokenInformationClass
    {
        TokenElevation = 20
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenElevation
    {
        public int TokenIsElevated;
    }

    private sealed class SafeTokenHandle : IDisposable
    {
        private IntPtr _handle;

        public SafeTokenHandle(IntPtr handle)
        {
            _handle = handle;
        }

        public IntPtr DangerousGetHandle()
        {
            return _handle;
        }

        public void Dispose()
        {
            if (_handle == IntPtr.Zero)
            {
                return;
            }

            CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }
}
