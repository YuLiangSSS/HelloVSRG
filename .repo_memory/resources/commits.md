---
schema: "repo_memory_commit_resource.v0.1"
repo_full_name: "YuLiangSSS/HelloVSRG"
generated_at: "2026-12-08T23:51:00+08:00"
source: "git_commit_facets"
resource_count: 30
trust_state: "draft_resource"
raw_source: "../raw/git-commits.json"
---

# Commit Resource Snapshot

Source: `.repo_memory/raw/git-commits.json`. These are local checkout commits collected through the requested snapshot SHA `37de92351b95fcbc50e7f8c3bcbd34e9c7a0dcc5`; use them as historical routing evidence and verify behavior in current source.

## Commit 37de923: refine main menu layout and restore queue

- SHA: `37de92351b95fcbc50e7f8c3bcbd34e9c7a0dcc5`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T23:43:03+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains the latest main-menu layout refinement and restoration of the music queue. Open when changing menu composition or queue restoration behavior in `MainMenuScreen`; evidence is the local commit title and changed-file metadata, so verify current UI state handling in source.
- Key files: `scripts/Screens/MainMenuScreen.cs`
- Diff: 1 files, +104/-115
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.37de923`

---

## Commit 38a4f40: Make full result page scrollable

- SHA: `38a4f40bf3710d99b5597cabb9fc1958deeefba1`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T22:43:17+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains making the results page vertically scrollable. Open when changing `ResultScreen` content sizing, scroll containers, or result-page navigation; evidence is local commit metadata only.
- Key files: `scripts/Screens/ResultScreen.cs`
- Diff: 1 files, +20/-22
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.38a4f40`

---

## Commit 2876306: Redesign result screen layout

- SHA: `28763066e54d61d5d327999c09e55da57c4cec50`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T22:26:12+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains a results-screen layout redesign with associated localization changes. Open when adjusting result hierarchy, score presentation, or `ResultScreen` copy in `Loc.cs`; evidence is the local commit record and changed-file list.
- Key files: `scripts/Core/Loc.cs`, `scripts/Screens/ResultScreen.cs`
- Diff: 2 files, +148/-108
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.2876306`

---

## Commit 2bd4a04: Add difficulty metric setting and collapsible range

- SHA: `2bd4a040587f052971f616f8642dcada45b552f4`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T20:00:04+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains a configurable difficulty metric and collapsible difficulty range spanning settings, difficulty calculations, filtering, and slider UI. Open for star/rating range behavior or its persisted setting, especially `ChartDifficulty`, `SongFilterEngine`, `DifficultyPrefillService`, and `StarRangeSlider`; current behavior needs source verification.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/Settings.cs`, `scripts/Core/ChartDifficulty.cs`, `scripts/Core/SongFilterEngine.cs`, `scripts/Core/DifficultyPrefillService.cs`, `scripts/UI/StarRangeSlider.cs`, `scripts/Screens/SettingsScreen.cs`, `scripts/UI/StarRangeSlider.cs.uid`
- Diff: 11 files, +447/-298
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.2bd4a04`

---

## Commit 5a5e8a6: Add star range filter to song select

- SHA: `5a5e8a6f1f7fef56c2d9e40c6d49e40ac3b2cb5d`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T18:26:56+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains adding a star-range filter to song selection with filter state, engine, screen, slider, and localized labels. Open when tracing how difficulty bounds affect song results or UI state; this is local historical evidence.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/SongSelectState.cs`, `scripts/Core/SongFilterEngine.cs`, `scripts/UI/StarRangeSlider.cs`, `scripts/UI/StarRangeSlider.cs.uid`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 6 files, +373/-40
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.5a5e8a6`

---

## Commit 002a344: Improve UI button and result readability

- SHA: `002a3445f86fefb7c063e1c64a54e171740c150c`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T17:09:35+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains readability changes to shared buttons and several screens, including notification and result surfaces. Open when investigating common button treatment or cross-screen readability in `Ui.Factory.cs`, `Ui.cs`, and the listed screen components; verify the current shared styles.
- Key files: `scripts/UI/Ui.cs`, `scripts/UI/Ui.Factory.cs`, `scripts/Screens/StatsScreen.cs`, `scripts/Screens/ResultScreen.cs`, `scripts/Screens/LibraryScreen.cs`, `scripts/UI/NotificationCenter.cs`, `scripts/Screens/ListeningScreen.cs`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 11 files, +145/-104
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.002a344`

