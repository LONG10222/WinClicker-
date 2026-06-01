using System.Drawing;
using System.Windows.Forms;

namespace WinClicker;

public partial class Form1 : Form
{
    private const int ToggleHotkeyId = 0x5743;

    private readonly ClickerEngine _engine = new();
    private ClickerSettings _settings = SettingsStore.Load();
    private List<WindowInfo> _windows = new();
    private bool _loading;
    private Keys _capturedKey = Keys.Space;
    private Keys _capturedModifiers = Keys.None;

    private ComboBox _modeCombo = null!;
    private ComboBox _hotkeyCombo = null!;
    private NumericUpDown _startDelayInput = null!;
    private CheckBox _hideOnStartCheckBox = null!;
    private NumericUpDown _durationInput = null!;
    private CheckBox _trayCheckBox = null!;
    private ComboBox _windowCombo = null!;
    private Label _targetLabel = null!;
    private ComboBox _actionKindCombo = null!;
    private ComboBox _mouseButtonCombo = null!;
    private TextBox _keyTextBox = null!;
    private NumericUpDown _intervalInput = null!;
    private NumericUpDown _holdInput = null!;
    private ListView _actionsView = null!;
    private Button _addActionButton = null!;
    private Button _removeActionButton = null!;
    private Button _moveUpButton = null!;
    private Button _moveDownButton = null!;
    private Button _startButton = null!;
    private Button _stopButton = null!;
    private Label _statusLabel = null!;
    private CheckBox _monitorCheckBox = null!;
    private NotifyIcon _notifyIcon = null!;
    private ToolStripMenuItem _trayStartStopItem = null!;
    private InputMonitorForm? _inputMonitorForm;
    private GlobalInputMonitor? _globalInputMonitor;
    private System.Windows.Forms.Timer _focusTimer = null!;
    private bool _closing;
    private bool _starting;
    private CancellationTokenSource? _startDelayCancellation;

    public Form1()
    {
        InitializeComponent();
        BuildLayout();
        LoadSettingsToUi();
        RefreshWindowList();
        ApplyMonitorVisibility();

        _engine.StatusChanged += (_, message) => RunOnUi(() => SetStatus(message));
        _engine.InputSent += (_, inputEvent) => ShowMonitorEvent(inputEvent);
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == NativeMethods.WM_HOTKEY && message.WParam.ToInt32() == ToggleHotkeyId)
        {
            SetStatus($"收到热键 {DisplayNames.Key(_settings.Hotkey)}");
            _ = ToggleRunAsync();
            return;
        }

        base.WndProc(ref message);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        if (!_closing)
        {
            BeginInvoke(RegisterHotkey);
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (!_closing && IsHandleCreated)
        {
            NativeMethods.UnregisterToggleHotkey(Handle, ToggleHotkeyId);
        }

        base.OnHandleDestroyed(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _closing = true;
        _startDelayCancellation?.Cancel();
        _engine.Stop();
        SaveSettingsFromUi();
        SaveSettingsQuietly();
        NativeMethods.UnregisterToggleHotkey(Handle, ToggleHotkeyId);
        _focusTimer.Stop();
        _focusTimer.Dispose();
        _globalInputMonitor?.Dispose();
        _inputMonitorForm?.Close();

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();

        base.OnFormClosing(e);
    }

    private void BuildLayout()
    {
        Text = "WinClicker 连点器";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(920, 660);
        ClientSize = new Size(1040, 720);
        Font = new Font("Microsoft YaHei UI", 9F);

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 2,
            RowCount = 3
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47F));
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        root.Controls.Add(CreateRunSettingsGroup(), 0, 0);
        root.Controls.Add(CreateTargetGroup(), 1, 0);

        var actionGroup = CreateActionsGroup();
        root.Controls.Add(actionGroup, 0, 1);
        root.SetColumnSpan(actionGroup, 2);

        var controlGroup = CreateControlGroup();
        root.Controls.Add(controlGroup, 0, 2);
        root.SetColumnSpan(controlGroup, 2);

