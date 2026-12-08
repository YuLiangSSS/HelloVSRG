---
schema: "repo_memory_profile.v0.2"
layout: "wiki_landing_page.v0.1"
disclosure_model: "progressive_wiki"
repo_name: "HelloVSRG"
repo_owner: "YuLiangSSS"
repo_full_name: "YuLiangSSS/HelloVSRG"
repo_url: "https://github.com/YuLiangSSS/HelloVSRG"
code_host_provider: "github"
source_repo_path: "D:\\GameSource\\HelloVSRG"
generated_at: "2026-12-08T23:51:00+08:00"
build_mode: "lightweight"
local_head: "37de92351b95fcbc50e7f8c3bcbd34e9c7a0dcc5"
local_branch: "master"
working_tree_state: "dirty"
trust_state: "draft"
code_host_resource_state: "unavailable"
resources:
  commits: "resources/commits.md"
  prs: "resources/prs.md"
  issues: "resources/issues.md"
raw:
  prepare_report: "raw/prepare-report.json"
  commit_facets: "raw/git-commits.json"
  provider_facets: ""
---

# HelloVSRG Repository Wiki

HelloVSRG is a code-built vertical scrolling rhythm game for osu!mania charts, implemented with Godot 4.7 and C#. Its desktop game surface includes chart libraries, skin and settings customization, gameplay, results, replays, and statistics. The documented first launch path uses Godot Editor with `scenes/Main.tscn`.

- Repository: `YuLiangSSS/HelloVSRG`
- Local snapshot: `37de92351b95fcbc50e7f8c3bcbd34e9c7a0dcc5` on `master`
- Build mode: `lightweight`; the worktree was dirty when the snapshot evidence was collected
- License: not identified in the inspected overview documents

## What This Repo Contains

| Area | What it does |
|------|--------------|
| Game shell (`scenes/`, `scripts/Game.cs`) | Main scene, application navigation, global drag-and-drop import, and notifications. |
| Chart library and runtime data (`scripts/Core/`, `Mapset/`, `Skin/`, `Cache/`) | Chart parsing, song and skin discovery/import, settings, and runtime data paths. |
| Screens and gameplay (`scripts/Screens/`, `scripts/Play/`) | Code-generated menus, selection, gameplay, results, replay, statistics, and supporting screens. |
| Shared UI (`scripts/UI/`) | Theme, controls, overlays, visual components, and custom drawing. |

## How It Works

The app starts from `scenes/Main.tscn`, whose root is the `Game` node per the project instructions. On startup, `Game._Ready` ensures runtime data directories through `AppPaths.EnsureDataDirectories()`. `AppPaths.DataRoot` places writable song, skin, and cache data beside an exported executable, in the project root during editor runs, or under `user://` if the executable directory is not writable. Songs can be discovered from the default `Mapset/`, external osu-format folders, imported `.osz` packages, or an osu!lazer library. The documented parser targets osu!mania mode 3 charts. Screens connect selection and customization workflows to play, results, replay, listening, and statistics. Mod definitions can alter chart notes and columns, audio rate, or visual scroll behavior through a registry-based extension interface. Settings, scores, replays, skins, and caches have separate documented persistence paths. These routes are based on lightweight documentation inspection and should be confirmed in live C# before behavioral changes.

## First-Use Path

```bash
dotnet build
```

Open the repository with Godot 4.7 .NET and run `scenes/Main.tscn` with F5. The project instructions describe a temporary C# self-check scene for focused headless validation, followed by removal of that scene and script. Lightweight mode did not run the build or application.

## Major Areas

| Area | Page | What It Covers |
|------|------|----------------|
| Runtime data and chart libraries | [Runtime Data and Chart Libraries](./runtime-and-library.md) | Data paths, chart and skin libraries, import workflows, caches, and startup routing. |
| Play and results | [Play, Mods, and Results](./play-and-results.md) | Timing, gameplay, practice, Mods, scoring, replay persistence, and result screens. |
| Interface and customization | [Interface and Player Customization](./interface-and-customization.md) | Generated UI, screens, settings, localization, osu!mania skins, and HUD editing. |

## Supporting Pages

- [Runtime Data and Chart Libraries](./runtime-and-library.md) - open for chart parsing, library sources, `.osz`/`.osk` import, runtime paths, or caches.
- [Play, Mods, and Results](./play-and-results.md) - open for scoring, replay, practice, timing, conversion Mods, or result behavior.
- [Interface and Player Customization](./interface-and-customization.md) - open for layouts, shared controls, localization, settings, skin semantics, or HUD customization.

## Agent Consumption Rules

1. Read this page first, then open only the supporting page relevant to the task. Memory is a map, not proof.
2. Verify current behavior against live source, configuration, tests, or executable checks before editing or making strong claims.
3. Treat commits and provider records as historical routing context. They do not prove current checkout behavior.
4. Prefer the source paths and verification commands listed in supporting pages over broad repository scanning.

## Coding Memory Boundary

This repo memory is a cold-start map for repository identity, architecture routing, verification gates, and local commit history. Task-learned fixes, failed approaches, ownership rules, and lifecycle invariants belong in runtime coding memory. Verify current C# implementation and focused checks before editing.

## Provider Context

- [Historical commits](./resources/commits.md) - 30 local Git commits collected through the specified snapshot.
- [Historical PRs/MRs](./resources/prs.md) - unavailable because GitHub CLI `gh` was not installed during collection.
- [Historical issues](./resources/issues.md) - unavailable because GitHub CLI `gh` was not installed during collection.
- Raw local commit facets: `./raw/git-commits.json`.
- No raw GitHub facets were produced.

## Evidence Inspected

- Root docs and agent instructions: `README.md`, `AGENTS.md`, `MODDING.md`, `UI_DESIGN.md`, and `docs/ui-redesign/README.md`.
- Module docs: none beyond the root-level guides listed above.
- Representative source: not inspected in lightweight mode.
- Manifests, scripts, and CI: not inspected in lightweight mode.
- Local commit snapshot: `raw/git-commits.json`, 30 facets ending at `37de92351b95fcbc50e7f8c3bcbd34e9c7a0dcc5`.
- Historical code-host snapshot: unavailable because `gh` is missing. PR and issue state cannot be inferred from the missing evidence.
