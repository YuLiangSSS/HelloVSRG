# 添加自定义 Mod

本项目的 Mod 采用**注册制接口**：新 Mod 只需要继承 `ModDef` 并注册，不需要改 UI、存档或回放代码。

相关文件：`scripts/Core/Mods.cs`

## 最小示例

```csharp
using HelloVSRG.Core;

/// <summary>示例：把所有音符的列顺序反转（不需要真的这么做，Mirror 已内置）。</summary>
public sealed class MyMod : ModDef
{
    public override string Id => "my_mod";                 // 存档/回放用的唯一 id，别改
    public override string NameKey => "mods.myMod";        // Loc.cs 里的文案 key
    public override string DescKey => "mods.myModNote";
    public override ModCategory Category => ModCategory.Visual;

    public override void ApplyColumnMap(int[] map, int keyCount, string chartPath, GameMods mods)
    {
        for (int i = 0; i < keyCount; i++) map[i] = keyCount - 1 - map[i];
    }
}
```

在任意静态初始化处注册一次（例如 `Game._Ready` 或 `ModRegistry` 的静态构造）：

```csharp
ModRegistry.Register(new MyMod());
```

## 可用钩子

| 钩子 | 用途 |
| --- | --- |
| `ApplyColumnMap(int[] map, int keyCount, string chartPath, GameMods mods)` | 修改列映射（镜像、随机、旋转等） |
| `ApplyNotes(ChartNote[] notes, int keyCount, string chartPath, GameMods mods)` | 修改音符列表（加假音符、反转、变速等） |
| `ScrollSpeedMultiplier(double songTimeMs, GameMods mods)` | 修改**视觉**滚动速度（不影响判定时间） |
| `AudioRate(GameMods mods)` | 修改音频播放速率（会再乘到 Rate 上） |
| `Label(GameMods mods)` | HUD / 结算里显示的短标签 |

## 元数据

- `Id`：唯一 id（小写 + 下划线），**存档与回放按 id 记录，发布后不要改**
- `NameKey` / `DescKey`：`Loc.cs` 中的本地化 key
- `Category`：`Rate / Mirror / Random / Visual / Gameplay / Fun`，决定面板里的排序
- `IsToggle`：默认 `true`，会显示为复选框；数值型 Mod（如 Rate）设为 `false`
- `ShowInPanel`：设为 `false` 则不在面板显示，但仍可通过存档/回放启用（如 Autoplay）

## 注意

1. **不要原地修改谱面缓存**：`ApplyNotes` 里请返回新数组（或原样返回），否则第二次游玩会叠加效果。
2. **Random 类 Mod 请用谱面路径做稳定种子**（参考内置 `RandomMod` 的 `StableSeed`），保证同一张谱每次布局一致、成绩可比。
3. **视觉 Mod 不要改时间轴**：请用 `ScrollSpeedMultiplier`，判定仍以音频时间为准。
4. 启用状态由 `GameMods` 统一管理；新 Mod 不需要加存档字段——`Settings` 会把已启用的 id 列表存成 `active_mods`，回放里也按 id 记录。
