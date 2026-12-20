# PPTBoard 进度与验收状态

更新：2026-12-20（0.1.5 放映水彩笔覆盖层，取代原生笔）

## 已实现

- 模块化解决方案：Core（布局/主题/接口）、Ink（多指笔迹、撤销、擦除）、Wps（WPS/PowerPoint COM）、App（WPF 浮层）、watcher（C）
- 主 dock：288×40，贴屏幕底居中；颜色点 / 上一页 / 下一页 / 笔 / 画板 / 结束放映
- 画板：1664×984（1920×1080 基准），滑入滑出、灰条撤销/橡皮/收起、页面框
- 画笔 dock：5 预设色 + 自定义色盘、5 档粗细 + 无级滑杆；画板与放映覆盖层共用水彩笔笔触（半透明湿边、叠色加深、笔触平滑）
- 颜色面板：色相环 + 明度 + 不透明度
- 滑动清空本页
- 右侧页面菜单：2 列缩略图、新建页、删除页（二次确认）、收起
- WPS / PowerPoint 桥接：PowerPoint.Application / KWPP.Application，GetActiveObject + ROT 兜底，优先选正在放映的实例
- C 监听器：轮询 wpp.exe / POWERPNT.EXE、单实例、崩溃重启 3 次、日志按天保留 7 天
- install.bat / uninstall.bat / build.ps1 / 自包含 x64 打包
- 离屏渲染工具（不弹窗、不碰鼠标）
- 目标机自检脚本 tools/verify.ps1

## 验证证据

| 项 | 方式 | 结果 |
|---|---|---|
| 布局/颜色公式 | xunit 8 项 | 通过 |
| 多指/撤销/擦除/翻页/删页 | xunit 16 项 | 通过 |
| WPS COM 能力 | probe/WpsProbe.ps1 真机放映 | 全部通过（见 probe/REPORT.md） |
| 桥接连接 | PPTBoard.Render --com | attached=True, slides=3 |
| UI 接线 | PPTBoard.Render --selftest | 11 项 PASS |
| 安装/卸载 | 临时 LOCALAPPDATA | 文件、HKCU Run、watcher 启动、卸载清理通过 |
| 监听器重启 | 假 wpp.exe + GUI stub | 重启 1/3、2/3、3/3；WPS 退出后复位并重新拉起 |
| 视觉 | 离屏渲染 | dock / board / pen-dock / color-panel / page-menu / loading |
| 打包 | build.ps1 | PPTBoard-0.1.0-win-x64.zip（60 MB） |

## 验收清单状态

| # | 项 | 状态 |
|---|---|---|
| 1 | 安装/自启/loading | 安装/自启/卸载已验（临时目录）；loading 已验 |
| 2 | 监听器拾取 WPS/PPT | /verify 与假进程测试通过；真机端到端待验 |
| 3 | 放映→dock / Esc→隐藏 | 代码完成；隐藏桌面的 COM/ROT 隔离，无法在沙盒验 |
| 4 | dock 控件/置灰/长按笔 | 已实现；UI 自测通过 |
| 5 | 画板滑入/留白收起 | 已在桌面验证过 |
| 6 | 4 指同时书写 | 引擎单测通过；真机多点触控待验（开发机无触摸屏） |
| 7 | 橡皮/滑动清空/撤销 | 整笔擦与撤销已验；清空滑条逻辑完成 |
| 8 | 页面/缩略图/删除 | 已实现并离屏渲染；删页索引 bug 已修 |
| 9 | 点击穿透 | 画板打开时留白收板已验；dock 外无窗口 |
| 10 | 焦点不抢 | NOACTIVATE 已设；真机键盘待验 |
| 11 | WPS/PPT 退出→浮层退出 | 代码完成；待端到端 |
| 12 | 崩溃重启 | 假进程验证通过 |
| 13 | 日志 | 已验 |
| 14 | 卸载 | 已验 |
| 15 | DPI/置顶 | 125% 布局已验；放映置顶待验 |

