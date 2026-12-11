global using System.Drawing;

namespace System.Windows.Forms
{
    [Flags]
    internal enum Keys
    {
        None = 0, F6 = 117, Space = 32, ControlKey = 17,
        ShiftKey = 16, Menu = 18, Shift = 0x10000, Control = 0x20000, Alt = 0x40000
    }

    internal sealed class KeysConverter
    {
        public string ConvertToString(Keys key) => key.ToString();
    }
}

namespace WinClicker
{
    using System.Windows.Forms;

    internal static class NativeMethods
    {
        public static Func<string, bool, InputSendResult> Sink { get; set; } =
            (_, _) => InputSendResult.Ok(1);
        public static FocusTargetInfo GetForegroundTargetInfo() => new("test", "test", IntPtr.Zero);
        public static Point? GetCursorScreenPoint() => null;
        public static bool IsWindowValid(IntPtr target) => target != IntPtr.Zero;
        public static InputSendResult SendKeyboard(Keys key, bool keyUp) => Sink(key.ToString(), keyUp);
        public static InputSendResult SendMouse(MouseButtonChoice button, bool buttonUp) =>
            Sink(button.ToString(), buttonUp);
        public static void PostKeyboard(IntPtr target, Keys key, bool keyUp) => Post(key.ToString(), keyUp);
        public static void PostMouse(IntPtr target, MouseButtonChoice button, bool buttonUp, int x, int y) =>
            Post(button.ToString(), buttonUp);
        private static void Post(string input, bool up)
        {
            if (!Sink(input, up).Success) throw new InvalidOperationException("simulated PostMessage failure");
        }
    }
}
