---
schema: "repo_memory_wiki_page.v0.1"
page_type: "architecture"
generated_at: "2026-12-08T23:51:00+08:00"
source_profile: "PROFILE.md"
trust_state: "draft_wiki_page"
---

# Runtime Data and Chart Libraries

## Purpose

Open this page for changes to application startup, song and skin folders, chart discovery, osu package imports, lazer library reading, runtime caches, or path behavior in editor and exported builds. The map comes from project documentation and the repository instructions, so confirm the current implementation before changing lifecycle or filesystem behavior.

## Key Paths

| Path | Responsibility | When to inspect |
|------|----------------|-----------------|
| `scenes/Main.tscn` | Documented main scene containing the `Game` root. | Startup scene or app entry behavior. |
| `scripts/Game.cs` | Documented screen routing, global drag-and-drop import, and notifications. | Import handoff or application-level navigation. |
| `scripts/Core/AppPaths.cs` | Data root rules and writable runtime locations. | Exported paths, fallback, directory creation or `.gdignore`. |
| `scripts/Core/` | Documented chart parsing, library, import, skin, settings, hotkey and localization logic. | Parser, library, import and persistent-state changes. |
| `Mapset/`, `Skin/`, `Cache/` | Runtime song, skin and cache data areas. | Discovery or disk persistence. |

## Flow Or Boundaries

`README.md` describes Godot Editor F5 opening `scenes/Main.tscn`. `Game._Ready` calls `AppPaths.EnsureDataDirectories()` per `AGENTS.md`, so directory creation is an application startup responsibility and should not be deferred to a library scan. `AppPaths.DataRoot` selects the project root while running in the editor, the executable directory for exported builds, or `user://` when that executable location is not writable. Documentation warns against treating `res://` as writable storage in exported games.

The documented library can combine the default `Mapset/`, external osu-format folders, imported `.osz` songs, and osu!lazer realm/file-hash data. The README says non-mania charts are skipped and describes grouping imported maps by audio. Skins can come from `.osk` packages, and project instructions constrain imported assets to play-related mania, lighting, hit and skin configuration files. Runtime caches are placed under `Cache/`. Keep generated cache and player-owned library content separate from packed resources and confirm the actual importer and scanner code before modifying these flows.

## Verification

- Build with `dotnet build` after changing parser, data-path or import C# code.
- For a focused runtime check, use a temporary self-check scene under `scripts/Dev/`, attach `Ui.BuildTheme()` when checking UI, run it headlessly, and delete the temporary scene and script afterward as `AGENTS.md` directs.
- Preserve `.gdignore` files in `Mapset/` and `Skin/`; the editor otherwise attempts to import potentially large runtime libraries.

## Agent Notes

- `AppPaths.EnsureDataDirectories()` is documented as a startup invariant. Keep `Mapset/` and `Skin/` creation independent of scan timing.
- `Mapset/` and `Skin/` contents are runtime user data and must not be committed. Their `.gdignore` markers and `README.txt` are the tracked exceptions noted by project instructions.
- Reusing a skin destination for `.osk` import requires clearing the old contents first, according to the repository instructions.