## 沙盒测试的边界

隐藏桌面（CreateDesktop）里 WPS 能起放映，浮层也能启动、连上 COM，
但 ROT 里的演示文稿在跨桌面时不可见（bridge diag: rotDocs:0），
所以 dock 无法在沙盒里被拉起。默认桌面上 --com 能连到 3 页文档。
第 3/6/10/11/15 项需要在真实桌面或一体机上验。

## 交付

- GitHub 公开仓库：https://github.com/shuixinggangzheng/pptboard（public，MIT）
- F:\PPTBoard 已暂存：source/ + dist/PPTBoard-0.1.0-win-x64.zip + STATUS/SPEC/README
- 验收完成后更新最终版本号与发布包

## 用户反馈修复（2026-11-07）

1. 结束放映后再次放映 dock 不出现 → ShowDock 时清除残留的 Opacity 动画再淡入；隐藏完成后显式清零。离屏桌面验证：隐藏→再次显示后 visible=True、opacity=1。
2. 主 dock 没有橡皮 → 新增橡皮按钮，dock 288→332；点橡皮打开画板并进入擦除态，再点回画笔；选颜色/粗细自动回画笔。
3. 颜色面板点框外不能关闭 → 新增全屏 PopoverCatcher，点面板外任意位置关闭；Win32 z-order 验证 hitPanel=面板、hitOutside=catcher。
4. 预设颜色改为红/蓝/黑三个。

## 用户反馈修复（第二轮）

5. 主 dock 点橡皮不再打开白板：画板开着时切白板橡皮，关着时切放映原生橡皮（3/1），互不干扰。
6. 颜色预设：画笔 dock 和颜色面板顶部都提供红/蓝/黑三个预设；颜色面板打开时按当前色正确显示明度（黑=0%、白=100%）。
7. 不透明度滑条被裁掉：颜色面板 420→500，滑条区域加大，轨道提亮。
8. 按钮点击面积：dock 保持 40px 视觉，按最近按钮映射到整条 dock；间隙/内边距也能点中。

## 用户反馈修复（第三轮）

9. 未打开白板时 dock 橡皮无法擦 PPT 笔迹、点击反而翻页：WPS 的 COM 没有橡皮指针类型（官方 PointerType 只有 Arrow/Pen/AutoArrow/None/AlwaysHidden），设 3 会退回自动箭头，点击就翻页。改为发送 WPS 官方放映快捷键 Ctrl+E（PowerPoint 同理）；再点一次用 PointerType=1 回箭头。已确认 WPS 学堂文档：Ctrl+P 绘图笔、Ctrl+E 擦除屏幕绘图。

## 用户反馈修复（第四轮）

10. 颜色面板：再点主 dock 颜色点即关闭（面板可见时 ColorRequested 直接 Hide；全屏点击层也仍可用）。
11. 画板与放映界面互斥：画板打开时先把原生笔/橡皮复位为箭头，dock 的笔/橡皮只控制白板工具（笔按钮不再置灰），长按笔的原生菜单禁用；上一页/下一页/结束放映仍置灰。关闭画板后恢复按放映能力启用。

## 用户反馈修复（第五轮）

12. 退出放映时清空白板笔迹：PollShow 检测到放映从运行变停止时，CloseBoard + InkDocument.ResetAll（只留一页空白）；再次放映从空白页开始。新增 ResetAll 单测（17 项 Ink 测试通过）。
13. 再点 dock 颜色点关闭面板：给全屏点击层用 SetWindowRgn 挖掉主 dock 矩形，颜色点恢复可点；ColorRequested 在面板可见时直接 Hide。隐藏桌面验证：hitDock=主 dock（不是点击层）、面板打开后 Toggle → visible=False。

## 用户反馈修复（第六轮）

