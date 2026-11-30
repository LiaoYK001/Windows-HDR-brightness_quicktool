# HDR 亮度快捷工具

在 Windows 11 上快速调节 HDR 屏幕的 **SDR 内容亮度**。滑块控制 Windows「设置 → 系统 → 屏幕 → HDR」中的同一项设置，适合 HDR 常开时调节桌面、浏览器和其他 SDR 内容的显示亮度。

## 使用

1. 为要调节的屏幕开启 Windows HDR。
2. 从 [GitHub Releases](https://github.com/LiaoYK001/Windows-HDR-brightness_quicktool/releases) 下载与系统架构匹配的 `win-x64` 或 `win-arm64` ZIP，解压并运行 `HdrBrightness.exe`。发行包自带 .NET 运行时，可用普通用户权限运行。
3. 只有一块 HDR 屏幕时会自动选中。多屏时从列表选择，程序会记住上次明确选择的屏幕。HDR 未开启的屏幕也会列出，开启后点击「刷新」即可调节。
4. 拖动滑块，或用两侧的按钮以 5 个百分点为步长调节。关闭窗口后，从系统托盘重新打开，或再次运行 EXE 唤出窗口。用面板或托盘菜单中的「退出」结束程序。

界面跟随 Windows 浅色、深色和高对比度设置。系统允许透明效果时，窗口使用 Mica 背景。

### 全局快捷键

默认关闭。启用后即使面板隐藏在系统托盘，也能调节选中屏幕。

| 快捷键 | 操作 |
| --- | --- |
| `Ctrl + Alt + B` | 打开面板 |
| `Ctrl + Alt + Page Up` | 增加 5 个百分点 |
| `Ctrl + Alt + Page Down` | 减少 5 个百分点 |

如需随登录启动，把程序的快捷方式放进 `shell:startup`，并在快捷方式目标的 EXE 路径后附加 `--tray`，启动时便会直接进入托盘。

## 兼容性

- 目标系统为 Windows 11 22H2 及更新版本。显示器必须在当前桌面会话中处于活动状态。
- 亮度是 SDR 参考白电平，滑块范围为 0–100%，对应 80–480 尼特的参考值。面板的实际亮度取决于显示器和系统。
- 调节目标是 SDR 内容的参考白电平。显示器背光、HDR 峰值亮度和 HDR 开关由 Windows 或显示器另行控制。
- 写入调用 Windows 的未公开接口，系统或驱动更新可能影响兼容性。遇到错误时请附上 Windows 版本、显示器型号、HDR 开关状态以及界面错误码。[提交问题](https://github.com/LiaoYK001/Windows-HDR-brightness_quicktool/issues/new/choose)

## 从源码构建

构建需要 Windows 和 .NET 10 SDK。[下载 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

```powershell
dotnet build src/HdrBrightness/HdrBrightness.csproj -c Release
dotnet run --project src/HdrBrightness/HdrBrightness.csproj
```

使用 PowerShell 7.3 或更新版本打包，默认生成 x64 和 ARM64。

```powershell
pwsh -File scripts/Package.ps1
```

ZIP 输出到 `artifacts/`。GitHub Actions 在推送到 `main` 或发起拉取请求时构建。推送 `v*` 版本标签会打包并创建预发行版，版本号须与项目文件一致。

## 实现参考

- 使用 Windows 显示配置 API 枚举活动屏幕并读取 SDR 白电平。[QueryDisplayConfig](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-querydisplayconfig)、[SDR 白电平结构](https://learn.microsoft.com/windows/win32/api/wingdi/ns-wingdi-displayconfig_sdr_white_level)
- SDR 白电平写入参考开源工具公开的调用方式，应用通过 C# 直接调用。[ledoge/set_sdrwhite](https://github.com/ledoge/set_maxtml/blob/master/main_sdrwhite.c)
- 现有项目也提供了可参考的托盘交互和亮度控制实现。[SDR Brightness For Windows](https://github.com/Black-Boom/SDR-Brightness-For-Windows)、[HDR Toolbox](https://github.com/tyth66/hdr-toolbox)

## 许可证

[MIT](LICENSE)
