# WinClicker 连点器

WinClicker 是一个 Windows 桌面连点器，使用 C# WinForms 开发。它提供可视化配置界面，支持鼠标点击、键盘按键、全局热键、运行时长、操作监视窗、前台模拟和指定窗口后台消息模式。

> 说明：本项目使用 Windows 官方输入 API 实现普通桌面自动化。部分全屏游戏、Raw Input / DirectInput 程序、管理员权限程序或带输入保护的软件可能会忽略模拟输入。

## 功能

- 鼠标连点：左键、右键、中键。
- 键盘连点：普通按键以及 `Ctrl` / `Alt` / `Shift` 组合键。
- 自定义间隔、按住时间和运行时长。
- 全局启动/停止热键，默认 `F6`，也支持组合热键。
- 前台模式：通过 `SendInput` 向当前焦点程序发送输入。
- 后台窗口模式：通过 `PostMessage` 尝试向指定窗口发送消息。
- 半透明置顶操作监视窗，显示当前键鼠操作、连点器状态、鼠标位置和当前聚焦目标。
- 启动延迟和前台模式启动时自动隐藏主窗口，方便切换到目标程序。
- 配置自动保存到 `%APPDATA%\WinClicker\settings.json`。
- 内置管理员权限清单，启动时会请求 UAC 管理员权限。

## 使用方式

1. 打开 `WinClicker.exe`。
2. 选择运行模式：
   - `前台模拟 SendInput`：作用于当前鼠标位置和当前焦点程序。
   - `指定窗口后台消息 PostMessage`：尝试向选定窗口发送后台消息。
3. 添加鼠标或键盘动作。
4. 设置间隔、按住时间和运行时长。
5. 点击“启动”，或按配置的全局热键启动/停止。

## 后台模式说明

后台模式不会移动鼠标，也不会主动抢焦点。但它依赖目标程序是否接受普通 Windows 消息。很多游戏、DirectX 程序、管理员权限窗口和带输入保护的软件可能不会响应。

## 操作监视窗

操作监视窗用于排查输入是否发送：

- `连点器状态`：显示关闭、启动倒计时或运行中。
- `聚焦目标`：显示当前前台程序、窗口标题、句柄和权限状态。
- `鼠标位置`：显示当前屏幕坐标。
- 历史记录：显示最近的键盘、鼠标、连点器发送结果。

如果监视窗显示 `SendInput OK`，说明程序已经把输入交给 Windows；如果目标程序没有反应，通常是目标程序忽略了模拟输入或存在权限/输入保护。

## 构建

需要 Windows 和 .NET SDK。

```powershell
dotnet build
dotnet publish -c Release -r win-x64 --self-contained false /p:PublishSingleFile=true
```

发布后的程序位于：

```text
bin\Release\net10.0-windows\win-x64\publish\WinClicker.exe
```

## Linux/macOS 版本

主程序 `WinClicker` 是 Windows WinForms 程序，不能原样运行在 Linux/macOS。仓库内提供了命令行伴随版本 `CrossClicker`，用于 Linux/macOS 的标准输入自动化。

`CrossClicker` 支持：

- Linux x64：X11 + XTest。
- macOS x64：Intel Mac。
- macOS arm64：Apple Silicon。

示例：

```bash
./crossclicker --mouse left --interval 100 --hold 30 --duration 0
./crossclicker --key space --interval 1000 --hold 50 --duration 60
```

Linux 需要 X11/XTest：

```bash
sudo apt install libx11-6 libxtst6
```

macOS 需要在系统设置中授予 Accessibility 权限。

## 项目结构

- `Form1.cs`：主界面和运行控制。
- `ClickerEngine.cs`：连点循环和动作执行。
- `NativeMethods.cs`：Windows API 调用。
- `GlobalInputMonitor.cs`：全局键鼠监听。
- `InputMonitorForm.cs`：半透明置顶监视窗。
- `Models.cs`：配置、动作和显示模型。
- `SettingsStore.cs`：配置读写。
- `app.manifest`：管理员权限启动清单。
- `CrossClicker/`：Linux/macOS 命令行伴随版本。

## 限制

- 软件模拟输入不等同于真实物理键鼠。
- Windows 和部分程序会把 `SendInput` 标记为模拟输入。
- 本项目不包含驱动、虚拟 HID 或绕过输入保护的实现。