14. PowerPoint 里等一会 dock 消失：COM 在 Office 忙时可能短暂掉线，单次 PollShow=false 就把 dock 淡出。修复：
    - ShowWindowProbe 改为按进程名 wpp/POWERPNT 查找全屏窗口（类名/标题变化也能认），COM 掉线时窗口兜底保底；
    - PollShow 连续 3 次（约 0.9s）检测不到才确认结束并隐藏，单次抖动不再闪掉 dock。
    - 用 FakeSlideshowBridge 在隐藏桌面跑了 12s 生命周期：0.6s 的假掉线没有隐藏，9s 后连续 3 次才 HideDock 并清空白板。

## 验收确认

用户于 2026-11-07 实测后确认“ok 没问题了”，核心链路（放映→dock、画板、笔/橡皮、颜色、页面、退出清空、长等待 dock 稳定）通过。

## 安装包

- `PPTBoard-0.1.5-setup.exe`（.NET Framework WinForms，无管理员，写入 HKCU 自启 + 应用卸载项）
- 已在本机静默安装/卸载各验证一次；当前本机为 setup 安装态。
- 开发机上的 WPS Office 已按要求卸载（安装目录、自启项、卸载项、COM 类、快捷方式、设置项），`%LOCALAPPDATA%\Kingsoft\WPS Cloud Files` 用户云缓存保留。

## 0.1.2 白板笔/触摸失效修复（2026-11-16）

依据外部报告《PPTBoard-白板笔失效-调查与修复报告》，选择方案 A（WPF Stylus/Touch/Mouse，客户端 DIP）而不是方案 B（启用进程级 Pointer Stack）：

- 方案 B 会改变整个进程的输入模型，dock 长按、色相环、PopoverCatcher、WPS 前台交互都要回归，而且仍要补 P1-1/P1-2；方案 A 只改白板输入适配层，风险面最小。
- 根因：白板把 e.StylusDevice != null 的鼠标提升事件丢弃，而 WPF 默认 legacy 输入栈下 WM_POINTER 收不到，两条通道同时失效。
- 改动：
  - BoardWindow.xaml.cs：接 StylusDown/Move/Up/LostStylusCapture、TouchDown/Move/Up/LostTouchCapture、鼠标兜底；坐标全部用 GetPosition/GetStylusPoints/GetTouchPoint 的客户区 DIP；pointerId 用 0x10000|StylusDevice.Id、0x20000|TouchDevice.Id、0x7FFF 隔离；Stylus/Touch 各自 capture，丢失时 cancel；删除 WM_POINTER 钩子；DrawingHeight 改用 Ink.ActualHeight；每类输入加 down/up 日志。
  - BoardWindow.xaml：InkLayer ClipToBounds="True"。
- 验证：dotnet build 0 警告 0 错误；Core 8 + Ink 17 单测通过；--selftest 通过。开发机无触摸屏/笔，真机多点触控仍需按报告 8.2 在一体机上验（落点、长划线、四指、笔手混用、橡皮、弹层、灰条、100/125/150%、长按笔、4:3/16:9）。
- 版本 0.1.2，setup/zip 重新打包。

## 0.1.1（只在放映时显示 dock）

- 编辑/最大化的 PowerPoint 窗口也有屏幕大小，之前的“按进程找全屏窗口”会误判成放映；现在要求放映窗口无标题栏（WS_CAPTION=0）或类名明确是 screenClass / WPS 放映窗。
- 启动时如果没有正在放映，不显示 loading、不创建可见窗口；等 F5 放映后再显示 dock。
- 版本 0.1.1，setup/zip 重新打包。

## 0.1.3 默认颜色改为红色（2026-11-20）

- PenStyle.Default 从黑色改为红色；主 dock 颜色点初始填充改为红色。
- 受影响的默认落笔、主 dock 色点、画笔 dock 选中态、颜色面板初始色、原生笔颜色都随 PenStyle.Default 走。
- 单测 InkEngine 默认颜色断言同步改为 Red；版本 0.1.3，setup/zip 重新打包。

## 0.1.4 圆珠笔改为水彩笔（2026-12-20）

