using System;
using System.Collections.Generic;

namespace HelloVSRG.Core;

/// <summary>
/// 极简本地化表。界面文案统一走 key，加新语言只要往表里补一列。
/// 之所以不用 Godot 的 TranslationServer：界面全是代码构建的，重建/刷新比自动翻译更好控。
/// 以后要迁到 CSV/翻译文件，只需换掉 Table 的来源。
/// </summary>
public static class Loc
{
    public const string ZhCn = "zh_CN";
    public const string En = "en";

    /// <summary>当前语言。</summary>
    public static string Current { get; private set; } = ZhCn;

    public static bool IsEnglish => Current == En;

    private static readonly Dictionary<string, (string Zh, string En)> Table = new(StringComparer.Ordinal)
    {
        // 说明页
        ["guide.title"] = ("游玩说明", "How to Play"),
        ["guide.section.basic"] = ("基本玩法", "Basics"),
        ["guide.section.keys"] = ("键位", "Controls"),
        ["guide.section.feel"] = ("落速与偏移", "Scroll Speed & Offset"),
        ["guide.section.library"] = ("曲库与皮肤", "Library & Skin"),
        ["guide.section.libraryOnly"] = ("曲库", "Library"),
        ["guide.section.skin"] = ("皮肤", "Skin"),
        ["guide.section.mods"] = ("Mod 与练习", "Mods & Practice"),
        ["guide.section.progress"] = ("收藏与歌单", "Favorites & Playlists"),
        ["guide.section.calibration"] = ("延迟校准", "Offset Calibration"),
        ["guide.section.covers"] = ("SV 与上隐 / 下隐", "SV, Sudden & Hidden"),

        ["guide.covers"] = ("谱面的红线（BPM）与绿线（SV）都会影响下落速度，只有红绿线配合时速度才保持恒定；判定仍然按时间不受影响。\n" +
            "上隐 / 下隐在「皮肤编辑」里设置：每种都有「纯色块（进入立即隐藏）」和「渐变淡入淡出（渐变长度=淡入/淡出时长）」两种形式，都可以跟随 SV。\n" +
            "顶部进度条已移除；底部歌曲进度条在普通游玩时也会显示，并可在 HUD 编辑器里调整位置与大小。",
            "Both red timing points (BPM) and green timing points (SV) affect scroll speed — only when they cancel each other out does speed stay constant. Judgement remains purely time-based.\n" +
            "Sudden / Hidden live in the Skin Editor: each has Solid (instant hide) and Gradient fade (gradient length = fade duration) styles, both can follow SV.\n" +
            "The top progress bar is gone; the bottom song progress bar also shows during normal play and can be adjusted in the HUD editor."),

        ["guide.mods"] = ("选歌界面右侧「打开 Mod 菜单…」会弹出独立 Mod 覆盖层：可多选、每个 Mod 有自己的参数，与已选 Mod 不兼容的项会立刻变灰。\n" +
            "速率会同时改变音乐速度与判定难度，成绩按速率分别记录最佳；镜像可以设置镜像概率；随机类 Mod 的种子留空时每次游玩都不同。",
            "The \"Open Mods…\" button on Song Select opens a separate Mod overlay: multi-select, per-mod options, and incompatible mods are greyed out immediately.\n" +
            "Rate changes music speed and difficulty (best scores tracked per rate); Mirror has a mirror chance; seeded mods pick a new seed each play when left blank."),

        ["guide.practice"] = ("点「练习」可以选择段落起点 / 终点并循环练习，适合攻克难点。练习成绩不计入最佳成绩，但会保留历史与回放。",
            "\"Practice\" lets you pick a start and end point and loop that section — great for hard parts. Practice runs don't count as best, but history and replays are kept."),

        ["guide.progress"] = ("选歌界面点 ☆ 收藏当前歌曲，左侧下拉可以只看收藏 / 未游玩 / 自建歌单。\n" +
            "「成绩」按钮查看该难度的历史成绩趋势与所有回放；「游玩统计」页展示玩家评级与最佳表现。",
            "Tap ☆ in Song Select to favorite a song; the left dropdown filters by favorites / unplayed / your playlists.\n" +
            "The \"Scores\" button shows score trends and every replay for that difficulty; Statistics shows your player rating and top plays."),

        ["guide.calibration"] = ("如果总觉得音符偏早或偏晚，打开「设置 → 游玩 → 延迟校准」：跟着节拍器点击，系统会算出平均偏差并写入全局偏移。",
            "If notes consistently feel early or late, open Settings → Gameplay → Offset Calibration: tap along with the metronome and the game computes your average offset and applies it."),
        ["guide.section.settings"] = ("设置", "Settings"),
        ["guide.section.hotkeys"] = ("当前快捷键", "Current Hotkeys"),

        ["guide.basic"] = ("音符从上方落到判定线，在判定线附近按下对应列的键即可。判定分 PERFECT / GREAT / GOOD / MISS 四档，长条需要按住到末尾。\n" +
            "游玩中 {0} 键（默认 {1}）暂停 / 继续，{2} 键（默认 {3}）重试。",
            "Notes fall toward the judgement line — press the matching lane key as they arrive. " +
            "Judgements are PERFECT / GREAT / GOOD / MISS; hold notes must be held to the end.\n" +
            "{0} (default {1}) pauses/resumes; {2} (default {3}) retries."),

        ["guide.keys"] = ("4K 默认键位：{0} {1} {2} {3}。其他键数（{0} 之外）在「设置 → 游玩按键」里按 1~18K 分别绑定。",
            "Default 4K keys: {0} {1} {2} {3}. Other key counts (1/2/3/5/6/7/8/9/10/12/14/16/18K) are configured under Settings → Play Keys."),

        ["guide.keysCustom"] = ("支持的键数：{0}。每列都可以单独改键，同键数内不能重复，也不会和快捷键冲突。",
            "Supported key counts: {0}. Each lane is rebindable; keys must be unique within a mode and cannot clash with hotkeys."),

        ["guide.scroll"] = ("落速：{0} 变慢 / {1} 变快，每次 1ms，范围 {2}~{3}ms。数值是音符从出现到判定线所需的时间，越小下落越快。\n" +
            "调整时屏幕正中央会弹出 1 秒提示。",
            "Scroll speed: {0} slower / {1} faster, 1 ms per press, range {2}–{3} ms. " +
            "The value is the note travel time — smaller falls faster.\nA 1-second toast pops in the center when you adjust it."),

        ["guide.offset"] = ("偏移：{0} 减小 / {1} 增大，每次 1ms。觉得音符整体偏早或偏晚时用它校准。\n" +
            "默认只改当前谱面的偏移；想同时改全局偏移，可在「设置 → 游玩」里切换。选歌界面右侧也能直接拖谱面偏移。",
            "Offset: {0} decrease / {1} increase, 1 ms per press. Use it when notes feel consistently early or late.\n" +
            "By default it only adjusts the current chart; switch it to also affect the global offset under Settings → Gameplay. " +
            "The song select screen also has a per-chart offset slider."),

        ["guide.library"] = ("把 .osz 谱面包或 .osk 皮肤包拖到窗口任意位置即可导入，也可以从「曲库」页面选择文件。\n" +
            "导入成功后右上角会弹出通知。谱面解包到 Mapset/，皮肤解包到 Skin/。",
            "Drag .osz chart packs or .osk skins anywhere onto the window to import, or use the Library screen.\n" +
            "A notification appears in the top-right when it finishes. Charts unpack to Mapset/, skins to Skin/."),

        ["guide.skin"] = ("在选歌界面标题栏的下拉框里切换 osu! 皮肤。目前读取 osu!mania 的 skin.ini：\n" +
            "· 音符 / 长条头 / 长条体 / 长条尾（NoteImageN、NH、NL、NT）\n" +
            "· 按键（mania-key1/2/S 与按下态 D）\n" +
            "· 判定图（mania-hit300g/300/200/100/0）\n" +
            "· 列底色与按键光（ColourN、ColourLightN）\n" +
            "皮肤没有覆盖到的部分会回退到内置的纯代码绘制。",
            "Switch osu! skins from the dropdown in the song select header. Currently reads osu!mania skin.ini:\n" +
            "· notes / hold head / hold body / hold tail (NoteImageN, NH, NL, NT)\n" +
            "· keys (mania-key1/2/S plus the pressed D variants)\n" +
            "· judgements (mania-hit300g/300/200/100/0)\n" +
            "· column background and key light (ColourN, ColourLightN)\n" +
            "Anything the skin doesn't cover falls back to the built-in code-drawn look."),

        ["guide.settings"] = ("设置分为显示（分辨率 / 窗口模式 / 帧率 / 语言）、音频（主音量 / 音乐 / 音效 / 打击音）、游玩（落速 / 偏移 / 判定动画 / Pacemaker / 搜索 / 跳段 / 自动回放 / 音乐播放 / 延迟校准）、界面（选歌列表显示与界面缩放）、快捷键与游玩按键。\n" +
            "分辨率会影响实际渲染像素，配置不高的机器可以把分辨率调低、用全屏拉伸来减轻显卡负担。",
            "Settings covers Display (resolution / window mode / frame rate / language), Audio (master / music / sfx / hitsound), " +
            "Gameplay (scroll speed / offset / judgement popup / pacemaker / search / skipping / autoplay / music / calibration), " +
            "Interface (song list options and UI scale), plus Key Bindings and Play Keys.\n" +
            "Resolution changes the real render resolution — lower it and stretch to fullscreen if your GPU struggles."),

        ["guide.hotkeyHint"] = ("以上按键都可以在「设置 → 快捷键」里改，改动立即生效。",
            "All of these can be changed under Settings → Key Bindings; changes apply immediately."),

        // 通用
        ["common.back"] = ("← 返回", "← Back"),
        ["common.settings"] = ("设置", "Settings"),
        ["common.openFolder"] = ("打开文件夹", "Open Folder"),
        ["common.fullscreen"] = ("全屏", "Fullscreen"),
        ["common.windowed"] = ("窗口化", "Windowed"),
        ["menu.volDown"] = ("音量 −", "Vol −"),
        ["menu.volUp"] = ("音量 +", "Vol +"),
        ["menu.volume"] = ("主音量 {0}%", "Master volume {0}%"),
        ["menu.help"] = ("快捷键", "Shortcuts"),

        // F1 快捷键速查
        ["help.title"] = ("快捷键速查  (F1)", "Shortcuts  (F1)"),
        ["help.secGlobal"] = ("全局", "Global"),
        ["help.secSelect"] = ("选歌", "Song Select"),
        ["help.secResult"] = ("结算", "Result"),
        ["help.f1"] = ("打开 / 关闭本速查", "Toggle this panel"),
        ["help.f11"] = ("切换全屏", "Toggle fullscreen"),
        ["help.altWheel"] = ("调整主音量", "Adjust master volume"),
        ["help.updown"] = ("上一首 / 下一首", "Prev / next song"),
        ["help.leftright"] = ("上一个 / 下一个难度", "Prev / next difficulty"),
        ["help.fav"] = ("收藏 / 取消收藏当前歌曲", "Favorite / unfavorite current song"),
        ["help.practice"] = ("打开练习模式", "Open practice mode"),
        ["help.autoplay"] = ("自动回放当前谱面", "Autoplay current chart"),
        ["help.rate"] = ("速率 −0.05x / +0.05x", "Rate −0.05x / +0.05x"),
        ["help.enter"] = ("开始游戏", "Play"),
        ["help.escBack"] = ("返回上一页", "Back"),
        ["help.retry"] = ("重试本曲", "Retry"),
        ["help.escSelect"] = ("返回选歌", "Back to song select"),
        ["help.footer"] = ("游玩中 Esc 暂停 / 继续，R 重试。所有按键可在「设置 → 快捷键」里改。",
            "In game, Esc pauses/resumes and R retries. All keys are rebindable under Settings → Key Bindings."),
        ["help.close"] = ("关闭", "Close"),
        ["help.inPlay"] = ("游玩中不显示速查，按 Esc 暂停后再看", "Not available mid-play — press Esc to pause first"),

        // 主菜单
        ["menu.title"] = ("主菜单", "Main Menu"),
        ["menu.subtitle"] = ("纯代码的垂直下落式音游", "a code-only vertical scrolling rhythm game"),
        ["menu.play"] = ("开始游戏", "Play"),
        ["menu.library"] = ("曲库", "Library"),
        ["menu.guide"] = ("游玩说明", "How to Play"),
        ["menu.stats"] = ("游玩统计", "Statistics"),
        ["menu.quit"] = ("退出", "Quit"),
        ["menu.continueLabel"] = ("继续游玩 / 上次在听", "Continue / Last played"),
        ["menu.continuePlay"] = ("继续 ▶", "Resume ▶"),
        ["menu.status"] = ("曲库：{0} 首歌 / {1} 个难度", "Library: {0} songs / {1} charts"),
        ["menu.empty"] = ("Mapset 为空，先导入 osz\n{0}", "Mapset is empty — import an .osz first\n{0}"),

        // 选歌
        ["select.title"] = ("选歌", "Song Select"),
        ["select.hint"] = ("↑/↓ 选歌   ←/→ 切难度   Enter 开始   F 收藏   P 练习   A 回放   [ ] 调速",
            "↑/↓ song   ←/→ difficulty   Enter play   F fav   P practice   A autoplay   [ ] rate"),
        ["select.empty"] = ("还没有谱面。\n\n点「曲库」把 .osz 导入进来，\n也可以直接把 .osz 拖到窗口上。",
            "No charts yet.\n\nUse \"Library\" to add an .osz,\nor drag .osz files onto the window."),
        ["select.difficulties"] = ("难度", "Difficulties"),
        ["select.chartSettings"] = ("谱面设置", "Chart Settings"),
        ["select.chartOffset"] = ("谱面偏移", "Chart Offset"),
        ["select.reset"] = ("归零", "Reset"),
        ["select.chartCount"] = ("{0} 个难度", "{0} charts"),
        ["select.chartCountOne"] = ("{0} 个难度", "{0} chart"),
        ["select.statNote"] = ("米 {0}", "Notes {0}"),
        ["select.statLong"] = ("面 {0}", "Long {0}"),
        ["select.statOd"] = ("OD {0}", "OD {0}"),
        ["select.statHp"] = ("HP {0}", "HP {0}"),
        ["select.statSv"] = ("变速 ×{0}", "Speed ×{0}"),
        ["select.play"] = ("开始游戏   (Enter)", "Play   (Enter)"),
        ["select.backToMenu"] = ("返回主菜单", "Main Menu"),
        ["select.skin"] = ("皮肤", "Skin"),

        // 判定
        ["judge.title"] = ("判定", "Judgement"),
        ["judge.edit"] = ("编辑", "Edit"),
        ["judge.duplicate"] = ("复制", "Copy"),
        ["judge.summary"] = ("{0} 档 · 最大窗口 {1}ms", "{0} tiers · max window {1} ms"),
        ["judge.more"] = ("…另有 {0} 档", "…{0} more tiers"),
        ["judge.followChart"] = ("跟随谱面 OD", "Follow chart OD"),
        ["judge.duplicated"] = ("已复制为「{0}」", "Copied to \"{0}\""),
        ["judge.editorTitle"] = ("判定编辑器", "Judgement Editor"),
        ["judge.sets"] = ("判定集", "Judgement Sets"),
        ["judge.new"] = ("新建", "New"),
        ["judge.newSet"] = ("新判定集", "New Judgement Set"),
        ["judge.copySuffix"] = ("副本", "copy"),
        ["judge.delete"] = ("删除", "Delete"),
        ["judge.deleted"] = ("已删除「{0}」", "Deleted \"{0}\""),
        ["judge.created"] = ("已创建「{0}」", "Created \"{0}\""),
        ["judge.setName"] = ("名称", "Name"),
        ["judge.followHint"] = ("这一项跟随谱面自带的 OD 自动生成判定，不能直接编辑。想改请先「复制」一份。",
            "This follows the chart's own OD. Copy it first if you want to edit."),
        ["judge.builtinHint"] = ("内置判定集不可直接修改。点「复制」得到可编辑的副本。",
            "Built-in sets are read-only. Use \"Copy\" to make an editable duplicate."),
        ["judge.addWindow"] = ("新增档位", "Add Tier"),
        ["judge.added"] = ("已新增档位", "Tier added"),
        ["judge.remove"] = ("删除", "Del"),
        ["judge.removed"] = ("已删除档位", "Tier removed"),
        ["judge.colName"] = ("名称", "Name"),
        ["judge.colEarly"] = ("早(ms)", "Early"),
        ["judge.colLate"] = ("晚(ms)", "Late"),
        ["judge.colWeight"] = ("权重", "Weight"),
        ["judge.colCombo"] = ("断连", "Break"),
        ["judge.colColor"] = ("颜色（点击切换）", "Color (click to cycle)"),

        // 皮肤编辑
        ["skin.editorTitle"] = ("皮肤编辑器", "Skin Editor"),
        ["skin.holdTrim"] = ("长条缩尾", "Hold Trim"),
        ["skin.tailSection"] = ("面尾渲染", "Hold Tail Rendering"),
        ["skin.alignTail"] = ("拼接自动对齐（osu 原生机制）", "Auto-align stitching (osu native)"),
        ["skin.alignTailNote"] = ("osu 的面尾图靠底部透明留白把图形推到尾巴位置，手动加透明容易算不准。\n开启后自动检测贴图的不透明区域并对齐尾巴末端，不需要再手动加透明。",
            "osu hold tails rely on bottom transparent padding to push the graphic into place, which is easy to get wrong by hand.\nWith this on, the opaque region is detected and aligned to the tail end automatically — no manual padding needed."),
        ["skin.tailOffset"] = ("对齐微调 (px)", "Align Offset (px)"),
        ["skin.tailNoImage"] = ("当前皮肤没有面尾贴图（会用面头代替）。", "This skin has no hold tail texture (the head is used instead)."),

        // 上隐 / 下隐（皮肤编辑器）
        ["skin.coverSection"] = ("上隐 / 下隐", "Sudden / Hidden"),
        ["skin.coverNote"] = ("隐藏轨道的一部分来增加读谱难度：上隐挡住顶部（音符接近判定线才出现），下隐挡住判定线上方（音符提前消失）。\n" +
            "每种都有两种形式：「纯色块」进入遮挡区立即隐藏；「渐变淡入淡出」用渐变矩形过渡，矩形长度就是淡入/淡出的持续时间。\n" +
            "这些是纯视觉设置，不影响判定，也不作为 Mod 记录。默认皮肤与所有自定义皮肤都会保存。",
            "Hide part of the lane to raise reading difficulty: Sudden covers the top (notes appear late), Hidden covers just above the judgement line (notes disappear early).\n" +
            "Each has two styles: Solid (instantly hidden inside the cover) or Gradient fade (the gradient length is the fade duration).\n" +
            "These are pure visual settings — they don't affect judgement and aren't recorded as mods. Works for the default skin and custom skins."),
        ["skin.sudden"] = ("启用上隐（Sudden）", "Enable Sudden"),
        ["skin.coverStyle"] = ("形式", "Style"),
        ["skin.coverStyleHard"] = ("纯色块（进入立刻消失）", "Solid block (instant)"),
        ["skin.coverStyleFade"] = ("渐变淡入淡出（推荐）", "Gradient fade (recommended)"),
        ["skin.suddenHeight"] = ("上隐高度 / 渐变长度", "Sudden Height / Fade Length"),
        ["skin.hidden"] = ("启用下隐（Hidden）", "Enable Hidden"),
        ["skin.hiddenHeight"] = ("下隐高度 / 渐变长度", "Hidden Height / Fade Length"),
        ["skin.followSv"] = ("跟随 SV", "Follow SV"),
        ["skin.followSvNote"] = ("开启后遮挡高度随当前 SV 倍率缩放，隐藏的「时间窗口」保持恒定（参考 beatoraja 的上隐跟随 SV；下隐同样支持）。",
            "When on, the cover height scales with the current SV multiplier so the hidden time window stays constant (beatoraja-style Sudden SV follow; Hidden is supported too)."),
        ["skin.coverPreview"] = ("上隐 / 下隐预览", "Sudden / Hidden Preview"),
        ["skin.coverOff"] = ("未启用上隐 / 下隐", "Sudden / Hidden are off"),
        ["skin.defaultTitle"] = ("内置默认皮肤", "Built-in Default Skin"),
        ["skin.defaultScope"] = ("当前使用内置默认皮肤；下面的设置依然会保存并生效（存在 user://）。",
            "You are using the built-in default skin. Settings below still save and apply (stored under user://)."),

        // 轨道光效
        ["skin.laneLightSection"] = ("轨道光效", "Lane Light"),
        ["skin.laneLightNote"] = ("按下时从判定线向上渐隐的光效，不再整条轨道一起闪；高度、强度与颜色都可调。",
            "A gradient glow that fades upward from the judgement line when you press a lane — no more whole-lane flashing. Height, strength and colour are adjustable."),
        ["skin.laneLightHeight"] = ("渐变高度", "Gradient Height"),
        ["skin.laneLightOpacity"] = ("光效强度", "Light Strength"),
        ["skin.laneLightUseSkin"] = ("使用皮肤自带的按键光颜色", "Use skin's key light colour"),
        ["skin.laneLightColor"] = ("自定义颜色", "Custom Colour"),
        ["skin.tailDiagnostics"] = ("面尾贴图 {0}：上留白 {1}px，下留白 {2}px，内容 {3}x{4}px。",
            "Tail texture {0}: top padding {1}px, bottom padding {2}px, content {3}x{4}px."),
        ["skin.holdTrimNote"] = ("单位是列宽比例：正值缩短尾巴，负值加长。范围 -1.0 ~ 3.0，可 0.01 微调。",
            "In column-width units: positive shortens the tail, negative lengthens it. Range -1.0 to 2.0."),
        ["skin.columnWidth"] = ("列宽比例", "Column Width"),
        ["skin.columnSpacing"] = ("列间距", "Column Spacing"),
        ["skin.judgeLine"] = ("判定线位置", "Judgement Line"),
        ["skin.noteHeight"] = ("音符高度", "Note Height"),
        ["skin.resetAll"] = ("恢复默认", "Reset All"),
        ["skin.laneDirSection"] = ("轨道滚动方向", "Lane Scroll Direction"),
        ["skin.laneDirNote"] = ("本游戏专用的独立设置，保存在皮肤目录的 VSRGConfig.json，与 skin.ini 无关。默认全部向下滚动；可对每个键数的每条轨道单独打开向上滚动。",
            "Game-specific settings stored in VSRGConfig.json inside the skin folder, separate from skin.ini. All lanes scroll down by default; each lane of each key mode can be set to upscroll independently."),
        ["skin.editingKeys"] = ("编辑键数", "Key mode"),
        ["skin.laneLabel"] = ("第 {0} 轨", "Lane {0}"),
        ["skin.laneUpScroll"] = ("向上滚动（默认向下）", "Upscroll (default down)"),
        ["skin.allDown"] = ("全部向下", "All down"),
        ["skin.allUp"] = ("全部向上", "All up"),
        ["skin.preview"] = ("实时预览", "Live Preview"),
        ["skin.saved"] = ("皮肤设置已保存", "Skin settings saved"),
        ["skin.scope"] = ("修改会保存到当前皮肤目录", "Changes are saved into the current skin folder"),
        ["skin.noSkin"] = ("当前使用的是默认皮肤，请先选择一套 osu 皮肤。",
            "You're using the built-in skin. Pick an osu skin first."),
        ["skin.editSkin"] = ("皮肤编辑", "Edit Skin"),
        ["skin.previewNone"] = ("正常", "Normal"),
        ["skin.previewTrim"] = ("缩尾后", "Trimmed"),
        ["skin.previewDown"] = ("下滚", "Downscroll"),
        ["skin.previewTail"] = ("面尾对齐", "Tail Align"),
        ["skin.alignOn"] = ("已对齐", "Aligned"),
        ["skin.alignOff"] = ("未对齐", "Not aligned"),

        // 设置
        ["settings.title"] = ("设置", "Settings"),
        ["settings.display"] = ("显示", "Display"),
        ["settings.gameplay"] = ("游玩", "Gameplay"),
        ["settings.keys"] = ("快捷键", "Key Bindings"),
        ["settings.resolution"] = ("分辨率", "Resolution"),
        ["settings.frameRate"] = ("帧率", "Frame Rate"),
        ["settings.frameVsync"] = ("垂直同步", "V-Sync"),
        ["settings.frameUnlimited"] = ("无限制", "Unlimited"),
        ["settings.frameLimited"] = ("限制", "Limited"),
        ["settings.frameLimit"] = ("帧率上限", "FPS Limit"),
        ["settings.frameNote"] = ("垂直同步跟随显示器刷新率。若出现卡顿或帧时间不稳，改用「无限制」或手动限制帧率。",
            "V-Sync follows your monitor's refresh rate. If the game stutters or frame times are unstable, switch to Unlimited or set a manual cap."),
        ["settings.windowMode"] = ("窗口模式", "Window Mode"),
        ["settings.fullscreen"] = ("全屏", "Fullscreen"),
        ["settings.windowed"] = ("窗口化", "Windowed"),
        ["settings.language"] = ("语言", "Language"),
        ["settings.langZh"] = ("简体中文", "简体中文"),
        ["settings.langEn"] = ("English", "English"),
        ["settings.noteWindowed"] = ("渲染分辨率 {0}，窗口大小与之一致；手动拉大窗口画面会等比放大变糊。",
            "Renders at {0}, window matches it. Stretching the window afterwards will blur the image."),
        ["settings.noteClamped"] = ("选定 {0}，超出屏幕可用范围，实际按 {1} 显示。",
            "Chose {0}, exceeds the usable screen area; using {1} instead."),
        ["settings.noteFullscreen"] = ("全屏渲染分辨率 {0}，等比缩放铺满 {1} 的屏幕，比例不同会留黑边。",
            "Renders at {0} in fullscreen, scaled to fit a {1} screen (letterboxed if the ratio differs)."),
        ["settings.noteFullscreenLow"] = ("全屏渲染分辨率 {0}，等比缩放铺满 {1} 的屏幕，比例不同会留黑边。调低可减轻显卡负担。",
            "Renders at {0} in fullscreen, scaled to fit a {1} screen (letterboxed if the ratio differs). Lower it to reduce GPU load."),

        ["settings.scroll"] = ("滚动速度", "Scroll Speed"),
        ["settings.scrollNote"] = ("音符从出现到判定线所用时间 {0} ms，数值越小下落越快。",
            "Note travel time {0} ms — smaller means faster falling."),
        ["settings.rateStep"] = ("速率调节步长", "Rate Step"),
        ["settings.rateStepNote"] = ("选歌界面速率滑条、微调与 [ ] 快捷键每次调整的量（0.05 / 0.025 / 0.01，默认 0.025）。",
            "How much each rate adjustment moves in Song Select (slider, nudges and [ ] hotkeys): 0.05 / 0.025 / 0.01, default 0.025."),
        ["settings.globalOffset"] = ("全局音频偏移", "Global Audio Offset"),
        ["settings.globalOffsetNote"] = ("正值让音符整体延后 {0} ms；谱面偏移会在此基础上叠加。",
            "Positive values delay notes by {0} ms; per-chart offsets stack on top of this."),
        ["settings.offsetTarget"] = ("游玩中偏移快捷键调整", "In-game offset hotkey adjusts"),
        ["settings.offsetTargetChart"] = ("仅谱面偏移", "Per-chart offset only"),
        ["settings.offsetTargetGlobal"] = ("同时调整全局偏移", "Global offset as well"),
        ["settings.offsetTargetNote"] = ("选「仅谱面」时，游玩中按偏移键只改当前谱面，不动全局设置。",
            "With \"per-chart only\", offset hotkeys in game affect the current chart but not the global value."),
        ["settings.judgePopupLabel"] = ("判定文字动画", "Judgement Popup"),
        ["settings.judgePopup"] = ("命中时播放放大动画", "Play a pop animation on hit"),
        ["settings.judgePopupNote"] = ("关闭后判定文字直接出现、静止淡出。",
            "When off, the judgement text appears at full size and only fades out."),
        ["settings.pacemakerLabel"] = ("Pacemaker", "Pacemaker"),
        ["settings.pacemaker"] = ("游玩中显示与最佳成绩的实时差值", "Show live difference vs your best score"),
        ["settings.pacemakerNote"] = ("屏幕上会显示「这局目前比最佳成绩快/慢多少分」，方便判断能不能刷新纪录。",
            "Shows how far ahead or behind your best score you are, so you know whether you're on track for a new record."),

        // 长条判定机制（每个判定集各有一份）
        ["hold.section"] = ("长条判定机制", "Hold Mechanic"),
        ["hold.mechanic"] = ("判定方式", "Mechanic"),
        ["hold.combined"] = ("头尾结合", "Head + Tail Combined"),
        ["hold.separate"] = ("头尾分开", "Head + Tail Separate"),
        ["hold.tailMultiplier"] = ("面尾乘数", "Tail Multiplier"),
        ["hold.overholdMiss"] = ("按住不松判 Miss", "Overhold Miss"),
        ["hold.reboundTier"] = ("补按最高档位", "Rebound Max Tier"),
        ["hold.reboundWindow"] = ("补按窗口", "Rebound Window"),
        ["hold.tierOrdinal"] = ("第 {0} 高档", "Tier {0}"),
        ["hold.explainCombined"] = ("头尾结合：面头与面尾的误差取加权均值，再与头误差一起逐档比较。\n面尾乘数 {0} 会把面尾误差缩小后再参与计算，乘数越大面尾越宽容。\n例如面头完美、面尾偏 {1}ms → 折算为 {2}ms → 均值为 {3}ms → 判为「{4}」（最好档窗口 {5}ms）。",
            "Combined: head and tail error are averaged (tail scaled by the multiplier) and compared per tier along with the head error.\nA multiplier of {0} shrinks the tail error before averaging — bigger means more forgiving on the tail.\nExample: perfect head, tail off by {1}ms → scaled to {2}ms → mean {3}ms → judged \"{4}\" (best tier {5}ms)."),
        ["hold.explainSeparate"] = ("头尾分开：面头按普通音符判定，面尾单独判定，一个面产生两条判定记录。\n面尾窗口 = 普通窗口 × {0}（最好档 {1}ms → 面尾 {2}ms）。\n按住不松超过 {3}ms 判 Miss；未到尾松手先判 Miss，{5}ms 内补按可提升到「{4}」。",
            "Separate: the head judges like a normal note and the tail on its own — two judgements per hold.\nTail window = normal window × {0} (best tier {1}ms → tail {2}ms).\nHolding past the end by {3}ms is a Miss; releasing early starts as a Miss, but a re-press within {5}ms can raise it to \"{4}\"."),
        ["settings.holdMovedNote"] = ("长条判定机制现在属于「判定集」——每个判定集可以有自己的面尾设置，在判定编辑器里调整。",
            "Hold mechanics now belong to each judgement set. Edit them in the Judgement Editor."),

        // HUD 编辑器
        ["hud.editorTitle"] = ("HUD 编辑器", "HUD Editor"),
        ["hud.elements"] = ("元素", "Elements"),
        ["hud.properties"] = ("属性", "Properties"),
        ["hud.hint"] = ("选中元素后用右侧滑条调参数，方向键微调（Shift 大步进），Esc 保存退出。",
            "Select an element, tweak with sliders, fine-tune with arrow keys (Shift = larger steps). Esc saves and exits."),
        ["hud.elCounter"] = ("计数条", "Counter"),
        ["hud.elErrorBar"] = ("误差条", "Error Bar"),
        ["hud.elJudge"] = ("判定文字", "Judgement"),
        ["hud.elCombo"] = ("连击", "Combo"),
        ["hud.elScore"] = ("分数", "Score"),
        ["hud.elAccuracy"] = ("准确率", "Accuracy"),
        ["hud.elProgress"] = ("进度条", "Progress Bar"),
        ["hud.show"] = ("显示", "Show"),
        ["hud.width"] = ("宽度", "Width"),
        ["hud.height"] = ("高度", "Height"),
        ["hud.rowHeight"] = ("行高", "Row Height"),
        ["hud.right"] = ("右缘距离", "Right Offset"),
        ["hud.vertical"] = ("垂直位置", "Vertical Position"),
        ["hud.bottom"] = ("底部距离", "Bottom Offset"),
        ["hud.opacity"] = ("透明度", "Opacity"),
        ["hud.judgeOffset"] = ("距判定线", "From Judge Line"),
        ["hud.fontSize"] = ("字号", "Font Size"),
        ["hud.popup"] = ("Pop 动画", "Pop Animation"),
        ["hud.popScale"] = ("Pop 倍数", "Pop Scale"),
        ["hud.comboY"] = ("垂直位置", "Vertical Position"),
        ["hud.top"] = ("顶部距离", "Top Offset"),
        ["hud.applied"] = ("已应用", "Applied"),
        ["hud.noChart"] = ("没有谱面，无法预览", "No charts to preview"),
        ["hud.snapEnabled"] = ("启用吸附", "Snapping"),
        ["hud.snapNote"] = ("拖动时自动吸附到屏幕中心、屏幕边缘和其它元素的边缘/中心。吸附距离 8px。",
            "Drag snaps to screen center, screen edges and other elements' edges/centers within 8 px."),

        // 选歌自动回放与预览
        ["select.autoplay"] = ("自动回放", "Autoplay"),
        ["select.preview"] = ("预览", "Preview"),
        ["select.searchPlaceholder"] = ("搜索标题 / 作者 / 难度…", "Search title / artist / difficulty…"),
        ["select.loading"] = ("加载中…", "Loading…"),
        ["select.countShort"] = ("{0} 首 / {1} 难度", "{0} songs / {1} charts"),
        ["select.allKeyModes"] = ("全部键数", "All Keys"),
        ["select.random"] = ("随机", "Random"),
        ["select.suggest"] = ("推荐", "Suggest"),
        ["select.suggestNote"] = ("挑一首难度与当前谱面接近的歌", "Pick a song with a similar difficulty"),
        ["select.suggestPicked"] = ("推荐：{0}", "Suggested: {0}"),
        ["select.playlists"] = ("歌单", "Playlists"),
        ["select.scores"] = ("成绩", "Scores"),
        ["scores.title"] = ("成绩历史", "Score History"),
        ["scores.empty"] = ("这个难度还没有成绩，先打一把吧！", "No scores for this difficulty yet — go play it!"),
        ["scores.trendEmpty"] = ("还没有成绩趋势（多打几次就会出现）", "No score trend yet — play a few times to see it"),
        ["playlist.title"] = ("我的歌单", "My Playlists"),
        ["playlist.note"] = ("歌单用来把想练的谱面分组。选中歌单后可把当前歌曲加入或移出。",
            "Playlists group charts you want to practise. Select one to add or remove the current song."),
        ["playlist.newPlaceholder"] = ("新歌单名称…", "New playlist name…"),
        ["playlist.create"] = ("新建", "Create"),
        ["playlist.delete"] = ("删除歌单", "Delete"),
        ["playlist.addCurrent"] = ("加入当前歌曲", "Add current song"),
        ["playlist.removeCurrent"] = ("移出当前歌曲", "Remove current song"),
        ["playlist.created"] = ("已创建歌单「{0}」", "Created playlist \"{0}\""),
        ["playlist.exists"] = ("歌单已存在或名称为空", "Playlist already exists or name is empty"),
        ["playlist.deleted"] = ("已删除歌单「{0}」", "Deleted playlist \"{0}\""),
        ["playlist.added"] = ("已加入「{0}」", "Added to \"{0}\""),
        ["playlist.removed"] = ("已从「{0}」移出", "Removed from \"{0}\""),
        ["playlist.empty"] = ("还没有歌单，先在上面新建一个。", "No playlists yet — create one above."),
        ["playlist.count"] = ("{0} 首", "{0} charts"),

        // 全谱预览
        ["preview.open"] = ("全谱预览", "Chart Preview"),
        ["preview.info"] = ("{0} 音符 · {1} 长条 · {2}K · 时长 {3}",
            "{0} notes · {1} holds · {2}K · {3} long"),
        ["preview.hint"] = ("滚轮缩放 · 拖动平移 · Esc 返回", "Wheel to zoom · Drag to pan · Esc to go back"),
        ["preview.odChip"] = ("OD {0}", "OD {0}"),
        ["preview.nps"] = ("{0} NPS", "{0} NPS"),
        ["preview.npsCurve"] = ("密度曲线 · 平均 {0} NPS", "Density curve · avg {0} NPS"),
        ["preview.svChip"] = ("变速 ×{0}", "Speed ×{0}"),
        ["preview.hintFolded"] = ("整首按时间折叠成多列 · 上→下为时间推进 · Esc 返回",
            "Whole chart folded into columns · top→bottom is time · Esc to go back"),

        // 轨道配色
        ["colors.title"] = ("轨道配色", "Track Colors"),
        ["colors.slots"] = ("{0}K 的各列", "{0}K columns"),
        ["colors.slotLabel"] = ("第 {0} 列", "Lane {0}"),
        ["colors.editTarget"] = ("编辑对象", "Editing"),
        ["colors.targetNote"] = ("普通 note", "Note"),
        ["colors.targetBody"] = ("长条身体", "Hold Body"),
        ["colors.holdCap"] = ("长条绘制面尾 note", "Draw hold head note"),
        ["colors.applyHex"] = ("应用", "Apply"),
        ["colors.hexNote"] = ("直接粘贴十六进制颜色即可，# 会自动去掉。支持 RGB / RRGGBB / RRGGBBAA。",
            "Paste a hex color directly — a leading # is stripped. RGB / RRGGBB / RRGGBBAA supported."),
        ["colors.badHex"] = ("这个颜色格式看不懂，试试 RRGGBB 或 RRGGBBAA。",
            "Couldn't parse that color — try RRGGBB or RRGGBBAA."),
        ["colors.resetOne"] = ("默认", "Default"),
        ["colors.resetMode"] = ("清除该键数配色", "Clear This Key Mode"),
        ["colors.resetDone"] = ("已恢复默认配色", "Reset to default colors"),
        ["colors.settingsNote"] = ("每个键数的每一列都能单独配色，支持透明度。改了立即在游玩与全谱预览里生效。",
            "Every lane of every key mode can have its own color, including alpha. Changes apply to gameplay and chart preview immediately."),
        ["colors.openEditor"] = ("打开轨道配色编辑器", "Open Track Color Editor"),

        // 排序
        ["sort.title"] = ("按标题", "Title"),
        ["sort.artist"] = ("按作者", "Artist"),
        ["sort.recentPlayed"] = ("最近游玩", "Recently Played"),
        ["sort.recentAdded"] = ("最近导入", "Recently Added"),
        ["sort.keyMode"] = ("按键数", "Key Mode"),
        ["sort.duration"] = ("按时长", "Duration"),

        // 分组
        ["group.none"] = ("不分组", "No Group"),
        ["group.folder"] = ("按文件夹", "By Folder"),
        ["group.initial"] = ("按首字母", "By Initial"),
        ["group.keyMode"] = ("按键数", "By Key Mode"),

        // 搜索延迟设置
        ["settings.uiSection"] = ("界面操作", "Interface"),
        ["settings.escQuit"] = ("在主菜单按 Esc 直接退出游戏", "Esc quits the game from the main menu"),
        ["settings.escQuitNote"] = ("关掉后主菜单不会再响应 Esc，避免误触退出。", 
            "When off, the main menu ignores Esc so you can't quit by accident."),

        ["settings.searchDelaySection"] = ("搜索", "Search"),
        ["settings.searchDelayLabel"] = ("搜索延迟刷新", "Search Debounce"),
        ["settings.searchDelayEnabled"] = ("启用延迟（防止大量谱面时输入卡顿）",
            "Enable debounce (prevents stutter with large libraries)"),
        ["settings.searchDelaySeconds"] = ("延迟时长", "Delay"),
        ["settings.searchDelayNote"] = ("输入停止 {0} 秒后才刷新列表。0 表示每次输入立即刷新。",
            "The list refreshes {0}s after you stop typing. 0 means refresh on every keystroke."),

        ["settings.autoplaySection"] = ("自动回放", "Autoplay"),
        ["settings.autoplayStartLabel"] = ("回放起点", "Replay Start"),
        ["settings.autoplayFromPreview"] = ("接着选歌界面的预览进度开始", "Start from song-select preview position"),
        ["settings.autoplayFromHead"] = ("从头开始", "Start from the beginning"),
        ["settings.autoplayStartNote"] = ("选歌界面点「自动回放」时，从这个位置开始播放。回放界面底部还有可拖动进度条随时跳转。",
            "When you hit Autoplay in song select, playback starts from here. A draggable seek bar at the bottom lets you jump anytime during replay."),

        ["settings.musicSection"] = ("音乐播放", "Music Playback"),
        ["settings.launchModeLabel"] = ("启动时", "On Launch"),
        ["settings.launchResume"] = ("继续播放上次的歌", "Resume last song"),
        ["settings.launchRandom"] = ("随机播放", "Shuffle"),
        ["settings.playEndLabel"] = ("一首播完后", "When a song ends"),
        ["settings.playEndLoopOne"] = ("单曲循环", "Repeat one"),
        ["settings.playEndShuffle"] = ("随机播放", "Shuffle"),
        ["settings.playEndSequential"] = ("顺序循环", "Sequential"),
        ["settings.globalPlayback"] = ("在选歌界面以外的界面也继续播放音乐", "Keep playing music outside song select"),
        ["settings.musicNote"] = ("这些设置控制选歌音乐的播放：启动时放哪首、一首放完怎么接、离开选歌界面后是否继续放。",
            "These control song-select music: what plays on launch, what happens when a song ends, and whether music keeps playing after leaving song select."),

        // 歌曲文件夹系统
        ["folders.title"] = ("歌曲文件夹", "Song Folders"),
        ["folders.add"] = ("添加文件夹", "Add Folder"),
        ["folders.remove"] = ("移除选中", "Remove Selected"),
        ["folders.note"] = ("可以把任意位置的文件夹指定为谱面文件夹（如 osu 的 Songs 目录），扫描时会与 Mapset 合并。",
            "Point the game at any folder to treat it as a chart folder (e.g. osu's Songs directory). Scans merge with Mapset."),
        ["folders.pickTitle"] = ("选择谱面文件夹", "Pick a chart folder"),
        ["folders.typeTitle"] = ("选择文件夹类型", "Pick folder type"),
        ["folders.typeLabel"] = ("这个文件夹是什么类型？", "What type is this folder?"),
        ["folders.typeOsu"] = ("osu! 谱面文件夹", "osu! chart folder"),
        ["folders.typeBms"] = ("BMS 文件夹", "BMS folder"),
        ["folders.typeMalody"] = ("Malody 谱面", "Malody charts"),
        ["folders.typeQuaver"] = ("Quaver 谱面", "Quaver charts"),
        ["folders.unimplementedSuffix"] = ("（未实现）", " (not implemented)"),
        ["folders.unimplemented"] = ("这种文件夹类型还没做，先选 osu 吧。", "That folder type isn't supported yet — use osu for now."),
        ["folders.addConfirm"] = ("添加", "Add"),
        ["folders.added"] = ("已添加文件夹：{0}", "Folder added: {0}"),
        ["folders.removed"] = ("已移除文件夹：{0}", "Folder removed: {0}"),
        ["folders.alreadyExists"] = ("这个文件夹已经添加过了。", "That folder is already registered."),
        ["folders.notFound"] = ("文件夹不存在：{0}", "Folder not found: {0}"),
        ["folders.missing"] = ("文件夹不存在", "missing"),
        ["folders.cancel"] = ("取消", "Cancel"),
        ["folders.unsupportedNote"] = ("目前只支持 osu 文件夹类型，BMS / Malody / Quaver 是占位选项，以后添加。",
            "Only osu folders are supported right now. BMS / Malody / Quaver are placeholders for now."),

        ["settings.audio"] = ("音频", "Audio"),
        ["settings.audioNote"] = ("音量调整立即生效。点击试听可确认当前音量。",
            "Volume changes apply immediately. Use Preview to check the current level."),
        ["settings.volumeMaster"] = ("主音量", "Master"),
        ["settings.volumeMusic"] = ("音乐音量", "Music"),
        ["settings.volumeSfx"] = ("音效音量", "Sound Effects"),
        ["settings.volumeHit"] = ("打击音", "Hit Sound"),
        ["settings.preview"] = ("试听", "Preview"),
        ["settings.matchRefresh"] = ("匹配显示器刷新率（{0}Hz）", "Match Monitor Refresh ({0} Hz)"),
        ["settings.matchRefreshNote"] = ("无限制会把帧率推到上千，反而可能因 GPU 满载产生微抖动；建议匹配刷新率。",
            "Unlimited can push frames into the thousands and cause micro-stutter from a saturated GPU — matching the refresh rate is recommended."),
        ["settings.keysTitle"] = ("快捷键", "Key Bindings"),
        ["settings.keysNote"] = ("点按钮后按下新键即可绑定（支持 Ctrl / Alt / Shift 组合键），Esc 取消。改动立即生效。",
            "Click a button and press a key to bind it (Ctrl / Alt / Shift combos supported). Esc cancels. Changes apply immediately."),
        ["settings.keysReset"] = ("恢复默认", "Restore Defaults"),
        ["settings.keysResetOne"] = ("恢复默认", "Reset"),
        ["settings.keysHint"] = ("游戏内提示：落速与偏移调整会在屏幕中央弹出 1 秒提示。重载皮肤默认 Ctrl+Alt+Shift+S。",
            "In game, scroll-speed and offset changes pop a 1-second toast. Skin reload defaults to Ctrl+Alt+Shift+S."),

        ["settings.lanes"] = ("游玩按键", "Play Keys"),
        ["settings.lanesTitle"] = ("游玩按键", "Play Keys"),
        ["settings.lanesNote"] = ("选择键数后逐个设置各列按键。同一键数内不能重复，也不会与上方快捷键冲突。",
            "Pick a key mode, then set each lane. Keys must be unique within a mode and cannot clash with the shortcuts above."),
        ["settings.lanesMode"] = ("键数", "Key Mode"),
        ["settings.laneLabel"] = ("第 {0} 列", "Lane {0}"),

        // 按键动作
        ["bind.scrollSlower"] = ("落速：变慢", "Scroll: Slower"),
        ["bind.scrollFaster"] = ("落速：变快", "Scroll: Faster"),
        ["bind.offsetDecrease"] = ("偏移：减小", "Offset: Decrease"),
        ["bind.offsetIncrease"] = ("偏移：增大", "Offset: Increase"),
        ["bind.pause"] = ("暂停 / 继续", "Pause / Resume"),
        ["bind.retry"] = ("重试", "Retry"),
        ["bind.skipRest"] = ("跳过休息段 / 前奏", "Skip Rest / Intro"),
        ["bind.reloadSkin"] = ("重新加载皮肤", "Reload Skin"),
        ["bind.waiting"] = ("按下按键…", "Press a key…"),
        ["bind.conflict"] = ("该键已被「{0}」占用", "Already used by \"{0}\""),
        ["bind.conflictLane"] = ("该键已是 {0}K 第 {1} 列的游玩按键", "Already the {0}K lane {1} play key"),
        ["bind.conflictLaneSame"] = ("第 {0} 列已使用该键", "Lane {0} already uses this key"),
        ["bind.none"] = ("无效按键", "Invalid key"),

        // 游戏内提示
        ["toast.scroll"] = ("滚动速度", "Scroll Speed"),
        ["volume.title"] = ("主音量", "Master Volume"),        ["toast.offsetChart"] = ("谱面偏移", "Chart Offset"),
        ["toast.offsetGlobal"] = ("全局偏移", "Global Offset"),
        ["toast.offsetBoth"] = ("谱面偏移（并调整全局）", "Chart Offset (+ Global)"),
        ["toast.vsyncFallback"] = ("垂直同步异常，已切换为「无限制」", "V-Sync was unstable — switched to Unlimited"),
        ["toast.skinReloaded"] = ("皮肤已重新加载", "Skin reloaded"),
        ["toast.skipped"] = ("已跳过", "Skipped"),

        // 选歌列表显示
        ["settings.listSection"] = ("选歌列表", "Song List"),
        ["settings.interface"] = ("界面", "Interface"),
        ["settings.listApplyNote"] = ("改动会在下次进入选歌界面时生效。", "Changes apply the next time you open Song Select."),
        ["settings.listShowArtist"] = ("显示艺术家", "Show artist"),
        ["settings.listShowDuration"] = ("显示歌曲时长", "Show duration"),
        ["settings.listShowKeys"] = ("显示键数（如 [4K] / [5K, 8K]）", "Show key modes (e.g. [4K] / [5K, 8K])"),
        ["settings.listRowHeight"] = ("列表行高", "Row Height"),
        ["settings.listRowNarrow"] = ("窄", "Narrow"),
        ["settings.listRowMedium"] = ("中", "Medium"),
        ["settings.listRowWide"] = ("宽", "Wide"),
        ["settings.listNote"] = ("曲名始终显示；关掉艺术家后只显示曲名。宽行以后可用于显示更多信息。",
            "The title is always shown; turn off artist to show only the title. Wide rows leave room for more info later."),
        ["settings.uiScaleSection"] = ("界面缩放", "UI Scale"),
        ["settings.uiScale"] = ("缩放比例", "Scale"),
        ["settings.uiScaleNote"] = ("把界面整体放大或缩小，适合高分屏或远距离观看。改动后重开设置页生效。",
            "Enlarge or shrink the whole interface — handy for high-DPI screens or viewing from a distance. Reopen Settings to apply."),
        ["settings.themeSection"] = ("主题外观", "Theme"),
        ["settings.themeColor"] = ("主题主色", "Accent Color"),
        ["settings.themeNote"] = ("按钮、高亮与标题会使用该颜色；切换后重新打开界面即可看到效果。",
            "Buttons, highlights and headings use this colour. Reopen a screen to see the change."),
        ["theme.cyan"] = ("青色（默认）", "Cyan (default)"),
        ["theme.pink"] = ("粉色", "Pink"),
        ["theme.green"] = ("绿色", "Green"),
        ["theme.orange"] = ("橙色", "Orange"),
        ["theme.purple"] = ("紫色", "Purple"),
        ["theme.red"] = ("红色", "Red"),

        // 跳段
        ["settings.skipSection"] = ("跳段（前奏 / 休息段）", "Skipping (Intro / Rest)"),
        ["settings.restSkipThreshold"] = ("休息段阈值", "Rest Threshold"),
        ["settings.skipLead"] = ("跳过提前量", "Skip Lead"),
        ["settings.skipNote"] = ("谱面前方空白（前奏）或连续 {0} 秒以上没有音符的休息段，可按快捷键（默认 {1}）跳过，跳到下一个音符前 {2} 秒。",
            "Press the hotkey (default {1}) to skip a long empty intro, or a rest gap longer than {0}s, landing {2}s before the next note."),


        // 曲库（原导入页）
        ["library.title"] = ("曲库", "Library"),
        ["library.logTitle"] = ("导入日志", "Import Log"),
        ["library.desc"] = ("把 .osz 谱面包 或 .osk 皮肤包 拖到窗口任意位置即可导入，也可以点下面的按钮选择。",
            "Drag .osz chart packs or .osk skins anywhere onto the window to import, or pick them below."),
        ["library.descFormats"] = ("osz 会按音频把谱面分组，解包到 Mapset 下的歌曲文件夹；osk 会解包到 Skin 下。",
            ".osz packs are grouped by audio into song folders under Mapset; .osk skins unpack under Skin."),
        ["library.mapset"] = ("谱面目录：{0}", "Charts: {0}"),
        ["library.skins"] = ("皮肤目录：{0}", "Skin folder: {0}"),
        ["library.hint"] = ("把 .osz / .osk 文件拖到窗口上，或点下面的按钮选择。",
            "Drag .osz / .osk files onto the window, or pick them below."),
        ["library.pick"] = ("选择文件…", "Choose files…"),
        ["library.rescan"] = ("重新扫描曲库", "Rescan library"),
        ["library.library"] = ("当前曲库：{0} 首歌 / {1} 个难度", "Library: {0} songs / {1} charts"),
        ["library.noFiles"] = ("没有可导入的文件（需要 .osz / .osk / .zip）。", "No importable files (.osz / .osk / .zip)."),
        ["library.progress"] = ("导入中 {0}/{1}：{2}", "Importing {0}/{1}: {2}"),
        ["library.done"] = ("完成：{0} 首歌 / {1} 个难度", "Done: {0} songs / {1} charts"),
        ["library.doneWithErrors"] = ("完成：{0} 首歌 / {1} 个难度，{2} 个错误", "Done: {0} songs / {1} charts, {2} errors"),
        ["library.allDone"] = ("全部完成：{0} 首歌，{1} 个难度，{2} 个皮肤。", "All done: {0} songs, {1} charts, {2} skins."),
        ["library.goSelect"] = ("回到选歌界面即可看到新谱面。", "Open Song Select to play them."),

        // 导入摘要（OszImporter 使用）
        ["import.summary"] = ("导入完成：{0} 首歌 / {1} 个难度", "Imported: {0} songs / {1} charts"),
        ["import.summarySkipped"] = ("，跳过 {0} 个非 mania 谱面", ", skipped {0} non-mania charts"),
        ["import.summaryErrors"] = ("\n有 {0} 个文件失败：", "\n{0} files failed:"),
        ["import.noOsu"] = ("{0}: 压缩包里没有 .osu 文件", "{0}: no .osu file in the archive"),
        ["import.badZip"] = ("{0}: 不是有效的 osz/zip（{1}）", "{0}: not a valid osz/zip ({1})"),
        ["import.reading"] = ("正在读取 {0} …", "Reading {0} …"),
        ["import.groupProgress"] = ("{0}：第 {1}/{2} 首", "{0}: song {1}/{2}"),
        ["import.unpacking"] = ("正在解包 {0} …", "Unpacking {0} …"),

        // 皮肤
        ["skin.default"] = ("默认（纯代码）", "Default (code only)"),
        ["skin.imported"] = ("皮肤导入完成，保留 {0} 个游玩素材，跳过 {1} 个用不到的文件。",
            "Skin imported: kept {0} gameplay assets, skipped {1} unused files."),
        ["skin.emptyArchive"] = ("压缩包里没有可用文件。", "No usable files in the archive."),
        ["skin.badArchive"] = ("不是有效的 osk/zip（{0}）", "Not a valid osk/zip ({0})"),
        ["skin.none"] = ("当前皮肤没有对应键数的配置，这几项会用默认绘制。",
            "This skin has no config for the current key count; those parts fall back to defaults."),

        // 通知
        ["notify.songImported"] = ("成功导入 {0} 首歌 / {1} 个难度", "Imported {0} songs / {1} charts"),
        ["notify.skinImported"] = ("成功导入皮肤", "Skin imported"),
        ["notify.songFailed"] = ("导入失败：{0}", "Import failed: {0}"),
        ["notify.skinFailed"] = ("皮肤导入失败：{0}", "Skin import failed: {0}"),
        ["notify.nothing"] = ("没有可导入的文件", "Nothing to import"),
        ["notify.importBusy"] = ("已有导入任务在进行中", "An import is already running"),
        ["notify.importTitle"] = ("导入中 {0}/{1}", "Importing {0}/{1}"),
        ["notify.importTitleOne"] = ("正在导入", "Importing"),
        ["notify.importDone"] = ("导入完成：{0} 首歌 / {1} 个难度 / {2} 个皮肤",
            "Import finished: {0} songs / {1} charts / {2} skins"),
        ["notify.importDoneWithErrors"] = ("导入完成：{0} 首歌 / {1} 个难度 / {2} 个皮肤，{3} 个失败",
            "Import finished: {0} songs / {1} charts / {2} skins, {3} failed"),
        ["notify.playBlocked"] = ("游玩中无法导入，请先退出游玩", "Can't import while playing — leave the game first"),
        ["notify.openFolderFailed"] = ("无法打开文件夹：{0}", "Couldn't open folder: {0}"),

        // 游玩
        ["play.ready"] = ("准备…", "Ready…"),
        ["play.pause"] = ("暂停", "Paused"),
        ["play.resume"] = ("继续游戏   (Esc)", "Resume   (Esc)"),
        ["play.scrollSlow"] = ("落速 慢 −", "Speed −"),
        ["play.scrollFast"] = ("落速 快 +", "Speed +"),
        ["play.offsetMinus"] = ("偏移 −", "Offset −"),
        ["play.offsetPlus"] = ("偏移 +", "Offset +"),
        ["play.retry"] = ("重试   (R)", "Retry   (R)"),
        ["play.backToSelect"] = ("返回选歌", "Song Select"),
        ["play.od"] = ("OD {0}   {1}K", "OD {0}   {1}K"),
        ["play.bestScore"] = ("最佳 {0}", "Best {0}"),

        // 结算
        ["result.header"] = ("结算", "RESULT"),
        ["result.replayHeader"] = ("回放结算", "REPLAY RESULT"),
        ["result.newBest"] = ("☆ 新最佳成绩 ☆", "☆ NEW BEST ☆"),
        ["result.firstClear"] = ("首次完成，已记为最佳成绩", "First clear — saved as your best"),
        ["result.prevBest"] = ("此前最佳", "Previous Best"),
        ["result.plusScore"] = ("分差", "Score Δ"),
        ["result.minusScore"] = ("分差", "Score Δ"),
        ["result.tie"] = ("与最佳持平", "Matched Best"),
        ["result.plusAcc"] = ("准确率差", "Acc Δ"),
        ["result.score"] = ("分数", "Score"),
        ["result.accuracy"] = ("准确率", "Accuracy"),
        ["result.maxCombo"] = ("最大连击", "Max Combo"),
        ["result.retry"] = ("重试   (R)", "Retry   (R)"),
        ["result.back"] = ("返回选歌   (Esc)", "Song Select   (Esc)"),
        ["result.watchReplay"] = ("▶ 观看回放", "▶ Watch Replay"),
        ["result.replayMissing"] = ("回放文件缺失，无法播放", "Replay file missing"),
        ["result.kbHint"] = ("Enter / R 重试        Esc 返回选歌", "Enter / R Retry        Esc Song Select"),

        // 成绩展示（选歌 / 曲库）
        ["score.best"] = ("最佳 {0}", "Best {0}"),
        ["score.bestAcc"] = ("最佳 {0}  ·  {1}%", "Best {0} · {1}%"),
        ["score.played"] = ("已游玩", "Played"),
        ["score.none"] = ("未游玩", "Not played"),
        ["score.newTag"] = ("NEW", "NEW"),
        ["score.history"] = ("游玩记录", "Play History"),
        ["score.historyEmpty"] = ("还没有成绩记录，去玩一把吧。", "No records yet — play a round!"),
        ["score.clearAll"] = ("清除全部成绩", "Clear All Scores"),
        ["score.clearConfirm"] = ("确定要清除所有谱面的成绩记录吗？此操作不可撤销。",
            "Clear all score records for every chart? This cannot be undone."),
        ["score.cleared"] = ("已清除全部成绩", "All scores cleared"),
        ["score.colDate"] = ("时间", "Date"),
        ["score.colScore"] = ("分数", "Score"),
        ["score.colAcc"] = ("准确率", "Acc"),
        ["score.colCombo"] = ("连击", "Combo"),
        ["score.replay"] = ("回放", "Replay"),
        ["score.totalPlays"] = ("共 {0} 次游玩", "{0} plays total"),

        // 游玩统计页
        ["stats.title"] = ("游玩统计", "Statistics"),
        ["stats.charts"] = ("已完成难度", "Charts Played"),
        ["stats.plays"] = ("总游玩次数", "Total Plays"),
        ["stats.bestAcc"] = ("最高准确率", "Best Accuracy"),
        ["stats.totalScore"] = ("最佳分数合计", "Sum of Best Scores"),
        ["stats.rating"] = ("玩家评级", "Player Rating"),
        ["stats.topPlays"] = ("最佳表现", "Top Plays"),
        ["stats.recent"] = ("最近游玩", "Recent Plays"),
        ["stats.empty"] = ("还没有游玩记录。去选歌界面挑一首开一把吧！",
            "No plays yet. Hop into Song Select and play a chart!"),

        // ===== Mod / 速率 =====
        ["mods.title"] = ("Mod", "Mods"),
        ["mods.rate"] = ("速率", "Rate"),
        ["mods.mirror"] = ("镜像", "Mirror"),
        ["mods.random"] = ("随机列", "Random"),
        ["mods.autoplay"] = ("自动游玩", "Autoplay"),
        ["mods.autoplayNote"] = ("自动游玩：演示谱面用，不记录最佳成绩。", "Autoplay: for demonstration; never counts as a best score."),
        ["mods.none"] = ("无 Mod（原速）", "No mods (original)"),
        ["mods.reset"] = ("重置", "Reset"),
        ["mods.current"] = ("当前：{0}", "Current: {0}"),
        ["mods.rateNote"] = ("速率会同时改变音乐速度与判定难度；成绩按速率分别记录最佳。",
            "Rate changes music speed and difficulty; best scores are tracked per rate."),
        ["mods.constant"] = ("恒定速度（CS）", "Constant Speed"),
        ["mods.constantNote"] = ("忽略谱面的所有 BPM / SV 变速，音符始终按你设定的落速匀速下落（osu!lazer 的 Constant Speed）。",
            "Ignores all BPM / SV scroll changes; notes always fall at your chosen speed (like osu!lazer's Constant Speed)."),
        ["mods.heatwave"] = ("热浪", "Heat Wave"),
        ["mods.heatwaveNote"] = ("纯视觉 Mod：连击越高，热浪从屏幕底部向上蔓延，满连击时覆盖整屏。不影响判定与成绩。",
            "Visual only: the higher your combo, the further the heat wave rises from the bottom; a full combo fills the screen. Doesn't affect judgement or score."),
        ["mods.heatwave.strength"] = ("热浪强度 (%)", "Heat Strength (%)"),
        ["mods.heatwave.fullCombo"] = ("满屏所需连击", "Combo for Full Screen"),
        ["mods.heatwave.speed"] = ("热浪速度 (%)", "Heat Speed (%)"),
        ["mods.heatwave.distortHud"] = ("扭曲 HUD（关 = 文字保持清晰）", "Distort HUD (off = crisp text)"),

        ["mods.menuTitle"] = ("Mod 菜单", "Mods"),
        ["mods.menuHint"] = ("可多选；不兼容的 Mod 会变灰", "Multi-select; incompatible mods are greyed out"),
        ["mods.menuOpen"] = ("打开 Mod 菜单…", "Open Mods…"),
        ["mods.resetAll"] = ("全部重置", "Reset All"),
        ["mods.blocked"] = ("与已选 Mod 不兼容", "Incompatible with selected"),
        ["mods.incompatibleHint"] = ("不兼容：{0}", "Incompatible: {0}"),
        ["mods.incompatibleWith"] = ("与以下 Mod 不兼容：{0}", "Incompatible with: {0}"),
        ["mods.noOptions"] = ("该 Mod 没有可调参数。", "This mod has no options."),
        ["mods.enable"] = ("启用此 Mod", "Enable this mod"),
        ["mods.seed"] = ("随机种子", "Seed"),
        ["mods.seedPlaceholder"] = ("留空 = 每次游玩都随机", "blank = random every play"),
        ["mods.seedNote"] = ("填数字可固定随机结果；留空则每次游玩都换不同种子。",
            "Enter a number to fix randomness; leave blank for a different seed every play."),
        ["mods.mirrorChance"] = ("镜像概率 (%)", "Mirror Chance (%)"),

        ["mods.cat.rate"] = ("速率", "Rate"),
        ["mods.cat.mirror"] = ("镜像", "Mirror"),
        ["mods.cat.random"] = ("随机", "Random"),
        ["mods.cat.convert"] = ("转谱", "Convert"),
        ["mods.cat.ln"] = ("长条 (LN)", "Long Notes"),
        ["mods.cat.visual"] = ("视觉", "Visual"),
        ["mods.cat.gameplay"] = ("玩法", "Gameplay"),
        ["mods.cat.fun"] = ("娱乐", "Fun"),

        // 列重排
        ["mods.reorder"] = ("列重排", "Column Reorder"),
        ["mods.reorderNote"] = ("按规则字符串重排/清空/复制轨道；数字=原列，-=清空，|=全谱长条，?=随机列。长度决定转谱后的键数。",
            "Reorder/clear/copy columns by a rule string: digits=source column, -=clear, |=full-length hold, ?=random. Length sets the new key count."),
        ["mods.reorderRule"] = ("列重排规则", "Reorder Rule"),
        ["mods.reorderRowRandom"] = ("? 按行随机", "? Row random"),

        // LN 通用参数
        ["mods.ln.divisor"] = ("分割 (1/N 拍)", "Divisor (1/N beat)"),
        ["mods.ln.percentage"] = ("转换百分比 (%)", "Percentage (%)"),
        ["mods.ln.originalLn"] = ("保留原 LN", "Keep original LNs"),
        ["mods.ln.columnNum"] = ("作用列数", "Column count"),
        ["mods.ln.gap"] = ("间隔", "Gap"),
        ["mods.ln.lineSpacing"] = ("行间隔交替", "Line spacing"),
        ["mods.ln.invertLineSpacing"] = ("反转行间隔", "Invert line spacing"),
        ["mods.ln.durationLimit"] = ("LN 时长上限 (秒)", "LN duration limit (s)"),

        ["mods.lnTransformer"] = ("LN 转换器", "LN Transformer"),
        ["mods.lnTransformerNote"] = ("按 Level 把音符转换成不同长短的 LN（移植自 Ez2Lazer）。",
            "Converts notes into LNs of various lengths by Level (ported from Ez2Lazer)."),
        ["mods.ln.level"] = ("Level", "Level"),
        ["mods.ln.cleanDivisor"] = ("清理分割 (0=关)", "Clean divisor (0=off)"),

        ["mods.lnLongShort"] = ("LN 长/短附加", "LN Long & Short"),
        ["mods.lnLongShortNote"] = ("在长 LN 与短 LN 之间按百分比随机转换。", "Randomly converts between long and short LNs."),
        ["mods.ln.longShort"] = ("长 / 短百分比 (%)", "Long / Short %"),

        ["mods.lnSimplify"] = ("LN 简化", "LN Simplify"),
        ["mods.lnSimplifyNote"] = ("通过转换简化 LN 节奏。", "Simplifies LN rhythms by converting."),
        ["mods.ln.limitDivide"] = ("限制分割", "Limit divide"),
        ["mods.ln.easierDivide"] = ("简化分割", "Easier divide"),
        ["mods.ln.longest"] = ("处理最长 LN", "Longest LN"),
        ["mods.ln.shortest"] = ("处理最短 LN", "Shortest LN"),

        ["mods.lnDoubleDistribution"] = ("LN 双分布", "LN Double Distribution"),
        ["mods.lnDoubleDistributionNote"] = ("用两组分布参数生成 LN（移植自 Ez2Lazer）。",
            "Generates LNs using two distribution parameter sets (ported from Ez2Lazer)."),
        ["mods.ln.divide1"] = ("分割 1", "Divide 1"),
        ["mods.ln.divide2"] = ("分割 2", "Divide 2"),
        ["mods.ln.mu1"] = ("μ1", "μ1"),
        ["mods.ln.mu2"] = ("μ2", "μ2"),
        ["mods.ln.muRatio"] = ("μ1 占比 (%)", "μ1 ratio (%)"),
        ["mods.ln.sigmaInt"] = ("σ 整数部分", "σ integer"),
        ["mods.ln.sigmaDouble"] = ("σ 小数部分", "σ decimal"),

        ["mods.ntom"] = ("Nk → Mk 转谱", "Nk to Mk Converter"),
        ["mods.ntomNote"] = ("把低键数谱面转换为更高键数（移植自 Ez2Lazer）。", "Converts a chart to more keys (ported from Ez2Lazer)."),
        ["mods.ntom.key"] = ("目标键数", "Target keys"),
        ["mods.ntom.probability"] = ("换列概率 (%)", "Shuffle probability (%)"),

        ["mods.ntomAnother"] = ("Nk → Mk 转谱 (Another)", "Nk to Mk Converter (Another)"),
        ["mods.ntomAnotherNote"] = ("另一种转谱算法，带空白列与清理选项（移植自 Ez2Lazer）。",
            "Another key-conversion algorithm with blank columns and cleanup (ported from Ez2Lazer)."),
        ["mods.ntoma.key"] = ("目标键数", "Target keys"),
        ["mods.ntoma.blank"] = ("空白列数", "Blank columns"),
        ["mods.ntoma.gap"] = ("间隙", "Gap"),
        ["mods.ntoma.clean"] = ("清理", "Clean"),
        ["mods.ntoma.cleanDivide"] = ("清理分割", "Clean divide"),
        ["mods.ntoma.adjust4Jack"] = ("1/4 Jack 调整", "1/4 Jack adjust"),
        ["mods.ntoma.adjust4Speed"] = ("1/4 Speed 调整", "1/4 Speed adjust"),

        ["mods.doublePlay"] = ("双打 (Double Play)", "Double Play"),
        ["mods.doublePlayNote"] = ("4K 按样式转 8K；1~5K 直接复制成 2/4/6/8/10K。",
            "4K to 8K by style; 1–5K duplicated to 2/4/6/8/10K."),
        ["mods.doublePlay.style"] = ("样式 (1-8)", "Style (1-8)"),

        ["mods.gracer"] = ("Gracer", "Gracer"),
        ["mods.gracerNote"] = ("给音符加入随机时机偏差，形成 grace 感（移植自 Ez2Lazer）。",
            "Adds random timing deviation to notes for a grace feel (ported from Ez2Lazer)."),
        ["mods.gracer.bias"] = ("偏差 (ms)", "Bias (ms)"),
        ["mods.gracer.interval"] = ("最小间隔 (ms)", "Min interval (ms)"),
        ["mods.gracer.probability"] = ("概率 (%)", "Probability (%)"),

        ["mods.extendKeys"] = ("扩展键数", "Extend Keys"),
        ["mods.extendKeysNote"] = ("在谱面中插入新列，并按插入位置附近的原列密度生成音符；插入位置不同，生成的 note 也不同。",
            "Inserts new columns and generates notes from the density of nearby source columns; different insertion positions produce different notes."),
        ["mods.extend.targetKeys"] = ("目标键数", "Target keys"),
        ["mods.extend.placement"] = ("插入位置", "Placement"),
        ["mods.extend.placeBoth"] = ("左右两侧", "Both sides"),
        ["mods.extend.placeLeft"] = ("全部左侧", "All left"),
        ["mods.extend.placeRight"] = ("全部右侧", "All right"),
        ["mods.extend.placeMiddle"] = ("全部中间", "All middle"),
        ["mods.extend.maxJack"] = ("最大 Jack 间隔 (ms)", "Max Jack interval (ms)"),
        ["mods.extend.minGap"] = ("长条缝下限 (ms)", "Min LN gap (ms)"),
        ["mods.mirrorNote"] = ("左右翻转轨道，对付「手法记忆」很有用。", "Flips lanes horizontally — great for breaking mindblocks."),
        ["mods.randomNote"] = ("按种子打乱轨道；留空则每次游玩都不同。", "Shuffles lanes with a seed; blank means different every play."),
        ["mods.chipNone"] = ("原速", "1.0x"),
        ["mods.quickRate"] = ("快捷", "Quick"),

        // ===== 练习模式 =====
        ["practice.title"] = ("练习模式", "Practice"),
        ["practice.open"] = ("练习", "Practice"),
        ["practice.start"] = ("起点", "Start"),
        ["practice.end"] = ("终点", "End"),
        ["practice.toEnd"] = ("到结尾", "to end"),
        ["practice.loop"] = ("循环本段", "Loop section"),
        ["practice.begin"] = ("开始练习", "Start Practice"),
        ["practice.fromPreview"] = ("从当前预览位置开始", "Start from current preview"),
        ["practice.looped"] = ("已循环回到段落起点", "Looped back to section start"),
        ["practice.note"] = ("练习成绩不计入最佳成绩；可用上方滑块或键盘方向键选择片段。",
            "Practice scores don't count as best; use the sliders or arrow keys to pick a section."),
        ["practice.pickTitle"] = ("选择练习段落", "Choose Practice Section"),
        ["replay.speed"] = ("观看速度", "Playback speed"),

        // ===== 评级 =====
        ["rating.shortTag"] = ("LV {0} · {1}", "LV {0} · {1}"),
        ["rating.stream"] = ("Stream", "Stream"),
        ["rating.jack"] = ("Jack", "Jack"),
        ["rating.chordjack"] = ("Chordjack", "Chordjack"),
        ["rating.tech"] = ("Tech", "Tech"),
        ["rating.stamina"] = ("Stamina", "Stamina"),
        ["rating.jumpstream"] = ("Jumpstream", "Jumpstream"),
        ["rating.title"] = ("谱面评级", "Chart Rating"),
        ["rating.level"] = ("等级", "Level"),
        ["rating.nps"] = ("密度 {0:0.0} NPS", "{0:0.0} NPS"),
        ["rating.chord"] = ("和弦 {0:0}%", "Chords {0:0}%"),
        ["rating.jackPct"] = ("Jack {0:0}%", "Jack {0:0}%"),
        ["rating.length"] = ("时长 {0}", "Length {0}"),
        ["rating.skills"] = ("技能倾向", "Skillsets"),
        ["rating.sortBy"] = ("按评级", "Rating"),

        // ===== 收藏 =====
        ["fav.title"] = ("收藏", "Favorites"),
        ["fav.only"] = ("只看收藏", "Favorites only"),
        ["fav.added"] = ("已加入收藏", "Added to favorites"),
        ["fav.removed"] = ("已取消收藏", "Removed from favorites"),
        ["fav.none"] = ("还没有收藏的谱面。在选歌界面点 ☆ 收藏。",
            "No favorites yet. Tap ☆ in Song Select to add one."),
        ["fav.star"] = ("☆", "☆"),
        ["fav.starred"] = ("★", "★"),
        ["collections.all"] = ("全部曲目", "All charts"),
        ["collections.favorites"] = ("☆ 收藏", "☆ Favorites"),
        ["collections.unplayed"] = ("未游玩", "Unplayed"),

        // ===== 校准 =====
        ["calib.title"] = ("延迟校准", "Offset Calibration"),
        ["calib.desc"] = ("跟着节拍点击下方按钮（或按空格），系统会统计你的平均偏差并建议一个偏移值。\n" +
            "目标是让「你听到的」和「你按下的」对齐。建议戴耳机、关掉其他声音。",
            "Tap the button (or press Space) along with the beat. The game measures your average timing and suggests an offset.\n" +
            "Goal: align what you hear with what you press. Headphones recommended."),
        ["calib.start"] = ("开始校准", "Start"),
        ["calib.stop"] = ("停止", "Stop"),
        ["calib.tap"] = ("点击 / 空格", "Tap / Space"),
        ["calib.samples"] = ("已采样 {0} 次", "{0} taps"),
        ["calib.result"] = ("平均偏差 {0:+0;-0;0} ms（中位数 {1:+0;-0;0} ms）",
            "Average {0:+0;-0;0} ms (median {1:+0;-0;0} ms)"),
        ["calib.apply"] = ("应用到全局偏移", "Apply to global offset"),
        ["calib.applied"] = ("已把全局偏移设为 {0:+0;-0;0} ms", "Global offset set to {0:+0;-0;0} ms"),
        ["calib.needMore"] = ("至少需要 8 次有效点击", "Need at least 8 valid taps"),
        ["calib.neutral"] = ("先点「开始校准」，节拍器会以固定间隔响。", "Press Start — a metronome will play at a steady interval."),

        // ===== 结果图表 =====
        ["result.timing"] = ("打击误差分布", "Timing Distribution"),
        ["result.early"] = ("偏早", "Early"),
        ["result.late"] = ("偏晚", "Late"),
        ["result.curve"] = ("准确率 / 连击曲线", "Accuracy / Combo"),
        ["result.rating"] = ("谱面评级", "Chart Rating"),
        ["result.avgOffset"] = ("平均偏差 {0:+0.0;-0.0;0.0} ms", "Average {0:+0.0;-0.0;0.0} ms"),
        ["result.noGraph"] = ("本局没有足够的采样数据（旧成绩或过短谱面）。",
            "Not enough samples for this run (old score or very short chart)."),
        ["result.mods"] = ("本局 Mod", "Mods used"),
        ["result.practice"] = ("练习成绩（不计入最佳）", "Practice run (not counted as best)"),
    };

    public static void SetLanguage(string locale)
        => Current = locale == En ? En : ZhCn;

    /// <summary>取当前语言的文案；缺 key 时直接返回 key，便于发现漏翻。</summary>
    public static string T(string key)
        => Table.TryGetValue(key, out var entry) ? (IsEnglish ? entry.En : entry.Zh) : key;

    public static string T(string key, params object[] args)
    {
        if (!Table.TryGetValue(key, out var entry)) return key;
        string format = IsEnglish ? entry.En : entry.Zh;
        try
        {
            return string.Format(format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }
}
