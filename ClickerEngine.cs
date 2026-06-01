using System.Diagnostics;
using System.Windows.Forms;

namespace WinClicker;

internal sealed class ClickerEngine
{
    private CancellationTokenSource? _currentRun;

    public event EventHandler<string>? StatusChanged;
    public event EventHandler<InputMonitorEvent>? InputSent;

    public bool IsRunning => _currentRun is not null;

    public async Task StartAsync(ClickerSettings settings)
    {
        if (_currentRun is not null)
        {
            return;
        }

        using var cancellation = new CancellationTokenSource();
        _currentRun = cancellation;

        try
        {
            Validate(settings);
            await RunLoopAsync(settings, cancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            _currentRun = null;
            OnStatusChanged("已停止");
        }
    }

    public void Stop()
    {
        _currentRun?.Cancel();
    }

    private async Task RunLoopAsync(ClickerSettings settings, CancellationToken token)
    {
        var elapsed = Stopwatch.StartNew();
        var statusClock = Stopwatch.StartNew();
        var actionCount = 0L;

        OnStatusChanged("运行中");

        while (!token.IsCancellationRequested)
        {
            if (settings.RunSeconds > 0 && elapsed.Elapsed.TotalSeconds >= settings.RunSeconds)
            {
                return;
            }

            foreach (var action in settings.Actions)
            {
                token.ThrowIfCancellationRequested();

                if (settings.RunSeconds > 0 && elapsed.Elapsed.TotalSeconds >= settings.RunSeconds)
                {
                    return;
                }

                var inputEvent = await ExecuteActionAsync(settings, action, token).ConfigureAwait(false);
                OnInputSent(inputEvent);

                actionCount++;

                if (statusClock.ElapsedMilliseconds >= 500)
                {
                    OnStatusChanged($"运行中，已执行 {actionCount} 次");
                    statusClock.Restart();
                }

                var delay = Math.Clamp(action.IntervalMs, 1, 3_600_000);
                await Task.Delay(delay, token).ConfigureAwait(false);
            }
        }
    }

    private static async Task<InputMonitorEvent> ExecuteActionAsync(ClickerSettings settings, ClickAction action, CancellationToken token)
    {
        var holdMs = Math.Clamp(action.HoldMs, 1, 60_000);
        var background = settings.Mode == ClickRunMode.BackgroundWindow;
        var target = settings.TargetWindowPtr;
        var focus = NativeMethods.GetForegroundTargetInfo();
        var cursor = NativeMethods.GetCursorScreenPoint();

        if (action.Kind == ClickActionKind.MouseClick)
        {
            if (background)
            {
                NativeMethods.PostMouse(target, action.MouseButton, buttonUp: false, settings.TargetClientX, settings.TargetClientY);
                await Task.Delay(holdMs, token).ConfigureAwait(false);
                NativeMethods.PostMouse(target, action.MouseButton, buttonUp: true, settings.TargetClientX, settings.TargetClientY);
                return CreateBackgroundInputEvent(settings, action, focus);
            }

            var down = NativeMethods.SendMouse(action.MouseButton, buttonUp: false);
            await Task.Delay(holdMs, token).ConfigureAwait(false);
            var up = NativeMethods.SendMouse(action.MouseButton, buttonUp: true);
            return CreateForegroundInputEvent(action, focus, cursor, down, up);
        }

        var modifiers = GetModifierKeys(action.Modifiers).ToList();
        var results = new List<InputSendResult>();

        foreach (var modifier in modifiers)
        {
            results.Add(SendKey(background, target, modifier, keyUp: false));
        }

        results.Add(SendKey(background, target, action.Key, keyUp: false));
        await Task.Delay(holdMs, token).ConfigureAwait(false);
        results.Add(SendKey(background, target, action.Key, keyUp: true));

        for (var index = modifiers.Count - 1; index >= 0; index--)
        {
            results.Add(SendKey(background, target, modifiers[index], keyUp: true));
        }

        return background
            ? CreateBackgroundInputEvent(settings, action, focus)
            : CreateForegroundInputEvent(action, focus, cursor, results.ToArray());
    }

    private static InputSendResult SendKey(bool background, IntPtr target, Keys key, bool keyUp)
    {
        if (background)
        {
            NativeMethods.PostKeyboard(target, key, keyUp);
            return InputSendResult.Ok(1);
        }

        return NativeMethods.SendKeyboard(key, keyUp);
    }

    private static IEnumerable<Keys> GetModifierKeys(Keys modifiers)
    {
        if (modifiers.HasFlag(Keys.Control))
        {
            yield return Keys.ControlKey;
        }

        if (modifiers.HasFlag(Keys.Shift))
        {
            yield return Keys.ShiftKey;
        }

        if (modifiers.HasFlag(Keys.Alt))
        {
            yield return Keys.Menu;
        }
    }

    private static void Validate(ClickerSettings settings)
    {
        if (settings.Actions.Count == 0)
        {
            throw new InvalidOperationException("请至少添加一个动作。");
        }

        if (settings.Mode != ClickRunMode.BackgroundWindow)
        {
            return;
        }

        if (!NativeMethods.IsWindowValid(settings.TargetWindowPtr))
        {
            throw new InvalidOperationException("后台模式需要先选择一个有效的目标窗口。");
        }

        if (settings.Actions.Any(action => action.Kind == ClickActionKind.MouseClick) && !settings.HasTargetPoint)
        {
            throw new InvalidOperationException("后台鼠标点击需要先捕获目标窗口内的点击坐标。");
        }
    }

    private void OnStatusChanged(string message)
    {
        StatusChanged?.Invoke(this, message);
    }

    private void OnInputSent(InputMonitorEvent inputEvent)
    {
        InputSent?.Invoke(this, inputEvent);
    }

    private static InputMonitorEvent CreateBackgroundInputEvent(ClickerSettings settings, ClickAction action, FocusTargetInfo focus)
    {
        var text = action.Kind == ClickActionKind.MouseClick
            ? $"连点器后台发送: {DisplayNames.MouseButton(action.MouseButton)} client({settings.TargetClientX}, {settings.TargetClientY})"
            : $"连点器后台发送: {DisplayNames.KeyChord(action.Modifiers, action.Key)}";

        return new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, $"{text} | 前台焦点: {focus.Detail}");
    }

    private static InputMonitorEvent CreateForegroundInputEvent(
        ClickAction action,
        FocusTargetInfo focus,
        Point? cursor,
        params InputSendResult[] results)
    {
        var actionText = action.Kind == ClickActionKind.MouseClick
            ? DisplayNames.MouseButton(action.MouseButton)
            : DisplayNames.KeyChord(action.Modifiers, action.Key);
        var success = results.All(result => result.Success);
        var resultText = success
            ? "SendInput OK"
            : $"SendInput 失败: {string.Join("; ", results.Where(result => !result.Success).Select(result => $"sent={result.SentCount}, err={result.ErrorCode}, {result.Message}"))}";
        var cursorText = cursor is { } point ? $"鼠标 {point.X},{point.Y}" : "鼠标坐标读取失败";
        var text = $"连点器前台发送{(success ? "成功" : "失败")}: {actionText} | {resultText} | {cursorText} | 焦点: {focus.Detail}";

        return new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, text, cursor);
    }
}
