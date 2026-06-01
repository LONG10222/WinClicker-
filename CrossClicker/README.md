# CrossClicker

CrossClicker is a command-line companion package for WinClicker on Linux and macOS.

It uses standard OS input APIs:

- Linux: X11 + XTest
- macOS: CoreGraphics events

It does not emulate a physical HID device and does not bypass application input protection.

## Linux

Requires an X11 session and XTest libraries.

```bash
sudo apt install libx11-6 libxtst6
./crossclicker --mouse left --interval 100 --hold 30 --duration 0
./crossclicker --key space --interval 1000 --hold 50 --duration 60
```

Wayland sessions often block synthetic input. Use an X11 session when possible.

## macOS

Grant Accessibility permission:

System Settings > Privacy & Security > Accessibility

Then run:

```bash
./crossclicker --mouse left --interval 100 --hold 30 --duration 0
./crossclicker --key space --interval 1000 --hold 50 --duration 60
```

## Options

```text
--mouse left|right|middle
--key KEY
--interval MS
--hold MS
--duration SECONDS
--delay SECONDS
```