- 画板笔迹从实心圆珠笔改为水彩笔：`WatercolorProfile` 定义 18 层由外向内渐浓的半透明笔触（外层湿边为标称笔宽 1.6 倍，中心叠到约 69% 不透明度）；`WatercolorPainter` 负责实时绘制、低透明度深色颜料沉积和相邻点中点二次贝塞尔平滑；多条笔触重叠自然加深。
- 颜色/粗细/透明度仍在落笔瞬间固化；alpha=0 不绘制；页面缩略图共用同一水彩画法。
- 笔迹 `Bounds` 与橡皮命中范围按外层湿边扩大（`PenStyle.Width × 1.6`），避免擦不到湿边。
- UI 文案：长按笔二级菜单「笔」→「水彩笔」；主 dock 笔按钮提示改为「水彩笔（画板）/ 原生笔（放映）」。
- 测试：Core 11 + Ink 19 共 30 项通过；`--selftest` 16 项通过（新增水彩中心半透明/湿边更淡/边界外纯白/重叠加深 4 项）；离屏渲染 `artifacts/watercolor-preview/watercolor-demo.png`（样张）与 `board.png` 已检查。开发机无触摸屏，真机多点书写仍需在一体机复测。
- 版本 0.1.4，setup/zip 重新打包。

## 0.1.5 原生笔改为水彩笔覆盖层（2026-12-20）

- 主 dock 的笔不再调用 WPS/PowerPoint 原生笔（`SetNativePen/SetNativePointer(2)/SetNativePenColor`）；改由新的全屏透明 `SlideshowInkWindow` 承载放映水彩批注，位于主 dock/弹层之下。
- 拿起：覆盖层显示并去掉 `WS_EX_TRANSPARENT`，接受 Stylus/Touch/Mouse 输入（与画板相同的客户区 DIP、pointerId、capture/lost cancel）；放下：加 `WS_EX_TRANSPARENT` 点击穿透，笔迹保留在当前幻灯片上；空笔迹且放下时覆盖层隐藏。`SetClickThrough` 修改扩展样式后补 `SetWindowPos(SWP_FRAMECHANGED)`。
- 水彩渲染复用 `WatercolorPainter`；`_slideInk` 颜色/粗细随 `_ink.Style` 同步。放映水彩笔不依赖 `NativePenSupported`，笔按钮在放映中始终可用。
- 橡皮：拿起时水彩橡皮/笔互切；放下但已有水彩笔迹时点橡皮重新进入覆盖层橡皮；空白页保留原生 Ctrl+E 橡皮和回箭头逻辑。
- 切页（`CurrentPosition` 变化）清空并放下；连续 3 次检测不到放映时清空并隐藏；打开画板时自动放下覆盖层/原生橡皮，关闭画板后保留笔迹并点击穿透。
- UI：主 dock 笔按钮提示改为「水彩笔」；长按菜单已改为 水彩笔 / 橡皮 / 箭头 / 颜色，并全部走覆盖层或颜色面板。
- 验证：build 0 警告 0 错误；Core 11 + Ink 19 共 30 项单测通过；`--selftest` 18 项通过（新增覆盖层放下时 `WS_EX_TRANSPARENT` 点击穿透、拿起时接收指针 2 项）；`--hostcheck` 9 项通过（覆盖层状态机：拿起/放下/橡皮/颜色同步）；离屏渲染水彩样张保持通过（渲染器未变）。
- 注意：开发机无触摸屏、未在真实 WPS/PowerPoint 放映中自动点击测试；覆盖层 Z 序、点击穿透、Stylus/Touch 输入需在一体机上复测（尤其 150% 缩放、四指、笔手混用）。
- 版本 0.1.5，setup/zip 重新打包。

## 待办

- 一体机 0.1.2 真机验收：Stylus/Touch/多指、150% 落点、长按笔回归（报告 8.2）
- 报告 6 节 P2 #4：白板橡皮二次点击弹“清空滑条”是否改为独立入口（待用户决定）
- 报告 6 节 P2 #5：OverlayWindow.SetClickThrough 死代码清理
