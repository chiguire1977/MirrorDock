# MirrorDock 使用与测试说明

[返回项目首页](../README.md)

## 投屏和传输

- 双击托盘图标打开控制台。工具栏隐藏后，靠近它原来所在的窗口边缘即可唤回。置顶按钮位于工具栏。
- 在主页点「改名」设置设备别名。点「已记住」选择旧设备或忘记记录。忘记记录不会撤销手机端的调试授权。使用「转无线」会开启手机的 ADB TCP 5555，请仅在可信网络使用。
- 无线智能画质以所选档位为上限，参考 ADB 响应时间调整。调档会重启投屏，期间可能短暂黑屏。
- 相册按修改时间排序，每页 15 张。按住 Ctrl 或 Shift 多选，支持跨页下载。部分大图和不支持的编码只显示占位图，仍可下载原文件。
- 手机文件页默认打开 Download。上传时跳过同名文件，下载时自动改名。拖出文件时需先下载到临时目录，按住鼠标等待，或在提示准备就绪后再拖一次。关闭传输窗口时会尝试清理拖出缓存。请在传输完成后再结束投屏。
- 截图保存在 Windows 的「图片 / scrcpy」，录屏保存在「视频 / scrcpy」。断线后恢复录屏会新建文件。

![无线配对示例，使用模拟地址](images/Pair.png)

## 剪贴板和隐私

「设置 → 常规」可开启短文本历史。仅记录投屏期间电脑剪贴板中的短文本，每条上限 4096 个字符。关闭该功能或退出工具栏会清空记录。复制敏感信息前请关闭历史。传图写回电脑前会检查剪贴板序号。

设备标识摘要、地址、窗口布局、配置和运行日志保存在应用目录。WebView2 用户数据位于当前用户的本地应用数据目录。反馈问题时请使用脱敏信息，避免上传整个运行目录。

### 可选的 Android 图片剪贴板助手

向手机相册发送图片可以直接使用。若还希望上传后把图片放进手机剪贴板，可用 JDK 和 Android Build Tools 中的 D8 编译 [ClipImg.java](../android/ClipImg.java)。在仓库根目录运行，确保 `javac` 和 `d8` 在 PATH 中。

```powershell
New-Item -ItemType Directory -Force .\dist\clip-build | Out-Null
javac -encoding UTF-8 -source 8 -target 8 -d .\dist\clip-build .\android\ClipImg.java
d8 --min-api 23 --output .\dist\clip-build .\dist\clip-build\ClipImg.class
Copy-Item .\dist\clip-build\classes.dex .\dist\clipimg.dex
```

发送图片时工具栏会把该助手推到手机临时目录并调用。兼容性取决于 Android 版本和厂商权限。若写入剪贴板失败，可在手机相册的 Pictures/Scrcpy 中选取已上传的图片。

## 开发和测试

[构建脚本](../build.ps1) 将图标和界面素材编入程序。WebView2 SDK 固定为 `1.0.4258.31`。执行模拟测试前请退出正在使用的投屏程序。以下命令均在仓库根目录运行。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\rules.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\verify.ps1
```

第一项覆盖配置迁移、剪贴板规则、多设备身份、超时与文件列表刷新。第二项使用模拟 ADB 和投屏进程，检查配对流程、UI 布局、快捷键、隐私切换、工具栏和断线重连，截图保存在 `tests\bin\`。

### 可选真机测试

使用 [快速开始](../README.md#快速开始) 的完整构建方式。先用 `dist\ScrcpyLauncher.exe` 成功投屏一次以记住设备，退出投屏并确认只有该手机在线。测试要求设备身份与本地记录一致。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\phone.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\storage.ps1
```

投屏测试会短时启动无音频、无控制的真实投屏，并检查隐藏与恢复。文件测试会读取媒体索引，在手机 Download 下创建带随机标识的测试目录，传输合成图片并在结束时清理。

### 已验证范围

整理前的 V23 在一台 Android 13 无线手机上验证过投屏、隐藏与恢复、缩略图、同名保护、新建文件夹、重命名、程序模拟拖入上传和多选下载字节比对。整理后的仓库已通过 Windows 编译和上述两项模拟测试。物理多屏切换、真实弱网调档、长时间录屏、鼠标拖出到资源管理器及不同厂商的图片剪贴板兼容性仍需实机验证。
