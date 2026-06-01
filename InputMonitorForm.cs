using System.Drawing;
using System.Text;
using System.Windows.Forms;

namespace WinClicker;

internal sealed class InputMonitorForm : Form
{
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly Label _clickerStateLabel;
    private readonly Label _focusLabel;
    private readonly Label _currentLabel;
    private readonly Label _positionLabel;
    private readonly TextBox _historyBox;
    private readonly Queue<string> _history = new();
    private DateTime _lastMoveDisplay = DateTime.MinValue;

    public InputMonitorForm()
    {
        Text = "操作监视窗";
        StartPosition = FormStartPosition.Manual;
        Size = new Size(420, 285);
        MinimumSize = new Size(340, 230);
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        TopMost = true;
        ShowInTaskbar = false;
        Opacity = 0.82;
        BackColor = Color.FromArgb(20, 22, 26);
        ForeColor = Color.White;
        Font = new Font("Microsoft YaHei UI", 9F);

        var workingArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(workingArea.Right - Width - 24, workingArea.Top + 80);

        var title = new Label
        {
            Text = "当前键鼠操作",
            Dock = DockStyle.Top,
            Height = 28,
            Font = new Font(Font, FontStyle.Bold),
            ForeColor = Color.White,
            Padding = new Padding(10, 7, 10, 0)
        };

        _clickerStateLabel = new Label
        {
            Text = "连点器状态: 关闭",
            Dock = DockStyle.Top,
            Height = 30,
            ForeColor = Color.FromArgb(255, 150, 150),
            Padding = new Padding(10, 6, 10, 0)
        };

        _focusLabel = new Label
        {
            Text = "聚焦目标: -",
            Dock = DockStyle.Top,
            Height = 32,
            ForeColor = Color.FromArgb(185, 245, 255),
            Padding = new Padding(10, 6, 10, 0),
            AutoEllipsis = true
        };

        _currentLabel = new Label
        {
            Text = "当前操作: 等待输入",
            Dock = DockStyle.Top,
            Height = 34,
            ForeColor = Color.FromArgb(255, 231, 150),
            Padding = new Padding(10, 7, 10, 0)
        };

        _positionLabel = new Label
        {
            Text = "鼠标位置: -",
            Dock = DockStyle.Top,
            Height = 28,
            ForeColor = Color.FromArgb(190, 220, 255),
            Padding = new Padding(10, 5, 10, 0)
        };

        _historyBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(20, 22, 26),
            ForeColor = Color.FromArgb(230, 230, 230),
            ScrollBars = ScrollBars.Vertical,
            ShortcutsEnabled = false,
            TabStop = false
        };

        Controls.Add(_historyBox);
        Controls.Add(_positionLabel);
        Controls.Add(_currentLabel);
        Controls.Add(_focusLabel);
        Controls.Add(_clickerStateLabel);
        Controls.Add(title);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var createParams = base.CreateParams;
            createParams.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT;
            return createParams;
        }
    }

    public void Observe(InputMonitorEvent inputEvent)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => Observe(inputEvent));
            return;
        }

        if (inputEvent.ScreenPoint is { } point)
        {
            _positionLabel.Text = $"鼠标位置: {point.X}, {point.Y}";
        }

        if (inputEvent.Kind == InputMonitorEventKind.MouseMove)
        {
            if ((DateTime.Now - _lastMoveDisplay).TotalMilliseconds >= 120)
            {
                _currentLabel.Text = inputEvent.Text;
                _lastMoveDisplay = DateTime.Now;
            }

            return;
        }

        _currentLabel.Text = $"当前操作: {inputEvent.Text}";
        AddHistory(inputEvent);
    }

    public void SetClickerState(string state, bool active)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => SetClickerState(state, active));
            return;
        }

        _clickerStateLabel.Text = $"连点器状态: {state}";
        _clickerStateLabel.ForeColor = active
            ? Color.FromArgb(125, 255, 165)
            : Color.FromArgb(255, 150, 150);
    }

    public void SetFocusTarget(FocusTargetInfo focus)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => SetFocusTarget(focus));
            return;
        }

        _focusLabel.Text = $"聚焦目标: {focus.Detail}";
    }

    public void SetCursorPosition(Point? point)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(() => SetCursorPosition(point));
            return;
        }

        _positionLabel.Text = point is { } value
            ? $"鼠标位置: {value.X}, {value.Y}"
            : "鼠标位置: 读取失败";
    }

    private void AddHistory(InputMonitorEvent inputEvent)
    {
        _history.Enqueue($"{inputEvent.EventTime:HH:mm:ss.fff}  {inputEvent.Text}");

        while (_history.Count > 12)
        {
            _history.Dequeue();
        }

        var builder = new StringBuilder();
        foreach (var line in _history.Reverse())
        {
            builder.AppendLine(line);
        }

        _historyBox.Text = builder.ToString();
    }
}
