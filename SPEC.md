# PPTBoard 1.0.0 规格说明

## 1. 目标与边界

- 面向 Windows 10 x64 1920×1080 多点触控教学一体机（支持 100%/125%/150% DPI 缩放）。
- 兼容 WPS 演示（`wpp.exe`）与 Microsoft PowerPoint（`POWERPNT.EXE`）。
- 基于 .NET 10 + WPF（自包含 `win-x64`）与纯 Win32 C watcher，不引入第三方 UI 或绘图库。
- `PPTBoard.Core` 与 `PPTBoard.Ink` 零 WPF 依赖，可独立单测。
- 本版本（1.0.0）正式集齐希沃风格 8 键圆角主 dock（含倒数第二键 `⋯` 课堂小工具）、希沃白板 5 浅色卡片式 `画笔设置` 调色面板、原生水彩笔（`Ctrl+P`）、希沃白板笔手感、全窗口原生触控加固、精细胶囊擦除、离线 `Pix2Text-ONNX` 数学笔记与 `WpfMath` LaTeX 排版。

## 2. 界面与布局（1920×1080 基准）

| 组件 | 尺寸 / 位置 | 说明 |
|---|---|---|
| 主 dock（希沃风格） | `376×40`，底部居中 | 指针（默认激活高亮）、上一页、下一页、水彩笔（带当前颜色条；再次点击调色 / 长按切换）、橡皮、画板、`⋯` 小工具（倒数第二键，放映与画板均常亮）、结束放映（8×40px，间距 4，左右内边距 14）；整条 dock 按最近按钮映射点击 |
| 白色画板 | `1664×984`，顶部滑入 | 左右留白各 128（按比例缩放）；不透明白底；滑入 260ms / 收起 220ms；点留白收起不清空 |
| 灰条 | 高 `56` | 撤销、橡皮、清空、页面框（上一页 / 页码 / 下一页：常亮可用，末页点击新建空白页）、收起 |
| 画笔 dock | `666×56`，画板下方居中 | 预设色（红/蓝/黑）+ 调色按钮；五档粗细（3/6/10/16/24，默认最小档 3）+ 1–32 无级滑杆 |
| 颜色面板（希沃白板 5 浅色卡片） | `340×328`（展开 `340×588`），笔按钮上方居中 | `画笔设置` 标题 + 实时笔触圆点/像素徽章；5 档粗细圆点预设（`3/6/10/16/24`）+ 无级滑杆；2×6 经典教学 12 色板；可折叠 `更多颜色 ▾`（HSV 色相环 + 明度 + 不透明度） |
| 小工具菜单（希沃风格） | `264×224`，`⋯` 按钮上方居中 | 2×2 浅色徽章卡片：`图形绘制`（打开画板顶部几何工具条：直线/箭头/矩形/椭圆/三角形/坐标）、`计时器`（`340×232` 可拖动，倒计时/正计时 + 预设 + ±1分/±10秒 + 到点提醒）、`聚光灯`（全屏暗幕 + 可拖动圆形透光圈 + 缩放/更暗/关闭）、`随机抽号`（`300×224` 可拖动，`1~N` 不放回滚动抽号） |
| 清空滑条 | `300×56` | 向右滑到 85% 触发清空本页 |
| 页面菜单 | 宽 `320`，右侧贴边 | 2 列缩略图、新建页、二次确认删除当前页、收起 |
| 笔长按二级菜单 | `148×176` | 长按主 dock 笔 500ms 弹出：水彩笔 / 橡皮 / 箭头 / 颜色（画板打开时禁用） |
| 加载圆盘 | `120×120`，居中 | 仅在启动瞬间已有真实放映时显示 |

## 3. 默认画笔与希沃手感

- 默认颜色：红色 `#FFE53935`；默认粗细：最小档 `3` DIP（`PenStyle.Default = new(InkColor.Red, 3)`）。
- 预设颜色顺序：红（`#FFE53935`）、蓝（`#FF1E88E5`）、黑（`#FF000000`）。
- 原生放映水彩笔：WPS 实测 `PointerType=2` 为 2px 圆珠笔，而官方快捷键 `Ctrl+P` 为 4px 原生水彩笔且前后设色均保持 4px；`SendPenShortcut()` 发送 `Ctrl+P`（失败回退 `PointerType=2`），再设 `PointerColor.RGB`。
- 白板笔手感（`SeewoStrokeGeometry`）：红外触控去抖平滑（过滤 `<0.75` DIP 抖动、速度自适应 EMA）、速度与压感动态线宽、中点二次贝塞尔插值以及起笔/收笔笔锋收尖。

## 4. 白板输入与全窗口触控加固（0.1.2 方案 A+）

- 保持 WPF 默认 legacy 输入栈，**不开启** `EnablePointerSupport`，无 `WM_POINTER` 钩子。
- **全局禁用 Windows 10 触摸手势干扰**：`OverlayWindow` 构造关闭 `IsPressAndHoldEnabled`、`IsFlicksEnabled`、`IsTapFeedbackEnabled`、`IsTouchFeedbackEnabled`，消除 100–250ms 按住延迟、长按圆环与 flick 干扰。
- `OverlayWindow` 直接拦截并处理全部浮层内 `ButtonBase` 与 `Slider` 的原生 `Touch*` / `Stylus*` 事件（24 DIP 手指防滑容差、按下前先备份/恢复透明度、`ScrollViewer` 竖向滚动防误触、拦截合成提升鼠标事件防双触发），彻底绕过 `WS_EX_NOACTIVATE` 下脆弱的触控转鼠标提升链。
  - `BoardWindow`：同时接入 `Stylus*`（跳过 `TabletDeviceType.Touch`）、`Touch*`、`Mouse*`；拦截 `MathPopup` 与按钮来源事件防止穿透误画；`Lost*Capture` 改为提交笔迹防止滑出边缘丢笔；pointerId 分域隔离（笔 `0x10000|id`、触摸 `0x20000|id`、鼠标 `0x7FFF`）。
  - `MainDockWindow`、`ClearSliderWindow`、`HueWheel` 均已补齐原生 `Touch*` 与 `Stylus*` 支持。