        Controls.Add(root);
        BuildTrayIcon();
        BuildFocusTimer();

        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && _trayCheckBox.Checked)
            {
                Hide();
            }
        };
    }

    private GroupBox CreateRunSettingsGroup()
    {
        _modeCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        _modeCombo.Items.Add(new ComboOption<ClickRunMode>(ClickRunMode.Foreground, DisplayNames.RunMode(ClickRunMode.Foreground)));
        _modeCombo.Items.Add(new ComboOption<ClickRunMode>(ClickRunMode.BackgroundWindow, DisplayNames.RunMode(ClickRunMode.BackgroundWindow)));
        _modeCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_loading)
            {
                return;
            }

            SaveSettingsFromUi();
            UpdateModeUi();
            SaveSettingsQuietly();
        };

        _hotkeyCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var key in new[]
        {
            Keys.F6,
            Keys.F7,
            Keys.F8,
            Keys.F9,
            Keys.F10,
            Keys.F11,
            Keys.F12,
            Keys.Pause,
            Keys.Insert,
            Keys.Control | Keys.F6,
            Keys.Control | Keys.F8,
            Keys.Control | Keys.Alt | Keys.F6,
            Keys.Control | Keys.Alt | Keys.F8,
            Keys.Control | Keys.Shift | Keys.F6
        })
        {
            _hotkeyCombo.Items.Add(new ComboOption<Keys>(key, DisplayNames.Key(key)));
        }

        _hotkeyCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_loading)
            {
                return;
            }

            SaveSettingsFromUi();
            RegisterHotkey();
            SaveSettingsQuietly();
        };

        _startDelayInput = new NumericUpDown
        {
            Dock = DockStyle.Left,
            Minimum = 0,
            Maximum = 30,
            Value = 3,
            Width = 120
        };
        _startDelayInput.ValueChanged += (_, _) =>
        {
            if (!_loading)
            {
                SaveSettingsFromUi();
                SaveSettingsQuietly();
            }
        };

        _hideOnStartCheckBox = new CheckBox
        {
            Text = "前台模式启动时隐藏主窗口",
            AutoSize = true
        };
        _hideOnStartCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_loading)
            {
                SaveSettingsFromUi();
                SaveSettingsQuietly();
            }
        };

        _durationInput = new NumericUpDown
        {
            Dock = DockStyle.Left,
            Minimum = 0,
            Maximum = 86_400,
            Increment = 5,
            Width = 120
        };
        _durationInput.ValueChanged += (_, _) =>
        {
            if (!_loading)
            {
                SaveSettingsFromUi();
                SaveSettingsQuietly();
            }
        };

        _trayCheckBox = new CheckBox
        {
            Text = "最小化到托盘",
            AutoSize = true
        };
        _trayCheckBox.CheckedChanged += (_, _) =>
        {
            if (!_loading)
            {
                SaveSettingsFromUi();
                SaveSettingsQuietly();
            }
        };

        var grid = CreateTwoColumnGrid(rowCount: 6);
        AddLabeledControl(grid, 0, "运行模式", _modeCombo);
        AddLabeledControl(grid, 1, "启动/停止热键", _hotkeyCombo);
        AddLabeledControl(grid, 2, "前台启动延迟（秒）", WrapWithHint(_startDelayInput, "点启动后留时间切到目标程序"));
        AddLabeledControl(grid, 3, "前台启动行为", _hideOnStartCheckBox);
        AddLabeledControl(grid, 4, "运行时长（秒）", WrapWithHint(_durationInput, "0 表示持续运行"));
        AddLabeledControl(grid, 5, "窗口行为", _trayCheckBox);

        return CreateGroupBox("运行设置", grid);
    }

    private GroupBox CreateTargetGroup()
    {
        _windowCombo = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        _windowCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || _windowCombo.SelectedItem is not WindowInfo window)
            {
                return;
            }

            if (_settings.TargetWindowHandle != window.Handle.ToInt64())
            {
                _settings.HasTargetPoint = false;
            }

            _settings.TargetWindowHandle = window.Handle.ToInt64();
            UpdateTargetLabel();
            SaveSettingsQuietly();
        };

        var refreshButton = new Button { Text = "刷新窗口", AutoSize = true };
        refreshButton.Click += (_, _) => RefreshWindowList();

        var captureWindowButton = new Button { Text = "3 秒后捕获前台窗口", AutoSize = true };
        captureWindowButton.Click += async (_, _) => await CaptureForegroundWindowAsync();

        var capturePointButton = new Button { Text = "3 秒后捕获点击坐标", AutoSize = true };
        capturePointButton.Click += async (_, _) => await CapturePointAsync();

        _targetLabel = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ForeColor = Color.FromArgb(70, 70, 70)
        };

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            WrapContents = true
        };
        buttons.Controls.Add(refreshButton);
        buttons.Controls.Add(captureWindowButton);
        buttons.Controls.Add(capturePointButton);

        var note = new Label
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 90, 90),
            Text = "后台模式不会移动鼠标或抢焦点，但目标程序必须接受普通 Windows 消息。"
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 4
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(_windowCombo, 0, 0);
        layout.Controls.Add(buttons, 0, 1);
        layout.Controls.Add(_targetLabel, 0, 2);
        layout.Controls.Add(note, 0, 3);

        return CreateGroupBox("目标窗口（后台模式使用）", layout);
    }

    private GroupBox CreateActionsGroup()
    {
        _actionKindCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        _actionKindCombo.Items.Add(new ComboOption<ClickActionKind>(ClickActionKind.MouseClick, DisplayNames.ActionKind(ClickActionKind.MouseClick)));
        _actionKindCombo.Items.Add(new ComboOption<ClickActionKind>(ClickActionKind.KeyPress, DisplayNames.ActionKind(ClickActionKind.KeyPress)));
        _actionKindCombo.SelectedIndexChanged += (_, _) => UpdateActionInputState();

        _mouseButtonCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
        _mouseButtonCombo.Items.Add(new ComboOption<MouseButtonChoice>(MouseButtonChoice.Left, DisplayNames.MouseButton(MouseButtonChoice.Left)));
        _mouseButtonCombo.Items.Add(new ComboOption<MouseButtonChoice>(MouseButtonChoice.Right, DisplayNames.MouseButton(MouseButtonChoice.Right)));
        _mouseButtonCombo.Items.Add(new ComboOption<MouseButtonChoice>(MouseButtonChoice.Middle, DisplayNames.MouseButton(MouseButtonChoice.Middle)));

        _keyTextBox = new TextBox
        {
            ReadOnly = true,
            Width = 150,
            Text = DisplayNames.KeyChord(_capturedModifiers, _capturedKey)
        };
        _keyTextBox.KeyDown += (_, args) =>
        {
            args.SuppressKeyPress = true;
            _capturedKey = args.KeyCode;
            _capturedModifiers = args.Modifiers;
            _keyTextBox.Text = DisplayNames.KeyChord(_capturedModifiers, _capturedKey);
        };

        _intervalInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 3_600_000,
            Value = 100,
            Increment = 10,
            Width = 90
        };

        _holdInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 60_000,
            Value = 30,
            Increment = 5,
            Width = 90
        };

        _addActionButton = new Button { Text = "添加动作", AutoSize = true };
        _addActionButton.Click += (_, _) => AddActionFromUi();

        var inputRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        inputRow.Controls.Add(CreateInlineLabel("类型"));
        inputRow.Controls.Add(_actionKindCombo);
        inputRow.Controls.Add(CreateInlineLabel("鼠标"));
        inputRow.Controls.Add(_mouseButtonCombo);
        inputRow.Controls.Add(CreateInlineLabel("键盘"));
        inputRow.Controls.Add(_keyTextBox);
        inputRow.Controls.Add(CreateInlineLabel("间隔 ms"));
        inputRow.Controls.Add(_intervalInput);
        inputRow.Controls.Add(CreateInlineLabel("按住 ms"));
        inputRow.Controls.Add(_holdInput);
        inputRow.Controls.Add(_addActionButton);

        _actionsView = new ListView
        {
            Dock = DockStyle.Fill,
            FullRowSelect = true,
            GridLines = true,
            HideSelection = false,
            MultiSelect = true,
            View = View.Details
        };
        _actionsView.Columns.Add("#", 48);
        _actionsView.Columns.Add("类型", 110);
        _actionsView.Columns.Add("目标", 220);
        _actionsView.Columns.Add("间隔", 110);
        _actionsView.Columns.Add("按住", 110);
        _actionsView.SelectedIndexChanged += (_, _) => UpdateActionButtons();

        _removeActionButton = new Button { Text = "删除选中", AutoSize = true };
        _removeActionButton.Click += (_, _) => RemoveSelectedActions();

        _moveUpButton = new Button { Text = "上移", AutoSize = true };
        _moveUpButton.Click += (_, _) => MoveSelectedAction(-1);

        _moveDownButton = new Button { Text = "下移", AutoSize = true };
        _moveDownButton.Click += (_, _) => MoveSelectedAction(1);

        var actionButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        actionButtons.Controls.Add(_removeActionButton);
        actionButtons.Controls.Add(_moveUpButton);
        actionButtons.Controls.Add(_moveDownButton);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(inputRow, 0, 0);
        layout.Controls.Add(_actionsView, 0, 1);
        layout.Controls.Add(actionButtons, 0, 2);

        return CreateGroupBox("动作列表", layout);
    }

    private GroupBox CreateControlGroup()
    {
        _startButton = new Button
        {
            Text = "启动",
            Width = 130,
            Height = 34
        };
        _startButton.Click += async (_, _) => await ToggleRunAsync();

        _stopButton = new Button
        {
            Text = "停止",
            Width = 90,
            Height = 34,
            Enabled = false
        };
        _stopButton.Click += (_, _) => StopOrCancelRun();

        _statusLabel = new Label
        {
            AutoSize = true,
            Text = "就绪",
            ForeColor = Color.FromArgb(50, 50, 50),
            Padding = new Padding(10, 9, 0, 0)
        };

        _monitorCheckBox = new CheckBox
        {
            Text = "显示操作监视窗",
            AutoSize = true,
            Padding = new Padding(8, 8, 0, 0)
        };
        _monitorCheckBox.CheckedChanged += (_, _) =>
        {
            if (_loading)
            {
                return;
            }

            _settings.ShowInputMonitor = _monitorCheckBox.Checked;
            ApplyMonitorVisibility();
            SaveSettingsQuietly();
        };

        var openConfigButton = new Button
        {
            Text = "打开配置位置",
            AutoSize = true,
            Height = 34
        };
        openConfigButton.Click += (_, _) =>
        {
            SaveSettingsFromUi();
            SaveSettingsQuietly();
            var directory = Path.GetDirectoryName(SettingsStore.SettingsPath)!;
            Directory.CreateDirectory(directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = directory,
                UseShellExecute = true
            });
        };

        var layout = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            WrapContents = true
        };
        layout.Controls.Add(_startButton);
        layout.Controls.Add(_stopButton);
        layout.Controls.Add(_monitorCheckBox);
        layout.Controls.Add(openConfigButton);
        layout.Controls.Add(_statusLabel);

        return CreateGroupBox("控制", layout);
    }

    private void BuildTrayIcon()
    {
        _trayStartStopItem = new ToolStripMenuItem("启动", null, async (_, _) => await ToggleRunAsync());
        var showItem = new ToolStripMenuItem("显示窗口", null, (_, _) => ShowFromTray());
        var exitItem = new ToolStripMenuItem("退出", null, (_, _) => Close());
        var menu = new ContextMenuStrip();
        menu.Items.Add(showItem);
        menu.Items.Add(_trayStartStopItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "WinClicker",
            ContextMenuStrip = menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => ShowFromTray();
    }

    private void BuildFocusTimer()
    {
        _focusTimer = new System.Windows.Forms.Timer
        {
            Interval = 500
        };
        _focusTimer.Tick += (_, _) => UpdateMonitorFocusTarget();
    }

    private void LoadSettingsToUi()
    {
        _loading = true;

        SelectComboValue(_modeCombo, _settings.Mode);
        SelectComboValue(_hotkeyCombo, _settings.Hotkey);
        _startDelayInput.Value = Math.Clamp(_settings.ForegroundStartDelaySeconds, (int)_startDelayInput.Minimum, (int)_startDelayInput.Maximum);
        _hideOnStartCheckBox.Checked = _settings.HideMainWindowOnForegroundStart;
        _durationInput.Value = Math.Clamp(_settings.RunSeconds, (int)_durationInput.Minimum, (int)_durationInput.Maximum);
        _trayCheckBox.Checked = _settings.MinimizeToTray;
        _monitorCheckBox.Checked = _settings.ShowInputMonitor;

        var firstKeyAction = _settings.Actions.FirstOrDefault(action => action.Kind == ClickActionKind.KeyPress);
        if (firstKeyAction is not null)
        {
            _capturedKey = firstKeyAction.Key;
            _capturedModifiers = firstKeyAction.Modifiers;
        }

        _keyTextBox.Text = DisplayNames.KeyChord(_capturedModifiers, _capturedKey);
        SelectComboValue(_actionKindCombo, ClickActionKind.MouseClick);
        SelectComboValue(_mouseButtonCombo, MouseButtonChoice.Left);

        RefreshActionList();
        UpdateActionInputState();
        UpdateModeUi();
        UpdateTargetLabel();

        _loading = false;
    }

    private void SaveSettingsFromUi()
    {
        if (_modeCombo.SelectedItem is ComboOption<ClickRunMode> mode)
        {
            _settings.Mode = mode.Value;
        }

        if (_hotkeyCombo.SelectedItem is ComboOption<Keys> hotkey)
        {
            _settings.Hotkey = hotkey.Value;
        }

        if (_windowCombo.SelectedItem is WindowInfo window)
        {
            _settings.TargetWindowHandle = window.Handle.ToInt64();
        }

        _settings.RunSeconds = (int)_durationInput.Value;
        _settings.ForegroundStartDelaySeconds = (int)_startDelayInput.Value;
        _settings.HideMainWindowOnForegroundStart = _hideOnStartCheckBox.Checked;
        _settings.MinimizeToTray = _trayCheckBox.Checked;
        _settings.ShowInputMonitor = _monitorCheckBox.Checked;
    }

    private void SaveSettingsQuietly()
    {
        try
        {
            SettingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            SetStatus($"配置保存失败：{ex.Message}");
        }
    }

    private void ApplyMonitorVisibility()
    {
        if (_settings.ShowInputMonitor)
        {
            try
            {
                EnsureInputMonitorForm();
                EnsureGlobalInputMonitor();
                _globalInputMonitor!.Start();

                if (!_inputMonitorForm!.Visible)
                {
                    _inputMonitorForm.Show();
                }

                _inputMonitorForm.TopMost = true;
                var monitorState = _starting ? "启动倒计时" : _engine.IsRunning ? "运行中" : "关闭";
                UpdateMonitorClickerState(monitorState, _starting || _engine.IsRunning);
                UpdateMonitorFocusTarget();
                _focusTimer.Start();
                SetStatus("操作监视窗已开启");
            }
            catch (Exception ex)
            {
                _settings.ShowInputMonitor = false;
                _monitorCheckBox.Checked = false;
                SetStatus($"操作监视窗开启失败：{ex.Message}");
            }

            return;
        }

        _globalInputMonitor?.Stop();
        _focusTimer.Stop();
        if (_inputMonitorForm is { IsDisposed: false })
        {
            _inputMonitorForm.Hide();
        }
    }

    private void EnsureInputMonitorForm()
    {
        if (_inputMonitorForm is { IsDisposed: false })
        {
            return;
        }

        _inputMonitorForm = new InputMonitorForm();
        _inputMonitorForm.FormClosed += (_, _) =>
        {
            if (_closing)
            {
                return;
            }

            _settings.ShowInputMonitor = false;
            _globalInputMonitor?.Stop();
            _focusTimer.Stop();
            if (!_loading)
            {
                _monitorCheckBox.Checked = false;
                SaveSettingsQuietly();
            }
        };
    }

    private void EnsureGlobalInputMonitor()
    {
        if (_globalInputMonitor is not null)
        {
            return;
        }

        _globalInputMonitor = new GlobalInputMonitor();
        _globalInputMonitor.InputReceived += (_, inputEvent) => ShowMonitorEvent(inputEvent);
    }

    private void ShowMonitorEvent(InputMonitorEvent inputEvent)
    {
        if (!_settings.ShowInputMonitor)
        {
            return;
        }

        RunOnUi(() =>
        {
            if (!_settings.ShowInputMonitor)
            {
                return;
            }

            EnsureInputMonitorForm();
            if (!_inputMonitorForm!.Visible)
            {
                _inputMonitorForm.Show();
            }

            _inputMonitorForm.Observe(inputEvent);
        });
    }

    private void UpdateMonitorClickerState(string state, bool active)
    {
        if (!_settings.ShowInputMonitor)
        {
            return;
        }

        RunOnUi(() =>
        {
            if (!_settings.ShowInputMonitor)
            {
                return;
            }

            EnsureInputMonitorForm();
            if (!_inputMonitorForm!.Visible)
            {
                _inputMonitorForm.Show();
            }

            _inputMonitorForm.SetClickerState(state, active);
        });
    }

    private void UpdateMonitorFocusTarget()
    {
        if (!_settings.ShowInputMonitor ||
            _inputMonitorForm is null ||
            _inputMonitorForm.IsDisposed ||
            !_inputMonitorForm.Visible)
        {
            return;
        }

        try
        {
            _inputMonitorForm.SetFocusTarget(NativeMethods.GetForegroundTargetInfo());
            _inputMonitorForm.SetCursorPosition(NativeMethods.GetCursorScreenPoint());
        }
        catch
        {
            _inputMonitorForm.SetFocusTarget(new FocusTargetInfo("未知", "聚焦目标读取失败", IntPtr.Zero));
            _inputMonitorForm.SetCursorPosition(null);
        }
    }

    private void RegisterHotkey()
    {
        if (!IsHandleCreated)
        {
            SetStatus("热键等待窗口就绪");
            return;
        }

        if (!NativeMethods.RegisterToggleHotkey(Handle, ToggleHotkeyId, _settings.Hotkey, out var error))
        {
            var message = error == 1409
                ? $"热键 {DisplayNames.Key(_settings.Hotkey)} 已被其他程序占用，请换一个组合热键"
                : $"热键 {DisplayNames.Key(_settings.Hotkey)} 注册失败，错误码 {error}";
            SetStatus(message);
            ShowMonitorEvent(new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, message));
            return;
        }

        SetStatus($"热键 {DisplayNames.Key(_settings.Hotkey)} 已就绪，可快速启动/停止");
        ShowMonitorEvent(new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, $"热键已就绪: {DisplayNames.Key(_settings.Hotkey)}"));
        UpdateRunButtonText();
    }

    private void RefreshWindowList()
    {
        var selectedHandle = _settings.TargetWindowHandle;
        _windows = NativeMethods.GetOpenWindows();

        _windowCombo.BeginUpdate();
        _windowCombo.Items.Clear();
        foreach (var window in _windows)
        {
            _windowCombo.Items.Add(window);
        }
        _windowCombo.EndUpdate();

        if (selectedHandle != 0)
        {
            SelectWindowHandle(new IntPtr(selectedHandle));
        }

        UpdateTargetLabel();
    }

    private async Task CaptureForegroundWindowAsync()
    {
        await CountdownAsync("请切换到目标窗口，捕获倒计时").ConfigureAwait(true);

        var handle = NativeMethods.GetForegroundWindowHandle();
        if (handle == IntPtr.Zero || handle == Handle)
        {
            MessageBox.Show(this, "没有捕获到有效目标窗口。请重新点击捕获按钮，然后在倒计时结束前切换到目标程序。", "捕获失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetStatus("窗口捕获失败");
            return;
        }

        if (_settings.TargetWindowHandle != handle.ToInt64())
        {
            _settings.HasTargetPoint = false;
        }

        var window = NativeMethods.GetWindowInfo(handle);
        EnsureWindowInList(window);
        SelectWindowHandle(handle);
        _settings.TargetWindowHandle = handle.ToInt64();
        UpdateTargetLabel();
        SaveSettingsQuietly();
        SetStatus("已捕获目标窗口");
    }

    private async Task CapturePointAsync()
    {
        SaveSettingsFromUi();

        if (!NativeMethods.IsWindowValid(_settings.TargetWindowPtr))
        {
            MessageBox.Show(this, "请先选择或捕获一个目标窗口。", "缺少目标窗口", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        await CountdownAsync("请把鼠标移动到目标窗口内的点击位置，捕获倒计时").ConfigureAwait(true);

        if (!NativeMethods.TryGetCursorClientPoint(_settings.TargetWindowPtr, out var point))
        {
            MessageBox.Show(this, "鼠标位置不在目标窗口范围内，未能捕获点击坐标。", "捕获失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetStatus("点击坐标捕获失败");
            return;
        }

        _settings.TargetClientX = point.X;
        _settings.TargetClientY = point.Y;
        _settings.HasTargetPoint = true;
        UpdateTargetLabel();
        SaveSettingsQuietly();
        SetStatus($"已捕获点击坐标：{point.X}, {point.Y}");
    }

    private async Task CountdownAsync(string message)
    {
        for (var seconds = 3; seconds >= 1; seconds--)
        {
            SetStatus($"{message}：{seconds}");
            await Task.Delay(1000).ConfigureAwait(true);
        }
    }

    private async Task ToggleRunAsync()
    {
        if (_starting || _engine.IsRunning)
        {
            StopOrCancelRun();
            return;
        }

        SaveSettingsFromUi();
        SaveSettingsQuietly();
        var runSettings = _settings.Clone();

        try
        {
            _starting = true;
            SetRunningUi(true);
            UpdateMonitorClickerState("启动倒计时", true);
            await PrepareForegroundStartAsync(runSettings).ConfigureAwait(true);
            _starting = false;
            SetRunningUi(true);
            UpdateMonitorClickerState("运行中", true);
            await _engine.StartAsync(runSettings).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            SetStatus("已取消");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "无法启动", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            SetStatus("启动失败");
        }
        finally
        {
            _starting = false;
            _startDelayCancellation?.Dispose();
            _startDelayCancellation = null;
            UpdateMonitorClickerState("关闭", false);
            SetRunningUi(false);
        }
    }

    private async Task PrepareForegroundStartAsync(ClickerSettings settings)
    {
        if (settings.Mode != ClickRunMode.Foreground)
        {
            return;
        }

        if (settings.HideMainWindowOnForegroundStart)
        {
            Hide();
        }

        var delaySeconds = Math.Clamp(settings.ForegroundStartDelaySeconds, 0, 30);
        if (delaySeconds <= 0)
        {
            ShowMonitorEvent(new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, "前台模拟已开始：输入会发往当前焦点程序和当前鼠标位置"));
            return;
        }

        _startDelayCancellation = new CancellationTokenSource();
        for (var seconds = delaySeconds; seconds >= 1; seconds--)
        {
            var message = $"前台模拟将在 {seconds} 秒后开始，请切到目标程序/全屏窗口";
            SetStatus(message);
            ShowMonitorEvent(new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, message));
            await Task.Delay(1000, _startDelayCancellation.Token).ConfigureAwait(true);
        }

        ShowMonitorEvent(new InputMonitorEvent(InputMonitorEventKind.ClickerMessage, "前台模拟已开始：输入会发往当前焦点程序和当前鼠标位置"));
    }

    private void StopOrCancelRun()
    {
        if (_starting)
        {
            _startDelayCancellation?.Cancel();
            UpdateMonitorClickerState("关闭", false);
            return;
        }

        UpdateMonitorClickerState("关闭", false);
        _engine.Stop();
    }

    private void AddActionFromUi()
    {
        if (_actionKindCombo.SelectedItem is not ComboOption<ClickActionKind> kind ||
            _mouseButtonCombo.SelectedItem is not ComboOption<MouseButtonChoice> mouseButton)
        {
            return;
        }

        var action = new ClickAction
        {
            Kind = kind.Value,
            MouseButton = mouseButton.Value,
            Key = _capturedKey,
            Modifiers = _capturedModifiers,
            IntervalMs = (int)_intervalInput.Value,
            HoldMs = (int)_holdInput.Value
        };

        _settings.Actions.Add(action);
        RefreshActionList();
        SaveSettingsQuietly();
        SetStatus("已添加动作");
    }

    private void RemoveSelectedActions()
    {
        var indexes = _actionsView.SelectedIndices.Cast<int>().OrderByDescending(index => index).ToList();
        foreach (var index in indexes)
        {
            _settings.Actions.RemoveAt(index);
        }

        RefreshActionList();
        SaveSettingsQuietly();
    }

    private void MoveSelectedAction(int offset)
    {
        if (_actionsView.SelectedIndices.Count != 1)
        {
            return;
        }

        var index = _actionsView.SelectedIndices[0];
        var newIndex = index + offset;
        if (newIndex < 0 || newIndex >= _settings.Actions.Count)
        {
            return;
        }

        (_settings.Actions[index], _settings.Actions[newIndex]) = (_settings.Actions[newIndex], _settings.Actions[index]);
        RefreshActionList();
        _actionsView.Items[newIndex].Selected = true;
        SaveSettingsQuietly();
    }

    private void RefreshActionList()
    {
        _actionsView.BeginUpdate();
        _actionsView.Items.Clear();

        for (var index = 0; index < _settings.Actions.Count; index++)
        {
            var action = _settings.Actions[index];
            var item = new ListViewItem((index + 1).ToString());
            item.SubItems.Add(DisplayNames.ActionKind(action.Kind));
            item.SubItems.Add(action.Kind == ClickActionKind.MouseClick
                ? DisplayNames.MouseButton(action.MouseButton)
                : DisplayNames.KeyChord(action.Modifiers, action.Key));
            item.SubItems.Add($"{action.IntervalMs} ms");
            item.SubItems.Add($"{action.HoldMs} ms");
            _actionsView.Items.Add(item);
        }

        _actionsView.EndUpdate();
        UpdateActionButtons();
    }

    private void UpdateActionButtons()
    {
        var selectedCount = _actionsView.SelectedIndices.Count;
        _removeActionButton.Enabled = selectedCount > 0;
        _moveUpButton.Enabled = selectedCount == 1 && _actionsView.SelectedIndices[0] > 0;
        _moveDownButton.Enabled = selectedCount == 1 && _actionsView.SelectedIndices[0] < _settings.Actions.Count - 1;
    }

    private void UpdateActionInputState()
    {
        var isMouse = _actionKindCombo.SelectedItem is ComboOption<ClickActionKind> kind &&
            kind.Value == ClickActionKind.MouseClick;
        _mouseButtonCombo.Enabled = isMouse;
        _keyTextBox.Enabled = !isMouse;
    }

    private void UpdateModeUi()
    {
        var selectedMode = _modeCombo.SelectedItem is ComboOption<ClickRunMode> mode
            ? mode.Value
            : ClickRunMode.Foreground;
        var background = selectedMode == ClickRunMode.BackgroundWindow;
        var foreground = selectedMode == ClickRunMode.Foreground;
        _windowCombo.Enabled = background;
        _startDelayInput.Enabled = foreground;
        _hideOnStartCheckBox.Enabled = foreground;
    }

    private void SetRunningUi(bool running)
    {
        _stopButton.Enabled = running;
        _modeCombo.Enabled = !running;
        _hotkeyCombo.Enabled = !running;
        _startDelayInput.Enabled = !running;
        _hideOnStartCheckBox.Enabled = !running;
        _windowCombo.Enabled = !running && _settings.Mode == ClickRunMode.BackgroundWindow;
        _durationInput.Enabled = !running;
        _trayCheckBox.Enabled = !running;
        _actionKindCombo.Enabled = !running;
        _mouseButtonCombo.Enabled = !running && _actionKindCombo.SelectedItem is ComboOption<ClickActionKind> kind && kind.Value == ClickActionKind.MouseClick;
        _keyTextBox.Enabled = !running && _actionKindCombo.SelectedItem is ComboOption<ClickActionKind> keyKind && keyKind.Value == ClickActionKind.KeyPress;
        _intervalInput.Enabled = !running;
        _holdInput.Enabled = !running;
        _addActionButton.Enabled = !running;
        _removeActionButton.Enabled = !running && _actionsView.SelectedIndices.Count > 0;
        _moveUpButton.Enabled = !running && _actionsView.SelectedIndices.Count == 1 && _actionsView.SelectedIndices[0] > 0;
        _moveDownButton.Enabled = !running && _actionsView.SelectedIndices.Count == 1 && _actionsView.SelectedIndices[0] < _settings.Actions.Count - 1;
        UpdateRunButtonText(running);
    }

    private void UpdateRunButtonText(bool? running = null)
    {
        var isRunning = running ?? _engine.IsRunning;
        var hotkey = DisplayNames.Key(_settings.Hotkey);
        if (_starting)
        {
            _startButton.Text = $"取消 ({hotkey})";
            _trayStartStopItem.Text = "取消启动";
            return;
        }

        _startButton.Text = isRunning ? $"停止 ({hotkey})" : $"启动 ({hotkey})";
        _trayStartStopItem.Text = isRunning ? "停止" : "启动";
    }

    private void UpdateTargetLabel()
    {
        var windowText = _settings.TargetWindowHandle == 0
            ? "未选择窗口"
            : $"窗口 0x{_settings.TargetWindowHandle:X}";
        var pointText = _settings.HasTargetPoint
            ? $"点击坐标 client({_settings.TargetClientX}, {_settings.TargetClientY})"
            : "未捕获点击坐标";

        _targetLabel.Text = $"{windowText}；{pointText}";
    }

    private void SelectWindowHandle(IntPtr handle)
    {
        for (var index = 0; index < _windowCombo.Items.Count; index++)
        {
            if (_windowCombo.Items[index] is WindowInfo window && window.Handle == handle)
            {
                _windowCombo.SelectedIndex = index;
                return;
            }
        }

        if (!NativeMethods.IsWindowValid(handle))
        {
            return;
        }

        var info = NativeMethods.GetWindowInfo(handle);
        EnsureWindowInList(info);
        _windowCombo.SelectedItem = info;
    }

    private void EnsureWindowInList(WindowInfo window)
    {
        if (_windows.Any(item => item.Handle == window.Handle))
        {
            return;
        }

        _windows.Insert(0, window);
        _windowCombo.Items.Insert(0, window);
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void SetStatus(string message)
    {
        _statusLabel.Text = message;
    }

    private void RunOnUi(Action action)
    {
        if (IsDisposed)
        {
            return;
        }

        try
        {
            if (InvokeRequired)
            {
                BeginInvoke(action);
                return;
            }

            action();
        }
        catch (InvalidOperationException)
        {
            // The form can be closing while a background run reports status.
        }
    }

    private static GroupBox CreateGroupBox(string title, Control content)
    {
        var box = new GroupBox
        {
            Text = title,
            Dock = DockStyle.Fill,
            Padding = new Padding(10),
            AutoSize = true
        };
        content.Dock = DockStyle.Fill;
        box.Controls.Add(content);
        return box;
    }

    private static TableLayoutPanel CreateTwoColumnGrid(int rowCount)
    {
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = rowCount
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

        for (var row = 0; row < rowCount; row++)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        return grid;
    }

    private static void AddLabeledControl(TableLayoutPanel grid, int row, string labelText, Control control)
    {
        var label = new Label
        {
            Text = labelText,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 8, 8, 4)
        };
        control.Margin = new Padding(0, 4, 0, 4);
        grid.Controls.Add(label, 0, row);
        grid.Controls.Add(control, 1, row);
    }

    private static FlowLayoutPanel WrapWithHint(Control control, string hint)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            WrapContents = false
        };
        panel.Controls.Add(control);
        panel.Controls.Add(new Label
        {
            Text = hint,
            AutoSize = true,
            ForeColor = Color.FromArgb(90, 90, 90),
            Margin = new Padding(8, 8, 0, 0)
        });
        return panel;
    }

    private static Label CreateInlineLabel(string text)
    {
        return new Label
        {
            Text = text,
            AutoSize = true,
            Margin = new Padding(8, 8, 2, 0)
        };
    }

    private static void SelectComboValue<T>(ComboBox combo, T value)
    {
        for (var index = 0; index < combo.Items.Count; index++)
        {
            if (combo.Items[index] is ComboOption<T> option &&
                EqualityComparer<T>.Default.Equals(option.Value, value))
            {
                combo.SelectedIndex = index;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private sealed record ComboOption<T>(T Value, string Text)
    {
        public override string ToString()
        {
            return Text;
        }
    }
}
