<p align="center">
  <img src="assets/icon.png" alt="MirrorDock 应用图标" width="92">
</p>
<h1 align="center">MirrorDock · 手机投屏</h1>
<p align="center">在 Windows 上连接、控制 Android 手机，浏览相册并传输文件。</p>
<p align="center">
  <a href="#快速开始">快速开始</a> ·
  <a href="#连接手机">连接手机</a> ·
  <a href="#快捷键">快捷键</a> ·
  <a href="docs/guide.md">使用与测试说明</a>
</p>

![MirrorDock 的浅色主页，选择手机和投屏画质](docs/images/Home.png)

MirrorDock 为 [scrcpy](https://github.com/Genymobile/scrcpy) 提供中文图形界面。第一次连接时，在窗口里完成 USB 授权检测或无线配对。投屏后，可以收起控制台，用跟随手机窗口的悬浮工具栏操作。

**当前版本 V23** · Windows x64 · scrcpy 4.1 · C# / WinForms / WebView2

## 能做什么

| 场景 | 操作 |
| --- | --- |
| 连接多台手机 | 为设备起名，按设备记住窗口位置、大小和显示器。断线后核对身份，最多连续重试三次。 |
| 日常操作 | 工具栏可放到侧边或底部，支持置顶、收起和自动隐藏。支持中文输入辅助和长按拖动选字。 |
| 传照片和文件 | 浏览手机相册，跨页多选下载。可向手机拖入文件，创建文件夹，重命名，或将文件拖回电脑。 |
| 截图和录屏 | 保存 PNG 截图和 MP4 录屏，查看录制时长和文件大小。 |
| 调整画质 | 可选流畅、均衡、高清。无线智能画质默认关闭，开启后会根据连接响应调整档位，录屏时暂停调档。 |
| 临时隐藏 | 用快捷键隐藏投屏，也可从托盘恢复。隐藏期间录屏和传输仍会继续。 |

| 深色控制台 | 投屏与控制 |
| --- | --- |
| ![深色模式下的投屏控制台](docs/images/Console.png) | ![画质、窗口和工具栏设置](docs/images/Settings.png) |

以上截图均来自模拟设备。界面支持浅色、深色和跟随系统。

## 快速开始

本仓库提供源码。准备一台装有 .NET Framework 4.8 和 [WebView2 运行时](https://developer.microsoft.com/microsoft-edge/webview2/) 的 64 位 Windows 电脑。下载 [scrcpy 4.1 Windows x64 发行包](https://github.com/Genymobile/scrcpy/releases/tag/v4.1) 并解压。

在 PowerShell 里运行以下命令，将示例中的目录替换为解压后**包含 `scrcpy.exe`** 的文件夹。

```powershell
git clone https://github.com/chiguire1977/MirrorDock.git
Set-Location MirrorDock
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -ScrcpyDir "C:\Apps\scrcpy-win64-v4.1"
.\dist\ScrcpyLauncher.exe
```

构建脚本使用 Windows 的 .NET Framework 编译器。若本机没有指定版本的 WebView2 SDK，脚本会从 NuGet 下载并校验依赖。运行文件放在 `dist\`，请保留整个目录。只编译源码时可省略 `-ScrcpyDir`，实际投屏仍需 scrcpy 和 ADB。

## 连接手机

- **USB**　打开手机的开发者选项和 USB 调试，用数据线连接电脑。在手机上允许调试，再点「USB 连接 → 已允许，检测设备」。
- **无线**　将电脑和手机接入同一可信网络。在手机的「无线调试」里选择「使用配对码配对设备」，把弹窗地址和六位码填进「无线配对」。如需手动连接，使用无线调试主页的连接端口，两个端口可能不同。

选择设备和画质后点「开始投屏」。双击系统托盘图标，可重新打开控制台。

## 快捷键

投屏期间生效。在「设置 → 快捷键」中点击输入框可重新绑定，按退格键可清除。

| 默认组合 | 功能 |
| --- | --- |
| `Ctrl + Alt + F8` | 隐藏或恢复投屏 |
| `Ctrl + Alt + F9` | 显示或隐藏控制台 |
| `Ctrl + Alt + F10` | 截图到电脑 |
| `Ctrl + Alt + F11` | 请求开始或停止录屏 |

切换录屏需要重启投屏进程，操作前会弹窗确认。剪贴板历史默认关闭，开启后仅在内存中保存最近 20 条短文本。

## 开发与验证

- [使用说明、可选图片剪贴板组件、测试命令及验证范围](docs/guide.md)
- [Windows 源码](src/) · [Android 图片剪贴板助手](android/ClipImg.java) · [测试代码](tests/)

MirrorDock 独立于 scrcpy 上游项目。仓库不包含 scrcpy、ADB 或 WebView2 的运行二进制文件。相关组件遵循各自的许可条款。
