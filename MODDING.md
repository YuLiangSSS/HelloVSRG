# 添加自定义 Mod

本项目的 Mod 采用**注册制接口**：新 Mod 只需要继承 `ModDef` 并注册，界面、存档、回放、参数 UI 和兼容性检查都会自动处理。

相关文件：`scripts/Core/Mods.cs`（框架）、`scripts/Core/BuiltinMods.cs`（内置示例）、`scripts/Core/LNMods.cs` / `NtoMMods.cs` / `ColumnReorderMod.cs` / `DoublePlayGracerMods.cs`（移植示例）。

## 最小示例

```csharp
using HelloVSRG.Core;

public sealed class MyMod : ModDef
{
    public override string Id => "my_mod";                 // 存档/回放用的唯一 id，发布后不要改
    public override string NameKey => "mods.myMod";        // Loc.cs 里的文案 key
    public override string DescKey => "mods.myModNote";
    public override ModCategory Category => ModCategory.Convert;

    public override IReadOnlyList<ModOption> Options => new[]
    {
        ModOption.Int("amount", "mods.myMod.amount", 0, 100, 50, 5),
        ModOption.Text("seed", "mods.seed"),
    };

    // 与哪些 Mod 不兼容（选中后这些会变灰不可选）
    public override string[] Incompatible => new[] { "some_other_mod" };

    public override ChartNote[] ApplyNotes(ChartNote[] notes, ModContext ctx)
    {
        // ctx.KeyCount / ctx.BeatLengthAt(ms) / ctx.Rng / ctx.Int("amount") ...
        return notes;
    }
}
```

注册（例如在 `ModRegistry` 静态构造里）：

```csharp
ModRegistry.Register(new MyMod());
```

## 可用钩子

| 钩子 | 用途 |
| --- | --- |
| `ApplyColumnMap(int[] map, ModContext ctx)` | 修改列映射（镜像、随机、旋转等） |
| `ApplyNotes(ChartNote[] notes, ModContext ctx)` | 修改音符列表（转谱、LN 转换等） |
| `OutputKeyCount(int currentKeys, GameMods mods)` | 转谱后新的键数（NtoM / DoublePlay / 列重排覆写） |
| `ScrollSpeedMultiplier(double songTimeMs, GameMods mods)` | 修改**视觉**滚动速度（不影响判定时间） |
| `AudioRate(GameMods mods)` | 修改音频播放速率（会乘到 Rate 上） |
| `IgnoresScrollVelocity`（属性） | 忽略谱面 BPM/SV 变速（Constant Speed） |
| `Order`（属性） | 应用顺序，越小越先（转谱应先于 LN：NtoM = -10，LN = 60） |
| `Incompatible`（属性） | 不兼容 Mod id 列表；UI 会自动把不兼容项置灰 |
| `Options`（属性） | 参数定义，UI 自动生成滑条/复选框/文本框 |
| `Label(GameMods mods)` | HUD / 结算显示的短标签 |

## 参数

- `ModOption.Toggle("id", "labelKey", def)`：复选框
- `ModOption.Int("id", "labelKey", min, max, def, step)`：整数滑条
- `ModOption.Float(...)`：小数滑条
- `ModOption.Text("id", "labelKey", def)`：文本框（随机种子就使用它）

读取示例：`ctx.Int("amount", 50)`、`ctx.Bool("flag")`、`ctx.Text("rule")`、`ctx.Float("mu", 0.5)`。

**随机种子**：参数 id 用 `"seed"` 时，`GameMods.ResolveSeed(Id)` 会在填写了数字时用它，留空时每次游玩都换不同种子。新 Mod 内部直接用 `ctx.Rng` 即可。

## 视觉 / Shader Mod

纯视觉 Mod 不改谱面，只在游玩界面挂一个全屏后处理。参考 `scripts/Core/HeatWaveMod.cs` + `scripts/UI/HeatWaveEffect.cs`（热浪）：

- `ModDef` 只声明 `Id` / `Category = ModCategory.Visual` / `Options`，不实现任何音符钩子。
- 真正渲染在 `PlayScreen.Build()` 里按 `_mods.IsActive("你的id")` 创建节点；
  读参数用 `_mods.GetInt("你的id", "参数id", 默认值)`（`GetBool` / `GetFloat` / `GetText` 同理）。
- 全屏 Shader：`ColorRect` + `canvas_item` shader，用
  `uniform sampler2D screen_texture : hint_screen_texture, repeat_disable, filter_linear;`
  读取已经画好的画面做折射 / 调色。覆盖层必须加在 HUD 之后、暂停 `CanvasLayer` 之前。
- 每帧在 `_Process` 里推进参数（如连击）；未激活时设 `Visible = false`，完全不参与渲染。
- 想让 HUD 保持清晰：把效果节点插在 HUD 之前（`BuildHud()` 之前）；想连 HUD 一起扭曲就插在 HUD 之后。热浪用参数 `distortHud` 在两种层级间切换，可参考。
- 只改轨道布局（不涉及 shader）的 Mod（如轨宽缩放 `PlayfieldScaleMod`）：在 `PlayArea.EnsureLayout` 里按 Mod 参数调整 `_colLeft` / `_colWidth` 与 `_tracksLeft` / `_tracksWidth` 即可，判定不变。

## 注意

1. **不要原地修改谱面缓存**：`ApplyNotes` 里返回新数组（或原样返回）。
2. **视觉 Mod 不要改时间轴**：用 `ScrollSpeedMultiplier`；判定仍以音频时间为准。
3. `ChartNote` 是结构体：`Time`（开始毫秒）、`EndTime`（长条结束，tap 时等于 Time）、`Column`、`Kind`（Tap/Hold）。工具函数见 `ModNoteUtil`（`Tap/Hold/Add/IsHold/Sorted`）。
4. 转谱 Mod 请按来源算法处理，且不要依赖音符采样（本项目的 ChartNote 不含采样信息）。
