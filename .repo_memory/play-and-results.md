---
schema: "repo_memory_wiki_page.v0.1"
page_type: "workflow"
generated_at: "2026-12-08T23:51:00+08:00"
source_profile: "PROFILE.md"
trust_state: "draft_wiki_page"
---

# Play, Mods, and Results

## Purpose

Open this page for chart timing and scroll behavior, gameplay input and scoring, practice, autoplay, replay persistence, result-screen presentation, or Mod changes. It also routes extension work involving chart conversion or visual gameplay effects.

## Key Paths

| Path | Responsibility | When to inspect |
|------|----------------|-----------------|
| `scripts/Screens/PlayScreen.cs` | Documented gameplay screen. | Input handling, play lifecycle, HUD or pause behavior. |
| `scripts/Play/` | Play-related logic such as autoplay, as indicated by recent commit facets. | Autoplay and separated gameplay behavior. |
| `scripts/Core/Mods.cs` | Mod framework named by `MODDING.md`. | Registry, options, incompatible Mods and hooks. |
| `scripts/Core/BuiltinMods.cs`, `scripts/Core/LNMods.cs`, `NtoMMods.cs`, `ColumnReorderMod.cs`, `DoublePlayGracerMods.cs` | Documented built-in and ported Mod examples. | Implementing or checking a chart transform. |
| `scripts/Core/ReplayData.cs`, `ScoreStore.cs` | Replay and score persistence paths identified in recent local commits. | Score/replay IDs, loading, deletion and migration. |
| `scripts/Screens/ResultScreen.cs` | Result screen named by recent local commits. | Result layout, score presentation and result actions. |

## Flow Or Boundaries

The README describes osu!mania timing around audio playback position, with output latency accounted for, and chart scroll derived from timing-point BPM and inherited SV unless Constant Speed is active. Keep visual scroll changes separate from note judgment time. Long notes require continued hold through their tail. Practice loops a selected chart interval and is excluded from best-score comparison according to the overview documentation.

The documented Mod API uses registered `ModDef` implementations and optional hooks for column maps, notes, output key count, visual scroll speed and audio rate. Options can produce UI controls and saved settings through the framework. `MODDING.md` says Mod IDs are used in score/replay data, `ApplyNotes` should return a new array or the original rather than mutating cached notes in place, and visual Mods should not alter the judgment timeline. These are documentation-level contracts that need source verification before edits.

The README describes each real play as producing a score and associated replay, with deletion or history trimming removing the corresponding replay. Result and history views can launch replay playback. Recent commits route replay initialization, score retry, autoplay timing, hold scoring and import atomicity concerns to `PlayScreen`, `ResultScreen`, `ReplayData`, `ScoreStore`, `Autoplay` and importer/library code. Treat those commit records as historical leads rather than current behavior guarantees.

## Verification

- Run `dotnet build` after gameplay, score, replay or Mod code changes.
- Add a temporary C# self-check scene under `scripts/Dev/` for focused timing, scoring or persistence checks, then remove it as required by `AGENTS.md`.
- For UI screenshots involving result or play screens, attach a scene with `Ui.BuildTheme()` so the screenshot reflects the app theme.

## Agent Notes

- Mod conversion order matters. `MODDING.md` documents `Order` as low-to-high and gives key-count conversion before long-note conversion as an example.
- `ChartNote` is documented as a struct containing start/end time, column and kind. Read current source before assuming fields or transform ordering.
- The latest snapshot's result-screen commit concerns full-page scrolling; see the corresponding commit in `resources/commits.md` for routing, not as a substitute for current layout inspection.
