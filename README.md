# PPTBoard

WPS 演示 / Microsoft PowerPoint 放映浮层白板（v1.0.0）。在幻灯片放映时于底部浮出希沃风格 8 键圆角控制 dock，支持原生水彩笔（`Ctrl+P`）、希沃白板 5 浅色卡片式 `画笔设置`、课堂小工具（`⋯`：图形绘制、时分秒滚轮计时器 + 自研倒计时蜂鸣、随机抽号/拖入姓名表点名 + WinTTS 朗读）、白色触控画板多点书写、精细胶囊擦除、撤销、滑动清空、页面缩略图管理、离线手写算式求解（Pix2Text-ONNX + WpfMath LaTeX 排版与一键转公式）及放映翻页控制。默认画笔颜色为**红色**（`#FFE53935`），默认最小档粗细 `3px`。

## 环境

- Windows 10 x64（目标：1920×1080 触控教学一体机，100%/125%/150% DPI）
- WPS 演示（`wpp.exe`）或 Microsoft PowerPoint（`POWERPNT.EXE`）
- 自包含 `win-x64` 发布（仅保留 `zh-Hans;en` 资源），目标机无需安装 .NET 运行时

## 目录

    src/PPTBoard.Core      布局公式、颜色数学、主题常量、接口契约（无 WPF）
    src/PPTBoard.Ink       笔迹模型、多指引擎、整笔擦除、撤销、页面管理（无 WPF）
    src/PPTBoard.Wps       WPS / PowerPoint COM 桥、ROT 回退与窗口探测（无 WPF）
    src/PPTBoard.App       WPF 浮层（Plan A Stylus/Touch/Mouse 白板输入）
    src/watcher            纯 Win32 C 监听器（轮询 wpp.exe / POWERPNT.EXE）
    tools/PPTBoard.Render  离屏渲染、`--selftest` 与 `--com` 探测
    tools/verify.ps1       目标机只读自检脚本
    installer/             Setup.cs（主安装器）、Uninstall.cs、setup.nsi（备用）
    tests/                 xunit 单元测试

## 构建与打包

    powershell -ExecutionPolicy Bypass -File build/build.ps1

产物：
- `artifacts/PPTBoard-1.0.0-win-x64.zip`
- `artifacts/PPTBoard-1.0.0-setup.exe`

## 安装

双击运行 `PPTBoard-1.0.0-setup.exe`（无需管理员权限，安装至 `%LOCALAPPDATA%\PPTBoard`，自动写入 HKCU 开机自启与卸载项并启动监听器）。

静默安装：`PPTBoard-1.0.0-setup.exe /S`

## 验证

    dotnet test PPTBoard.slnx
    dotnet run --project tools/PPTBoard.Render -- artifacts/render
    dotnet run --project tools/PPTBoard.Render -- --selftest
    dotnet run --project tools/PPTBoard.Render -- --com
    artifacts\PPTBoard\PPTBoardWatcher.exe /verify

## 仓库与暂存

- GitHub：https://github.com/shuixinggangzheng/pptboard
- 暂存：`F:\PPTBoard\dist\PPTBoard-1.0.0-setup.exe`、`F:\PPTBoard\dist\PPTBoard-1.0.0-win-x64.zip`

## 许可证

MIT
