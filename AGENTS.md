# AGENTS.md

## 每次改完之后都要提交 Git

完成任何改动后，直接 `git add -A && git commit`，不要等用户提醒。

## 项目

Godot 4.7 (.NET) + C# 的纯代码 VSRG（osu!mania 风格）。界面、音符、音效全部由代码生成，不依赖美术资源。**主语言是 C#，不要用 GDScript。**

## 构建与验证

```bash
dotnet build                                    # 构建
"/d/Godot Engine - .NET/Godot_v4.7.2-stable_mono_win64_console.exe" \
  --headless --path . --quit-after N res://scenes/Xxx.tscn   # 跑一次性自检场景
```

验证方式：写临时场景 + 反射读私有字段，跑完 `GetTree().Quit()`，**验证完删掉**（`scripts/Dev/` 与对应 tscn 不进仓库）。

## 关键目录

```
scenes/Main.tscn     主场景，只挂 Game 节点
scripts/Game.cs      根节点：界面切换、全局拖拽导入、右上角通知
scripts/Core/        谱面解析、曲库、osz/osk 导入、皮肤、设置、快捷键、本地化
scripts/Screens/     主菜单 / 选歌 / 曲库 / 说明 / 设置 / 游玩 / 结算
scripts/UI/          主题、控件工厂、自绘滑条、Toast、通知、打击音效
Mapset/              曲库（.gdignore，运行时读文件）
Skin/                osu 皮肤（同上）
```

`AppPaths.EnsureDataDirectories()` 在 `Game._Ready` 里创建这两个目录并补 `.gdignore`，别依赖扫描时才创建。

**`Mapset/` 与 `Skin/` 的父目录由 `AppPaths.DataRoot` 决定**：导出后在 exe 同级，编辑器里在项目根，exe 目录不可写时回退 `user://`。别直接写 `res://`——导出后它在 `.pck` 里，不可写。

**所有用户状态（设置、快捷键、成绩、回放、统计、收藏、曲库注册表等）走 `AppPaths.UserDataPath(...)`，落在 `AppPaths.DataRoot/UserData/` 下**，不要写 `user://`（那会落到 AppData，换盘解压也会串档）。新增持久化文件必须用这个入口。

**日志**走 `GameLog`：设置里的「启用日志输出」默认关闭，开启后每次运行写 `AppPaths.DataRoot/Log/时间.runtime.log`；不要用 Godot 的 `user://logs`。

## 硬性约定

- **所有界面代码构建**，`Ui` 里统一配色与内边距（`PadPanel` / `ScreenMarginX` 等），别硬编码边距。
- **文案一律走 `Loc.T("key")`**，`scripts/Core/Loc.cs` 是 key → (中文, English) 表，缺 key 会直接显示 key 名。
- **不要用 `HSlider`**：纯代码主题下 `slider_width` 常量覆盖不掉，槽画不出来。用自绘的 `ValueSlider`。
- **`ItemList` 的项不受 panel 样式内边距影响**，要内边距就用 `ListFactory.Wrap()`。
- **性能敏感处不要每帧 `new StyleBoxFlat`**（实测 3µs/个），用 `CanvasItem.DrawRect`；HUD 只在数值变化时写 Label。
- **`Mapset/` 与 `Skin/` 必须保留 `.gdignore`**，否则编辑器会导入几 GB 资源。

## 已知坑

- **垂直同步是性能杀手**：本机开启后掉到约 5FPS，`project.godot` 已设 `window/vsync/vsync_mode=0`，设置默认「无限制」。别改回去。- **改渲染分辨率必须设 `Window.ContentScaleSize`**，只调 `WindowSetSize` 在 stretch 模式下不改变渲染分辨率。
- **osu 皮肤语义**：`ColourN`/`ColourLightN` 是 1 基且指泳道底色与按键光（不是音符色），**ColourN 自带 alpha 要照搬**；`NoteImageN/NH/NL/NT` = 音符/头/体/尾，**未配置 NH/NL/NT 时三段全部回退到 NoteImageN**（多数皮肤只配 NoteImageN，长条才会整条同色）；列索引默认表 4K=`1221`、5K=`12S21`、7K=`121S121`；`@2x` 优先且逻辑尺寸除以 2；`HitPosition` 是 480 坐标系距顶部的 Y（480=最下方）。
- **mania-stage-left/right 只纵向拉伸到整个 stage 高，横向保持原始像素宽**，等比放大会把轨道挤走。
- **osk 导入只保留游玩素材**：`mania-*`、`lighting`、`hit*`、`skin.ini`，字体/UI/cursor/音效一律不落地；复用已有皮肤目录前要先清空旧内容。
- **截图验证 UI 时必须给场景挂 `Ui.BuildTheme()`**，否则截到的是 Godot 默认主题。

## 不要提交

`Mapset/`、`Skin/` 下的实际内容（已在 `.gitignore` 排除，只留 `.gdignore` 与 `README.txt`）。