---

## Commit a057a04: 结算页接续播放当前歌曲

- SHA: `a057a044007ad06e60694672d979a6939a7f9fe4`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T03:56:11+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains continuing playback of the current song from the result context through `MusicManager` and `PlayScreen`. Open when tracing music lifecycle across play completion or result navigation; the commit record identifies those files but does not establish current behavior.
- Key files: `scripts/Core/MusicManager.cs`, `scripts/Screens/PlayScreen.cs`
- Diff: 2 files, +174/-3
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.a057a04`

---

## Commit 6991edc: 结算成绩数据增加谱面 BPM 区间

- SHA: `6991edc3b52961a0fc8906ac7ad2525f1b53cd33`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T03:40:02+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains adding the chart BPM range to result score data and localized presentation. Open when changing result metadata or BPM wording in `ResultScreen` and `Loc.cs`; evidence is a small local commit affecting those two files.
- Key files: `scripts/Core/Loc.cs`, `scripts/Screens/ResultScreen.cs`
- Diff: 2 files, +9/-0
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.6991edc`

---

## Commit e061633: 修复曲库扫描与文件夹移除卡线程

- SHA: `e061633f2779f66b99fa37c287108a42621e35d2`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T01:26:25+08:00`
- Modules: Chart library and imports
- Path modules: `scripts`
- Description: Explains a library responsiveness fix involving scanning and folder removal across chart, skin, audio-duration, folder, application, and screen code. Open for scan-thread stalls, removal latency, or background-work routing, especially `ChartLibrary`, `SongFolders`, and `AudioDurationProbe`; inspect source before relying on the historical fix.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/LibraryMeta.cs`, `scripts/Core/SkinLibrary.cs`, `scripts/Core/SongFolders.cs`, `scripts/Core/ChartLibrary.cs`, `scripts/Core/AudioDurationProbe.cs`, `scripts/Core/SongSelectState.cs.uid`, `scripts/Game.cs`
- Diff: 14 files, +1048/-270
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.e061633`

---

## Commit 5401d02: 修复 HUD 编辑器预览使用当前谱面及音符高度

- SHA: `5401d023c12eda284d0b3e5fbb28b1754c783577`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T00:44:10+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains correcting HUD-editor preview inputs to use the current chart and note height. Open when debugging preview fidelity or the `HudEditorScreen`/`PlayScreen` handoff; evidence is local commit metadata.
- Key files: `scripts/Screens/PlayScreen.cs`, `scripts/Screens/HudEditorScreen.cs`
- Diff: 2 files, +28/-9
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.5401d02`

---

## Commit 1729374: 选歌界面速率变化实时更新 BPM 与谱面时长

