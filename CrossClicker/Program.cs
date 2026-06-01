using System.Runtime.InteropServices;

namespace CrossClicker;

internal enum ActionKind
{
    Mouse,
    Key
}

internal enum MouseButton
{
    Left,
    Right,
    Middle
}

internal sealed class Options
{
    public ActionKind Kind { get; set; } = ActionKind.Mouse;
    public MouseButton MouseButton { get; set; } = MouseButton.Left;
    public string Key { get; set; } = "space";
    public int IntervalMs { get; set; } = 100;
    public int HoldMs { get; set; } = 30;
    public int DurationSeconds { get; set; }
    public int DelaySeconds { get; set; } = 3;
}

internal interface IInputBackend : IDisposable
{
    string Name { get; }
    void MouseClick(MouseButton button, int holdMs);
    void KeyPress(string key, int holdMs);
}

internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Contains("--help") || args.Contains("-h"))
        {
            PrintHelp();
            return 0;
        }

        try
        {
            var options = ParseArgs(args);
            using var backend = CreateBackend();

            Console.WriteLine($"CrossClicker using {backend.Name}");
            Console.WriteLine($"Action: {Describe(options)}");
            Console.WriteLine("Press Ctrl+C to stop.");

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cts.Cancel();
            };

            for (var remaining = options.DelaySeconds; remaining > 0; remaining--)
            {
                Console.WriteLine($"Starting in {remaining}s...");
                Task.Delay(1000, cts.Token).Wait(cts.Token);
            }

            var startedAt = DateTime.UtcNow;
            long count = 0;

            while (!cts.IsCancellationRequested)
            {
                if (options.DurationSeconds > 0 &&
                    DateTime.UtcNow - startedAt >= TimeSpan.FromSeconds(options.DurationSeconds))
                {
                    break;
                }

                if (options.Kind == ActionKind.Mouse)
                {
                    backend.MouseClick(options.MouseButton, options.HoldMs);
                }
                else
                {
                    backend.KeyPress(options.Key, options.HoldMs);
                }

                count++;
                if (count % 10 == 0)
                {
                    Console.WriteLine($"Executed {count} actions.");
                }

                Task.Delay(Math.Max(1, options.IntervalMs), cts.Token).Wait(cts.Token);
            }

            Console.WriteLine($"Stopped. Executed {count} actions.");
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("Stopped.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static IInputBackend CreateBackend()
    {
        if (OperatingSystem.IsLinux())
        {
            return new LinuxX11Backend();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacCoreGraphicsBackend();
        }

        throw new PlatformNotSupportedException("CrossClicker supports Linux X11 and macOS. Use WinClicker.exe on Windows.");
    }

    private static Options ParseArgs(string[] args)
    {
        var options = new Options();

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i].ToLowerInvariant();
            string Next()
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"Missing value after {args[i]}.");
                }

                return args[++i];
            }

            switch (arg)
            {
                case "--mouse":
                    options.Kind = ActionKind.Mouse;
                    options.MouseButton = ParseMouseButton(Next());
                    break;
                case "--key":
                    options.Kind = ActionKind.Key;
                    options.Key = Next();
                    break;
                case "--interval":
                    options.IntervalMs = ParseInt(Next(), "interval", 1, 3_600_000);
                    break;
                case "--hold":
                    options.HoldMs = ParseInt(Next(), "hold", 1, 60_000);
                    break;
                case "--duration":
                    options.DurationSeconds = ParseInt(Next(), "duration", 0, 86_400);
                    break;
                case "--delay":
                    options.DelaySeconds = ParseInt(Next(), "delay", 0, 300);
                    break;
                default:
                    throw new ArgumentException($"Unknown argument: {args[i]}");
            }
        }

        return options;
    }

    private static int ParseInt(string value, string name, int min, int max)
    {
        if (!int.TryParse(value, out var result) || result < min || result > max)
        {
            throw new ArgumentException($"{name} must be an integer from {min} to {max}.");
        }

        return result;
    }

    private static MouseButton ParseMouseButton(string value)
    {
        return value.ToLowerInvariant() switch
        {
            "left" => MouseButton.Left,
            "right" => MouseButton.Right,
            "middle" => MouseButton.Middle,
            _ => throw new ArgumentException("Mouse button must be left, right, or middle.")
        };
    }

    private static string Describe(Options options)
    {
        var target = options.Kind == ActionKind.Mouse
            ? $"mouse {options.MouseButton.ToString().ToLowerInvariant()}"
            : $"key {options.Key}";
        var duration = options.DurationSeconds == 0 ? "until Ctrl+C" : $"{options.DurationSeconds}s";
        return $"{target}, interval={options.IntervalMs}ms, hold={options.HoldMs}ms, duration={duration}";
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
        CrossClicker

        Standard cross-platform clicker companion for WinClicker.

        Usage:
          crossclicker --mouse left --interval 100 --hold 30 --duration 0 --delay 3
          crossclicker --key space --interval 1000 --hold 50 --duration 60

        Options:
          --mouse left|right|middle  Send repeated mouse clicks at current pointer position.
          --key KEY                  Send repeated key presses. Examples: space, enter, a, f1.
          --interval MS              Delay between actions. Default: 100.
          --hold MS                  Press duration. Default: 30.
          --duration SECONDS         0 means run until Ctrl+C. Default: 0.
          --delay SECONDS            Startup delay. Default: 3.

        Linux notes:
          Requires X11 and XTest. Wayland sessions may block synthetic input.
          Debian/Ubuntu dependencies: sudo apt install libx11-6 libxtst6

        macOS notes:
          Requires Accessibility permission:
          System Settings > Privacy & Security > Accessibility.
        """);
    }
}

internal sealed class LinuxX11Backend : IInputBackend
{
    private readonly IntPtr _display;

    public LinuxX11Backend()
    {
        _display = XOpenDisplay(IntPtr.Zero);
        if (_display == IntPtr.Zero)
        {
            throw new InvalidOperationException("Cannot open X11 display. Make sure DISPLAY is set and you are running an X11 session.");
        }
    }

    public string Name => "Linux X11/XTest";

    public void MouseClick(MouseButton button, int holdMs)
    {
        var buttonNumber = button switch
        {
            MouseButton.Left => 1,
            MouseButton.Middle => 2,
            MouseButton.Right => 3,
            _ => 1
        };

        XTestFakeButtonEvent(_display, (uint)buttonNumber, true, 0);
        XFlush(_display);
        Thread.Sleep(holdMs);
        XTestFakeButtonEvent(_display, (uint)buttonNumber, false, 0);
        XFlush(_display);
    }

    public void KeyPress(string key, int holdMs)
    {
        var keySym = LinuxKeyMap.ToKeySym(key);
        var keyCode = XKeysymToKeycode(_display, keySym);
        if (keyCode == 0)
        {
            throw new InvalidOperationException($"Cannot map key: {key}");
        }

        XTestFakeKeyEvent(_display, keyCode, true, 0);
        XFlush(_display);
        Thread.Sleep(holdMs);
        XTestFakeKeyEvent(_display, keyCode, false, 0);
        XFlush(_display);
    }

    public void Dispose()
    {
        if (_display != IntPtr.Zero)
        {
            XCloseDisplay(_display);
        }
    }

    [DllImport("libX11")]
    private static extern IntPtr XOpenDisplay(IntPtr displayName);

    [DllImport("libX11")]
    private static extern int XCloseDisplay(IntPtr display);

    [DllImport("libX11")]
    private static extern int XFlush(IntPtr display);

    [DllImport("libX11")]
    private static extern uint XKeysymToKeycode(IntPtr display, nuint keySym);

    [DllImport("libXtst")]
    private static extern int XTestFakeButtonEvent(IntPtr display, uint button, bool isPress, ulong delay);

    [DllImport("libXtst")]
    private static extern int XTestFakeKeyEvent(IntPtr display, uint keyCode, bool isPress, ulong delay);
}

internal static class LinuxKeyMap
{
    public static nuint ToKeySym(string key)
    {
        var lower = key.ToLowerInvariant();
        if (lower.Length == 1)
        {
            var ch = lower[0];
            if (ch is >= 'a' and <= 'z' or >= '0' and <= '9')
            {
                return ch;
            }
        }

        return lower switch
        {
            "space" => 0x0020,
            "enter" or "return" => 0xff0d,
            "tab" => 0xff09,
            "escape" or "esc" => 0xff1b,
            "backspace" => 0xff08,
            "delete" => 0xffff,
            "left" => 0xff51,
            "up" => 0xff52,
            "right" => 0xff53,
            "down" => 0xff54,
            "f1" => 0xffbe,
            "f2" => 0xffbf,
            "f3" => 0xffc0,
            "f4" => 0xffc1,
            "f5" => 0xffc2,
            "f6" => 0xffc3,
            "f7" => 0xffc4,
            "f8" => 0xffc5,
            "f9" => 0xffc6,
            "f10" => 0xffc7,
            "f11" => 0xffc8,
            "f12" => 0xffc9,
            _ => throw new ArgumentException($"Unsupported Linux key: {key}")
        };
    }
}

internal sealed class MacCoreGraphicsBackend : IInputBackend
{
    private const uint KCGHIDEventTap = 0;

    public string Name => "macOS CoreGraphics";

    public void MouseClick(MouseButton button, int holdMs)
    {
        var point = GetCursorPosition();
        var mouseButton = button switch
        {
            MouseButton.Left => CGMouseButton.Left,
            MouseButton.Right => CGMouseButton.Right,
            MouseButton.Middle => CGMouseButton.Center,
            _ => CGMouseButton.Left
        };
        var down = button switch
        {
            MouseButton.Left => CGEventType.LeftMouseDown,
            MouseButton.Right => CGEventType.RightMouseDown,
            MouseButton.Middle => CGEventType.OtherMouseDown,
            _ => CGEventType.LeftMouseDown
        };
        var up = button switch
        {
            MouseButton.Left => CGEventType.LeftMouseUp,
            MouseButton.Right => CGEventType.RightMouseUp,
            MouseButton.Middle => CGEventType.OtherMouseUp,
            _ => CGEventType.LeftMouseUp
        };

        PostMouse(point, down, mouseButton);
        Thread.Sleep(holdMs);
        PostMouse(point, up, mouseButton);
    }

    public void KeyPress(string key, int holdMs)
    {
        var keyCode = MacKeyMap.ToVirtualKey(key);
        PostKey(keyCode, true);
        Thread.Sleep(holdMs);
        PostKey(keyCode, false);
    }

    public void Dispose()
    {
    }

    private static CGPoint GetCursorPosition()
    {
        var current = CGEventCreate(IntPtr.Zero);
        if (current == IntPtr.Zero)
        {
            throw new InvalidOperationException("Cannot read current cursor position.");
        }

        try
        {
            return CGEventGetLocation(current);
        }
        finally
        {
            CFRelease(current);
        }
    }

    private static void PostMouse(CGPoint point, CGEventType type, CGMouseButton button)
    {
        var eventRef = CGEventCreateMouseEvent(IntPtr.Zero, type, point, button);
        if (eventRef == IntPtr.Zero)
        {
            throw new InvalidOperationException("Cannot create mouse event. Check macOS Accessibility permission.");
        }

        try
        {
            CGEventPost(KCGHIDEventTap, eventRef);
        }
        finally
        {
            CFRelease(eventRef);
        }
    }

    private static void PostKey(ushort keyCode, bool down)
    {
        var eventRef = CGEventCreateKeyboardEvent(IntPtr.Zero, keyCode, down);
        if (eventRef == IntPtr.Zero)
        {
            throw new InvalidOperationException("Cannot create keyboard event. Check macOS Accessibility permission.");
        }

        try
        {
            CGEventPost(KCGHIDEventTap, eventRef);
        }
        finally
        {
            CFRelease(eventRef);
        }
    }

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern IntPtr CGEventCreate(IntPtr source);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern CGPoint CGEventGetLocation(IntPtr eventRef);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern IntPtr CGEventCreateMouseEvent(IntPtr source, CGEventType mouseType, CGPoint mouseCursorPosition, CGMouseButton mouseButton);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort virtualKey, bool keyDown);

    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices")]
    private static extern void CGEventPost(uint tap, IntPtr eventRef);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr cf);
}

internal static class MacKeyMap
{
    public static ushort ToVirtualKey(string key)
    {
        var lower = key.ToLowerInvariant();
        if (lower.Length == 1)
        {
            var ch = lower[0];
            if (_keys.TryGetValue(ch.ToString(), out var code))
            {
                return code;
            }
        }

        if (_keys.TryGetValue(lower, out var result))
        {
            return result;
        }

        throw new ArgumentException($"Unsupported macOS key: {key}");
    }

    private static readonly Dictionary<string, ushort> _keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = 0, ["s"] = 1, ["d"] = 2, ["f"] = 3, ["h"] = 4, ["g"] = 5,
        ["z"] = 6, ["x"] = 7, ["c"] = 8, ["v"] = 9, ["b"] = 11,
        ["q"] = 12, ["w"] = 13, ["e"] = 14, ["r"] = 15, ["y"] = 16, ["t"] = 17,
        ["1"] = 18, ["2"] = 19, ["3"] = 20, ["4"] = 21, ["6"] = 22, ["5"] = 23,
        ["="] = 24, ["9"] = 25, ["7"] = 26, ["-"] = 27, ["8"] = 28, ["0"] = 29,
        ["o"] = 31, ["u"] = 32, ["i"] = 34, ["p"] = 35, ["l"] = 37, ["j"] = 38,
        ["k"] = 40, ["n"] = 45, ["m"] = 46,
        ["space"] = 49, ["enter"] = 36, ["return"] = 36, ["tab"] = 48,
        ["delete"] = 51, ["backspace"] = 51, ["escape"] = 53, ["esc"] = 53,
        ["left"] = 123, ["right"] = 124, ["down"] = 125, ["up"] = 126,
        ["f1"] = 122, ["f2"] = 120, ["f3"] = 99, ["f4"] = 118, ["f5"] = 96,
        ["f6"] = 97, ["f7"] = 98, ["f8"] = 100, ["f9"] = 101, ["f10"] = 109,
        ["f11"] = 103, ["f12"] = 111
    };
}

[StructLayout(LayoutKind.Sequential)]
internal struct CGPoint
{
    public double X;
    public double Y;
}

internal enum CGEventType : uint
{
    LeftMouseDown = 1,
    LeftMouseUp = 2,
    RightMouseDown = 3,
    RightMouseUp = 4,
    OtherMouseDown = 25,
    OtherMouseUp = 26
}

internal enum CGMouseButton : uint
{
    Left = 0,
    Right = 1,
    Center = 2
}
