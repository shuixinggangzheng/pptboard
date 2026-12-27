# PPTBoard 1.0.0 进度与验收状态

更新：2026-12-27（更新 **v1.0.0**：新增主 dock 倒数第二键 `⋯` 希沃风格小工具菜单（图形绘制/计时器/聚光灯/随机抽号）与希沃白板 5 浅色卡片式 `画笔设置` 调色面板，保留全部原生触控加固、精细胶囊擦除、离线 Pix2Text ONNX 数学笔记与 WpfMath LaTeX 排版，已部署本机与希沃白板）

## 核心功能

- **希沃风格 8 键主 dock（`376×40`）**：默认蓝色指针 + 笔下颜色条 + 二次点笔调色 + 倒数第二键 **`⋯` 课堂小工具**（放映与画板均常亮）+ 结束放映
- **希沃风格课堂小工具（`OverlayWindow` 原生触控）**：
  - `ToolsMenuWindow`（`264×224`，2×2 浅色徽章卡片）
  - **图形绘制**（`InkShapeKind` + `ShapeStrokeBuilder` + 画板顶部浮动 `ShapeToolbar`）：直线、箭头、矩形、椭圆、三角形、坐标轴；支持实时预览、原子提交/撤销及精细擦除
  - **计时器**（`340×232` 可拖动）：倒计时/正计时切换、1/3/5/10 分预设、±1分/±10秒调节、到 `00:00` 提示音
  - **聚光灯**（全屏暗幕）：触控/笔/鼠标可拖动圆形透光圈，支持缩小/放大/更暗/关闭
  - **随机抽号**（`300×224` 可拖动）：`1~N`（`2..200`）不放回抽号池 + 滚动动画 + 重置
- **希沃白板 5 浅色卡片式 `画笔设置` 面板（`340×328`，展开 `340×588`）**：标题 + 实时笔触圆点/像素徽章、5 档粗细正圆预设（`3/6/10/16/24`）+ 无级滑杆、2×6 经典教学 12 色板、可折叠 `更多颜色 ▾`（HSV 色相环 + 明度 + 不透明度），粗细与画板引擎实时双向同步
- v0.1.0–v0.1.3 完整能力：白色画板（1664×984 基准）、圆角画笔 dock（默认最小档 `3px` 红色 `#FFE53935`）、滑动清空、2 列页面菜单、末页翻页新建空白页
- 原生水彩笔：WPS 实测 `Ctrl+P` 为 4px 原生水彩笔（前后设色均保持 4px），失败回退 `PointerType=2`
- 希沃白板笔手感：`SeewoStrokeGeometry` 速度/压感动态粗细、防抖平滑、中点二次贝塞尔插值与起笔/收笔笔锋
- 全套 R 角圆角 UI：`Theme/RoundedStyles.xaml` 统一覆盖所有窗口与按钮
- **全窗口手指/笔原生触控彻底加固**：`OverlayWindow` 全局关闭 Windows 触摸按住延迟/flick/圆环，并**直接处理全部 `ButtonBase` 与 `Slider` 的原生 `Touch*`/`Stylus*` 事件**（24 DIP 防滑容差、滚动防误触、拦截合成鼠标防双触发），彻底绕过 `WS_EX_NOACTIVATE` 下脆弱的触控转鼠标提升链；`BoardWindow` 保护 `MathPopup`/按钮不穿透、`Lost*Capture` 提交不丢笔；`MainDockWindow`/`ClearSliderWindow`/`HueWheel` 全部补齐原生 `Touch*` 与 `Stylus*`
- **精细擦除（部分笔迹胶囊擦除）**：默认半径 `16` DIP，快速拖动连续切分 + 二分边界裁剪 + 碎屑清理 + 多指并发 + 实时圆形橡皮预览圈 + `FineEraseAction` 原子撤销（含 LaTeX 公式恢复）
- **数学笔记（离线 Pix2Text MFR INT8 ONNX + WpfMath LaTeX 排版）**：
  - `PPTBoard.Ink/MathNotes`：`MathEvaluator`（新增 `FormatAnswerLatex` 自动输出 `\frac{5}{6}` / `\sqrt{6}` / `2\sqrt{2}` 与 `FormatLatexForDisplay`）、`MathStrokeAnalyzer`（轻量/微弯 `=`、预排除旧 `=` 对、收紧堆叠分数闭合）、`MathAnnotation` + `ConvertToLatexAction`（转公式可撤销/可擦除）
  - `PPTBoard.App/Board/OnnxMathFormulaRecognizer` + `MathNoteRecognizer`：独立分离 `allowFrac` 与 `allowSqrt`（根除 `\sqrt{\frac{3}{5}}` 幻觉），花括号栈状态机解码 + 自适应细线宽光栅化
  - `BoardWindow` + `InkLayer`：集成 **`WpfMath 2.1.0`**，悬浮胶囊用 `FormulaControl` 渲染 LaTeX 并提供 **`转公式` / `采纳` / `×`**；画板直接绘制标准 LaTeX 预览/实色答案及整行替换公式

## 验证证据

| 项 | 方式 | 结果 |
|---|---|---|
| Release 构建 | `dotnet build PPTBoard.slnx -c Release` | 0 警告 0 错误 |
| 单元测试 | `dotnet test PPTBoard.slnx -c Release` | Core 8 项 + Ink 79 项（含 `ShapeDrawingTests` 与 `FineEraserTests`），全部通过 |
| 离屏与真实 ONNX 自测 | `PPTBoard.Render --selftest` | **21 PASS, 0 FAIL**（新增 8 键 dock `⋯` 映射、希沃调色面板展开高度 `328/588`、图形绘制原子提交/撤销及粗细同步校验） |
| 视觉检查 | `artifacts/render/*.png` | 已核验 12 张渲染图：`dock.png`、`tools-menu.png`、`timer.png`、`random-picker.png`、`board.png`、`color-panel.png`（正圆 `W6` 选中环 + 完整底部留白）、`color-panel-expanded.png`（`明度` 与 `不透明度` 完整无裁切） |
| 打包 | `build/build.ps1 -Version 1.0.0` | `PPTBoard-1.0.0-win-x64.zip`（94,101,348 B）、`PPTBoard-1.0.0-setup.exe`（94,115,840 B），含 `WpfMath.dll`、`XamlMath.Shared.dll`、`Assets\MathOcr`、`onnxruntime.dll` 与 MSVC CRT DLL |
| 本机部署 | `setup.exe /S` + WMI 独立启动 | `HKCU Version=1.0.0`，`PPTBoardWatcher`（PID 11776，Session 1）与 `PPTBoard`（PID 17984，Session 1）运行中 |
| 希沃部署 | 经中继上传 + `schtasks /ru seewo /it` 静默安装 | `SEEWO_HKCU_VERSION=1.0.0`，`PPTBoardWatcher`（PID 13552，Session 1）运行中，`TermService=Running`，RDP 未中断 |

## 交付位置

- 源码：`F:\PPTBoard\source`
- 安装包：`F:\PPTBoard\dist\PPTBoard-1.0.0-setup.exe`
- 绿色包：`F:\PPTBoard\dist\PPTBoard-1.0.0-win-x64.zip`
- 发布说明：`F:\PPTBoard\dist\release-notes-1.0.0.txt`