- **精细擦除（部分笔迹擦除）**：默认橡皮半径 `16` DIP，采用连续胶囊切分算法（密集采样 + 5 步二分边界裁剪 + 碎屑清理），支持多指并发擦除、实时半透明圆形橡皮圈预览、`FineEraseAction` 整拖原子撤销（含 LaTeX 公式恢复）及残缺算式自动清理预览。

## 5. 放映检测与生命周期（0.1.1 + 防抖）

- COM 探测优先 `PowerPoint.Application`，再 `KWPP.Application`，再 ROT 文档 moniker 回退；多实例优先选择有 `SlideShowWindows` 的实例。
- 窗口兜底 `ShowWindowProbe` 按 `wpp` / `POWERPNT` PID 识别，且仅在窗口覆盖显示器并且满足（`WS_CAPTION == 0` 或 `screenClass` 或 WPS 放映标题）时判为放映，避免最大化编辑窗口误判。
- 启动时无放映则不显示 loading 与任何窗口，静默进入 300ms 轮询。
- 放映结束需连续 3 次（约 0.9s）未检测到才确认结束：隐藏 dock、收起画板并 `ResetAll()` 清空白板只留 1 页空白。
- 主 dock 橡皮在画板关闭时发送 `Ctrl+E`（再点发 `PointerType=1` 回箭头）；不自动打开画板。
- 颜色面板打开时 `PopoverCatcherWindow` 使用 `SetWindowRgn(RGN_DIFF)` 挖掉主 dock 矩形，使颜色点再次点击可直接关闭面板。

## 6. C 监听器与安装包

- `PPTBoardWatcher.exe`：单实例互斥、每 500ms 扫描 `wpp.exe` 与 `POWERPNT.EXE`、拉起并崩溃重启最多 3 次、Office 退出后停止浮层并复位计数、按天日志保留 7 天、支持 `/verify`。
- `PPTBoard-1.0.0-setup.exe`：.NET Framework 4.x WinForms 自解压安装器（内嵌 `payload.zip`），支持 `/S` 静默、原地升级、HKCU 自启与卸载项、日志 `%TEMP%\PPTBoardSetup.log`。

## 7. 数学笔记（离线手写公式 ONNX 求解 + LaTeX 排版）

- **主通道（`Pix2Text-ONNX`）**：内置量化版 **Pix2Text MFR INT8**（`allahurodrigues/pix2text-mfr-int8-kv`）离线 ONNX 模型（`Assets\MathOcr\encoder_model_quantized.onnx` 23.9 MB、`decoder_model_quantized.onnx` 9.3 MB、`tokenizer.json`），随包携带 `onnxruntime.dll` 与 MSVC x64 CRT DLL（`msvcp140*.dll`、`vcruntime140*.dll`）。
  - 纯 C# 离屏抗锯齿笔迹光栅化（384×384 等比留白、分数/根号自适应细线宽）+ 单次编码多候选解码：花括号栈状态机严格约束 `\frac{A}{B}`、`\sqrt{A}`、幂次 `^{E}` 与括号平衡，**独立分离 `allowFrac` 与 `allowSqrt`**（避免纯根号算式误生 `\frac`），按全词表 `log-softmax` 置信度择优。
- **多行隔离与复杂结构闭合**：`MathStrokeAnalyzer.DetectTrailingEquals` 支持轻量/微弯 `=` 识别、预排除旧 `=` 对、收紧分数垂直闭合容差（防止上下堆叠分数行串行）并做根号顶棚闭合；`HasFractionBar` / `HasRadicalStroke` 提供独立几何提示。
- **LaTeX 排版与符号化答案（`WpfMath 2.1.0`）**：
  - `MathEvaluator.FormatAnswerLatex`：自动化简分数答案（如 `1/2+1/3` → `\frac{5}{6}`）与简单根式答案（如 `√2×√3` → `\sqrt{6}`、`√2+√2` → `2\sqrt{2}`）；`FormatLatexForDisplay` 清洗模型输出供 LaTeX 渲染。
  - **悬浮胶囊**：`FormulaControl` 渲染标准 LaTeX 公式 + **`转公式` / `采纳` / `×`**。
  - **白板画布**：`InkLayer` 使用 `WpfMath` `RenderTo`（`TranslateTransform` 像素定位）直接绘制半透明预览/实色答案；点击 **`转公式`** 可将手写算式整行替换为标准 LaTeX 公式（支持撤销还原笔迹与橡皮擦除）。
- **兜底通道**：递归分数切分 ONNX 识别 → `Windows.UI.Input.Inking.InkRecognizerContainer`（WinInk 按簇识别）→ `Windows.Media.Ocr.OcrEngine`（WinOCR 整行识别）。
- 交互：写下末尾 `=` 停笔 `450ms` 自动弹出预览；底栏 `fx 算式` 开关随时启停；擦除/撤销算式笔画自动清除对应答案。