- SHA: `172937480432e0c799ad006145c883301b900286`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T00:37:38+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains live BPM and chart-duration updates when playback rate changes in song selection. Open for rate-dependent selection statistics or `SongSelectScreen` refresh behavior; verify calculations in the current source.
- Key files: `scripts/Screens/SongSelectScreen.cs`
- Diff: 1 files, +31/-7
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.1729374`

---

## Commit fc06d1c: 保留曲库文件夹缓存，取消勾选不再触发重新解析

- SHA: `fc06d1c3b4f6999d65f0a6d14e4e4a4c6e6931d5`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-08T00:34:24+08:00`
- Modules: Chart library and imports
- Path modules: `scripts`
- Description: Explains retaining per-folder library caches so unchecking a source does not trigger reparsing, spanning chart and lazer libraries, import jobs, and `LibraryScreen`. Open for source toggle, cache lifetime, or reimport behavior; the commit is historical routing evidence.
- Key files: `scripts/Core/ChartLibrary.cs`, `scripts/Core/LazerLibrary.cs`, `scripts/Core/LazerImportJob.cs`, `scripts/Screens/LibraryScreen.cs`
- Diff: 4 files, +137/-39
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.fc06d1c`

---

## Commit b552159: lazer 读取增加逐张进度与错误通知

- SHA: `b5521590837439fa997752dbefd0da3c2f09d681`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T23:26:00+08:00`
- Modules: Chart library and imports
- Path modules: `scripts`
- Description: Explains per-chart progress and error notifications for lazer library reading through `LazerImporter`, `LazerImportJob`, and localization. Open when changing import progress reporting or per-item failure feedback; verify handling in current code.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/LazerImporter.cs`, `scripts/Core/LazerImportJob.cs`
- Diff: 3 files, +35/-3
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.b552159`

---

## Commit f3157ee: 修正 osu!mania ScoreV2 模板默认档位名称

- SHA: `f3157ee4e7ef45c82ad64a514d07eb4f56b48666`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T16:25:46+08:00`
- Modules: Judgment configuration
- Path modules: `scripts`
- Description: Explains a correction to the default tier name in the osu!mania ScoreV2 judge-set template. Open when checking template defaults in `JudgeSet.cs`; evidence is a local one-file change.
- Key files: `scripts/Core/JudgeSet.cs`
- Diff: 1 files, +3/-3
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.f3157ee`

---

## Commit d361dee: 判定编辑器支持固定 BPM 并限制 BPM 输入格式

- SHA: `d361dee8da8497ce1ebfc141a59db5efeed6b5bf`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T16:24:46+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains adding fixed-BPM support and constraining BPM input formats in the judge editor and judge-set persistence. Open for judge configuration validation or fixed-BPM controls in `JudgeEditorScreen`, `JudgeSet`, and `JudgeSets`; inspect current validation rules.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/JudgeSet.cs`, `scripts/Core/JudgeSets.cs`, `scripts/Screens/JudgeEditorScreen.cs`
- Diff: 4 files, +111/-6
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.d361dee`

---

## Commit 1bb92fb: 优化随机与推荐选歌性能，避免大曲库卡顿

- SHA: `1bb92fb70a32ef2db798c0c6cae14dd36b874c06`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T16:15:33+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains performance work for random/recommended song selection in large libraries across parsing, chart models, difficulty, filtering, and the selection screen. Open for library-scale selection latency or candidate ranking; the commit title and file list are the evidence.
- Key files: `scripts/Core/OsuParser.cs`, `scripts/Core/ChartModels.cs`, `scripts/Core/ChartDifficulty.cs`, `scripts/Core/SongFilterEngine.cs`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 5 files, +94/-30
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.1bb92fb`

---

## Commit a0c7975: 主菜单移除播放提示并新增歌曲进度条

- SHA: `a0c7975c7cf98986595ffbf88df1007a4c5997d9`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T16:10:15+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains removing a main-menu playback prompt and adding a song progress bar through `MusicManager`, `MainMenuScreen`, and localization. Open when changing menu music controls or progress presentation; verify the live playback flow.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/MusicManager.cs`, `scripts/Screens/MainMenuScreen.cs`
- Diff: 3 files, +42/-7
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.a0c7975`

---

## Commit 5881608: 全谱预览支持缩放、倍速、判定与 Mod 调整并显示 BPM

- SHA: `5881608e24d0c9f232d750d054844abd388c624e`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T16:04:39+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains full-chart preview controls for zoom, rate, judgment, Mods, and BPM, with screen routing and localized copy. Open for preview interaction or its handoff from song selection through `ChartPreviewScreen`, `SongSelectScreen`, and `Game.cs`; historical metadata does not prove current interaction details.
- Key files: `scripts/Core/Loc.cs`, `scripts/Game.cs`, `scripts/Screens/SongSelectScreen.cs`, `scripts/Screens/ChartPreviewScreen.cs`
- Diff: 4 files, +331/-53
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.5881608`

