# SIGNAL UI 设计系统

HelloVSRG 的界面全部由 C# 代码生成，不依赖美术贴图。本次重构把“页面各自拼控件”收敛为一套可复用的视觉语言，代号 **SIGNAL**。

## 核心原则

- **暖黑纸面，不做冷蓝**：背景是暖黑 `#0b0a08`，文字是骨白 `#f2ede3`，主色是信号橙 `#ff5838`。
- **硬边几何，不做大圆角**：`Ui.Style()` 会把所有调用方的圆角限制在 2px 以内；卡片使用 `SignalPanel` 的切角轮廓。
- **仪表盘信息层级**：等宽字体承担编号、状态、快捷键和元数据；展示字体承担标题和关键数字。
- **一个动作只有一个主按钮**：`Ui.MakePrimaryButton()` 使用实色主色，其余操作使用 `MakeGhostButton()` / `MakeDangerButton()`。
- **布局先分区再填充**：主菜单、选歌、结算都采用多栏工作台，不再把所有控件纵向堆叠。

## 主要组件

| 组件 | 位置 | 用途 |
|---|---|---|
| `Ui`（`Ui.cs` / `Ui.Theme.cs` / `Ui.Factory.cs`） | `scripts/UI` | 全局主题、颜色、间距、控件工厂 |
| `SignalPanel` | `scripts/UI/Components` | 切角面板，`Ui.MakeCard()` / `Ui.MakePanel()` 的底层实现 |
| `AppBackdrop` | `scripts/UI/Components` | 全局网格、辉光、颗粒背景 |
| `AppNavBar` | `scripts/UI/Components` | 统一页面顶栏 |
| `MenuTileButton` | `scripts/UI/Components` | 主菜单目录行 |
| `TransportButton` | `scripts/UI/Components` | 播放控制键（自绘几何图标） |
| `CoverArt` | `scripts/UI/Components` | 曲绘 / 抽象封面占位 |
| `ValueSlider` | `scripts/UI` | 细线轨道 + 方形手柄滑条 |
| `SongListView` | `scripts/UI` | 大曲库自绘列表，带主色选中条 |

## 页面结构

- **主菜单**：左侧品牌 + 功能目录，右侧 Now Playing / Up Next / 快速设置。
- **选歌**：左侧曲目索引，右侧曲目工作台；顶部只保留页面级动作。
- **结算**：三栏结算台——成绩主视觉、曲线与判定分布、曲目数据与判定集换算。
- **曲库**：导入区、概览、歌曲文件夹、导入日志四块。
- **设置 / 说明 / 统计 / 按键统计**：左侧目录 + 右侧内容，正文可滚动。
- **听歌模式**：左侧唱片信息，右侧全幅可视化，底部独立控制台。
- **游玩**：HUD 使用等宽读数与细线框架；暂停层沿用同一套 SIGNAL 面板。

## 扩展约定

- 新页面继承 `Screen`，`Screen` 自动提供背景与淡入。
- 新页面用 `Ui.MakeScreenMargin()` 作为外边距，用 `Ui.MakeNavBar()` 作为顶栏。
- 新页面注册到 `scripts/App/ScreenCatalog.cs`，不要在 `Game.cs` 里增加 `if (type == ...)`。
- 新增文案必须加到 `Loc.Table`，不要硬编码中文 / 英文。
- 性能敏感的自绘控件不要每帧 `new StyleBoxFlat`；复用字段或直接用 `DrawRect`。
