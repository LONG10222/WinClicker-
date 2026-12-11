using System.Windows.Forms;
using WinClicker;

var failures = 0;
await Check("foreground mouse stop", () => Run(false, false, true, ["Left-", "Left+"]));
await Check("background mouse stop", () => Run(false, true, true, ["Left-", "Left+"]));
var chord = new[] { "ControlKey-", "ShiftKey-", "Space-", "Space+", "ShiftKey+", "ControlKey+" };
await Check("foreground chord stop", () => Run(true, false, true, chord));
await Check("background chord stop", () => Run(true, true, true, chord));
await Check("completed chord", () => Run(true, false, false, chord));
await Check("partial background press", () => Run(true, true, false,
    ["ControlKey-", "ShiftKey-", "ControlKey+"], failAt: "ShiftKey-", error: typeof(InvalidOperationException)));
await Check("failed release still unwinds", () => Run(true, true, true, chord,
    failAt: "Space+", error: typeof(AggregateException)));
await Check("stop before press", () => Run(false, false, true, [], stopBefore: true));
return failures != 0 ? 1 : 0;

async Task Check(string name, Func<Task> run)
{
    try { await run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failures++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
}

static async Task Run(bool keyboard, bool background, bool stop, string[] expected,
    string? failAt = null, Type? error = null, bool stopBefore = false)
{
    var engine = new ClickerEngine();
    var events = new List<string>();
    NativeMethods.Sink = (input, up) =>
    {
        var value = input + (up ? "+" : "-");
        events.Add(value);
        if (value == failAt) return InputSendResult.Failed(0, 1, "fake failure");
        if (stop && !up && input == (keyboard ? "Space" : "Left")) engine.Stop();
        return InputSendResult.Ok(1);
    };
    if (stopBefore) engine.StatusChanged += (_, text) => { if (text == "运行中") engine.Stop(); };
    if (!stop) engine.InputSent += (_, _) => engine.Stop();

    var action = new ClickAction
    {
        Kind = keyboard ? ClickActionKind.KeyPress : ClickActionKind.MouseClick,
        Modifiers = Keys.Control | Keys.Shift,
        HoldMs = stop ? 60_000 : 1
    };
    var settings = new ClickerSettings
    {
        Mode = background ? ClickRunMode.BackgroundWindow : ClickRunMode.Foreground,
        TargetWindowHandle = 1, HasTargetPoint = true, Actions = [action]
    };
    Exception? result = null;
    try { await engine.StartAsync(settings).WaitAsync(TimeSpan.FromSeconds(3)); }
    catch (Exception ex) { result = ex; }

    if (engine.IsRunning || !events.SequenceEqual(expected))
        throw new InvalidOperationException($"expected [{string.Join(", ", expected)}], saw [{string.Join(", ", events)}]");
    if (error is not null ? result?.GetType() != error : result is not null and not OperationCanceledException)
        throw new InvalidOperationException($"unexpected exception: {result}");
    if (error == typeof(AggregateException)
        && result is AggregateException a && !a.InnerExceptions.Any(e => e is OperationCanceledException))
        throw new InvalidOperationException("original cancellation was not retained");
}