---

## Commit edda4b7: 选歌谱面统计新增 BPM 显示

- SHA: `edda4b748f5340ecd79fefdc762a625cf0b50110`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T15:52:47+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains adding BPM to chart statistics shown in song selection. Open for BPM metadata or chart-statistic presentation in `SongSelectScreen` and `Loc.cs`; evidence is the local changed-file record.
- Key files: `scripts/Core/Loc.cs`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 2 files, +29/-0
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.edda4b7`

---

## Commit f7376bc: 修复游玩按键同时录入多格，允许同键绑定多列并同时触发

- SHA: `f7376bc43fbb5da4661d6448e1cb47d1210bbadd`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T15:46:40+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains handling simultaneous multi-cell key-binding entry and allowing one key to trigger multiple columns. Open for key-binding capture or gameplay input dispatch in `KeyBindings`, `KeyBindButton`, and `PlayScreen`; verify current conflict semantics.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/KeyBindings.cs`, `scripts/UI/KeyBindButton.cs`, `scripts/Screens/PlayScreen.cs`
- Diff: 4 files, +80/-40
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.f7376bc`

---

## Commit cb6ca63: 修复预览选段播放语境并持久化选歌筛选条件

- SHA: `cb6ca63b9d4c83de428371bcd5fd2062bfc87e37`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T06:14:45+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains fixing preview segment playback context and persisting song-selection filters, touching selection state, settings, screen flow, and README documentation. Open when tracing preview context or saved search/filter preferences; confirm storage behavior in current source.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/Settings.cs`, `scripts/Core/SongSelectState.cs`, `README.md`, `scripts/Game.cs`, `scripts/Screens/SettingsScreen.cs`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 7 files, +195/-14
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.cb6ca63`

---

## Commit 4f4207a: 继续审查：修复回放初始化空引用、AUTO 重试与导入原子性

- SHA: `4f4207a111c851c9493b99006f3e8c2732fbacad`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T03:15:29+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains a review-fix bundle for replay initialization, AUTO retry, and import atomicity across score storage, play/result screens, chart/lazer libraries, and OSZ/skin importers. Open when investigating these failure paths; the commit title is a broad historical pointer, so inspect each implementation independently.
- Key files: `scripts/Core/ScoreStore.cs`, `scripts/Core/OszImporter.cs`, `scripts/Core/SkinLibrary.cs`, `scripts/Core/ChartLibrary.cs`, `scripts/Core/LazerLibrary.cs`, `scripts/Core/LazerImportJob.cs`, `scripts/Screens/PlayScreen.cs`, `scripts/Screens/ResultScreen.cs`
- Diff: 8 files, +119/-21
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.4f4207a`

---

## Commit 70350c9: 审查修复：回放与成绩重试、练习收尾、导入安全与界面细节

- SHA: `70350c92ffa8d671087c83dec0d13c70f412e48f`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-07T03:00:32+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains a broad review-fix bundle touching replay and score retry, practice completion, import handling, skin parsing, Mods, and interface details. Open for historical context around `ReplayData`, `ScoreStore`, importers, and `Mods`; the large commit is not a standalone implementation specification.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/Mods.cs`, `scripts/Core/SkinIni.cs`, `scripts/Core/ReplayData.cs`, `scripts/Core/ScoreStore.cs`, `scripts/Core/ChartModels.cs`, `scripts/Core/OszImporter.cs`, `scripts/Core/ScoreRecalc.cs`
- Diff: 22 files, +708/-189
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.70350c9`

---

## Commit b6b8470: Refresh calibration offset chip

