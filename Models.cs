using System.ComponentModel;
using System.Drawing;
using System.Text.Json.Serialization;
using System.Windows.Forms;

namespace WinClicker;

internal enum ClickRunMode
{
    Foreground,
    BackgroundWindow
}

internal enum ClickActionKind
{
    MouseClick,
    KeyPress
}

internal enum MouseButtonChoice
{
    Left,
    Right,
    Middle
}

internal sealed class ClickerSettings
{
    public ClickRunMode Mode { get; set; } = ClickRunMode.Foreground;
    public Keys Hotkey { get; set; } = Keys.F6;
    public int ForegroundStartDelaySeconds { get; set; } = 3;
    public bool HideMainWindowOnForegroundStart { get; set; } = true;
    public int RunSeconds { get; set; }
    public long TargetWindowHandle { get; set; }
    public bool HasTargetPoint { get; set; }
    public int TargetClientX { get; set; }
    public int TargetClientY { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    public bool ShowInputMonitor { get; set; } = true;
    public List<ClickAction> Actions { get; set; } = new() { new ClickAction() };

    [JsonIgnore]
    public IntPtr TargetWindowPtr => new(TargetWindowHandle);

    public ClickerSettings Clone()
    {
        return new ClickerSettings
        {
            Mode = Mode,
            Hotkey = Hotkey,
            ForegroundStartDelaySeconds = ForegroundStartDelaySeconds,
            HideMainWindowOnForegroundStart = HideMainWindowOnForegroundStart,
            RunSeconds = RunSeconds,
            TargetWindowHandle = TargetWindowHandle,
            HasTargetPoint = HasTargetPoint,
            TargetClientX = TargetClientX,
            TargetClientY = TargetClientY,
            MinimizeToTray = MinimizeToTray,
            ShowInputMonitor = ShowInputMonitor,
            Actions = Actions.Select(action => action.Clone()).ToList()
        };
    }
}

internal enum InputMonitorEventKind
{
    MouseMove,
    MouseButton,
    MouseWheel,
    Keyboard,
    ClickerMessage
}

internal sealed record InputMonitorEvent(
    InputMonitorEventKind Kind,
    string Text,
    Point? ScreenPoint = null,
    bool Injected = false,
    DateTime? Timestamp = null)
{
    public DateTime EventTime { get; } = Timestamp ?? DateTime.Now;
}

internal sealed record InputSendResult(bool Success, int SentCount, int ErrorCode, string Message)
{
    public static InputSendResult Ok(int sentCount)
    {
        return new InputSendResult(true, sentCount, 0, "OK");
    }

    public static InputSendResult Failed(int sentCount, int errorCode, string message)
    {
        return new InputSendResult(false, sentCount, errorCode, message);
    }
}

internal sealed class ClickAction
{
    public ClickActionKind Kind { get; set; } = ClickActionKind.MouseClick;
    public MouseButtonChoice MouseButton { get; set; } = MouseButtonChoice.Left;
    public Keys Key { get; set; } = Keys.Space;
    public Keys Modifiers { get; set; } = Keys.None;
    public int IntervalMs { get; set; } = 100;
    public int HoldMs { get; set; } = 30;

    public ClickAction Clone()
    {
        return new ClickAction
        {
            Kind = Kind,
            MouseButton = MouseButton,
            Key = Key,
            Modifiers = Modifiers,
            IntervalMs = IntervalMs,
            HoldMs = HoldMs
        };
    }

    public string Describe()
    {
        var target = Kind == ClickActionKind.MouseClick
            ? DisplayNames.MouseButton(MouseButton)
            : DisplayNames.KeyChord(Modifiers, Key);

        return $"{target} | interval {IntervalMs} ms | hold {HoldMs} ms";
    }
}

internal sealed record WindowInfo(IntPtr Handle, string Title, string ProcessName)
{
    public override string ToString()
    {
        return $"{Title} [{ProcessName}] 0x{Handle.ToInt64():X}";
    }
}

internal sealed record FocusTargetInfo(string Name, string Detail, IntPtr Handle);

internal static class DisplayNames
{
    private static readonly KeysConverter KeysConverter = new();

    public static string RunMode(ClickRunMode mode)
    {
        return mode switch
        {
            ClickRunMode.Foreground => "前台模拟 SendInput",
            ClickRunMode.BackgroundWindow => "指定窗口后台消息 PostMessage",
            _ => mode.ToString()
        };
    }

    public static string ActionKind(ClickActionKind kind)
    {
        return kind switch
        {
            ClickActionKind.MouseClick => "鼠标点击",
            ClickActionKind.KeyPress => "键盘按键",
            _ => kind.ToString()
        };
    }

    public static string MouseButton(MouseButtonChoice button)
    {
        return button switch
        {
            MouseButtonChoice.Left => "鼠标左键",
            MouseButtonChoice.Right => "鼠标右键",
            MouseButtonChoice.Middle => "鼠标中键",
            _ => button.ToString()
        };
    }

    public static string Key(Keys key)
    {
        return KeysConverter.ConvertToString(key) ?? key.ToString();
    }

    public static string KeyChord(Keys modifiers, Keys key)
    {
        var parts = new List<string>();

        if (modifiers.HasFlag(Keys.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(Keys.Alt))
        {
            parts.Add("Alt");
        }

        if (modifiers.HasFlag(Keys.Shift))
        {
            parts.Add("Shift");
        }

        parts.Add(Key(key));
        return string.Join(" + ", parts);
    }
}
