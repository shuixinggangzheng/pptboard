# PPTBoard COM 探测报告

- 实测时间：2026-12-26 19:41（CST）
- 实测设备：希沃一体机 `DESKTOP-E2G3DOF`（Windows 10 教育版 1903 `10.0.18362`，1920×1080，DPI 144 / 150%，DIP `1280×720`）
- 宿主程序：WPS Office `12.1.0.30321`（`wpp.exe`，COM 报告 `Name=Microsoft PowerPoint Version=12.0`）
- 测试会话：`seewo` 交互式 Session 1

## `WpsProbe.ps1 -TestNav -TestPointer` 实测结果

| ProgID | Attached | SlideShowWindows.Count | HWND | Slides / Pos | Next / Previous | PointerType 2 / 1 |
|---|---|---:|---|---:|---|---|
| `PowerPoint.Application` | True（WPS 兼容注册） | 1 | 空（由 `ShowWindowProbe` 兜底） | 3 / 1 | `Next -> 2`, `Previous -> 1` | 设 2 回读 2；设 1 回读 1 |
| `KWPP.Application` | True | 1 | 空（由 `ShowWindowProbe` 兜底） | 3 / 1 | `Next -> 2`, `Previous -> 1` | 设 2 回读 2；设 1 回读 1 |

## 补充实测：圆珠笔 vs 原生水彩笔（WPS 12.1）

| 激活方式 | 回读 PointerType | 实测线宽（1080p 像素） | 中心 RGB（设红/设蓝） |
|---|---:|---:|---|
| `PointerType = 2` | 2 | **2 px**（圆珠笔） | `(237,122,120)` |
| `Ctrl+P` | 2 | **4 px**（原生水彩笔） | 红 `(231,72,69)` / 蓝 `(48,145,231)`（前后设色均保持 4px） |
| `Ctrl+I` | 2 | **20 px**（荧光笔） | `(229,57,53)` |

## 备注

- 在该机 WPS 12.1 上 `PowerPoint.Application` 与 `KWPP.Application` 均附着到同一 WPS 实例。
- `SlideShowWindow.HWND` 返回空值，因此 `SendEraserShortcut()` 等路径依赖 `ShowWindowProbe.FindSlideshowWindow()` 兜底定位放映窗口。
- `PointerType` 设置 `2`（笔）和 `1`（箭头）均成功并正确回读。