- SHA: `b6b8470255cb6d0699916bd0a6b4b24713fd1482`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T23:20:22+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains refreshing the calibration offset chip in `CalibrationScreen`. Open for calibration-screen offset feedback or stale display concerns; evidence is local one-file commit metadata.
- Key files: `scripts/Screens/CalibrationScreen.cs`
- Diff: 1 files, +9/-3
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.b6b8470`

---

## Commit a7ea4ec: Fix autoplay timing and hold scoring

- SHA: `a7ea4ec7b8604d99b910301504ca8ae2b7977a6c`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T23:00:19+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains an autoplay timing and hold-scoring correction in `scripts/Play/Autoplay.cs`. Open when debugging AUTO event timing or long-note scoring; verify the current autoplay algorithm against gameplay scoring.
- Key files: `scripts/Play/Autoplay.cs`
- Diff: 1 files, +113/-116
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.a7ea4ec`

---

## Commit 4cec0c2: 修复lazer曲库缓存与回放ID校验

- SHA: `4cec0c2584789b2df4e2e48f46334bddd10c5f8f`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T22:39:42+08:00`
- Modules: Gameplay, scoring and results
- Path modules: `scripts`
- Description: Explains fixes involving lazer library caching and replay ID validation. Open for lazer cache lookup or replay identity checks in `LazerLibrary.cs` and `ReplayData.cs`; evidence is a local two-file change.
- Key files: `scripts/Core/ReplayData.cs`, `scripts/Core/LazerLibrary.cs`
- Diff: 2 files, +32/-9
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.4cec0c2`

---

## Commit 12d4713: Refresh library overview after changes

- SHA: `12d4713625adc5377a2055eb7d565f9c95fb2420`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T22:26:35+08:00`
- Modules: Chart library and imports
- Path modules: `scripts`
- Description: Explains refreshing the library overview in `LibraryScreen`. Open for library summary presentation or refresh behavior; the commit record is the only evidence and current screen logic should be checked.
- Key files: `scripts/Screens/LibraryScreen.cs`
- Diff: 1 files, +27/-10
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.12d4713`

---

## Commit 88b0eda: 分组与排序改用谱面原始标题和艺术家

- SHA: `88b0edafadcbafcc7cbc461b0a85f1228b7839f7`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T19:51:27+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains using original chart titles and artists for grouping and sorting. Open for display-name versus raw-metadata behavior in `ChartModels` and `SongFilterEngine`; verify normalization and sorting in current source.
- Key files: `scripts/Core/ChartModels.cs`, `scripts/Core/SongFilterEngine.cs`
- Diff: 2 files, +33/-9
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.88b0eda`

---

## Commit bf850e1: 新增历史成绩多字段排序

- SHA: `bf850e1aac15b234291597078c62132843f2f6ec`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T07:20:45+08:00`
- Modules: Chart selection and filtering
- Path modules: `scripts`
- Description: Explains adding multi-field sorting for historical scores in the song-selection screen and localization. Open when changing score-history ordering or sort labels in `SongSelectScreen` and `Loc.cs`; evidence is local commit metadata.
- Key files: `scripts/Core/Loc.cs`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 2 files, +119/-2
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.bf850e1`

---

## Commit c6fe64e: 优化筛选保留选曲与分组自动折叠

- SHA: `c6fe64eb536fd5bb5b6cf21fd350cdfd7c72375a`
- Evidence status: Local Git history at the requested snapshot; current implementation was not inspected for this historical entry.
- Author: `YuLiangSSS`
- Authored: `2026-12-06T07:09:56+08:00`
- Modules: Screens and shared UI
- Path modules: `scripts`
- Description: Explains preserving the selected song during filtering and automatically collapsing groups, spanning chart models, filter engine, settings, and song selection. Open for selection stability, group expansion, or related preferences; check current filter transitions before editing.
- Key files: `scripts/Core/Loc.cs`, `scripts/Core/Settings.cs`, `scripts/Core/ChartModels.cs`, `scripts/Core/SongFilterEngine.cs`, `scripts/Screens/SettingsScreen.cs`, `scripts/Screens/SongSelectScreen.cs`
- Diff: 6 files, +106/-12
- Parent count: 1
- Agent note: Use this commit to find related history, then inspect the current source and focused checks before drawing implementation conclusions.
- Raw lookup: `facetId=commit.c6fe64e`

---

