---
schema: "repo_memory_wiki_page.v0.1"
page_type: "architecture"
generated_at: "2026-12-08T23:51:00+08:00"
source_profile: "PROFILE.md"
trust_state: "draft_wiki_page"
---

# Interface and Player Customization

## Purpose

Open this page for code-generated screen layouts, shared controls and theme, translations, player settings, osu skin loading/editing, HUD layout, or interface performance. `README.md`, `AGENTS.md` and `UI_DESIGN.md` provide the orientation; live C# source remains authoritative for implementation details.

## Key Paths

| Path | Responsibility | When to inspect |
|------|----------------|-----------------|
| `scripts/UI/` | Shared theme, control factories, sliders, overlays and UI utilities per `README.md`. | Common spacing, visual style, reusable controls and drawing cost. |
| `scripts/UI/Components/` | Reusable SIGNAL components documented in `UI_DESIGN.md`. | Panels, navigation, menu rows or cover-art changes. |
| `scripts/Screens/` | Main menu, song selection, library, settings, help, play and result screen surfaces. | Screen composition and navigation. |
| `scripts/Core/Loc.cs` | Centralized Chinese/English label mapping documented by `README.md` and `AGENTS.md`. | Adding or revising user-facing copy. |
| `scripts/Core/Settings.cs` | User settings surface named in recent commits. | Persisted options and defaults. |
| `scripts/Core/SkinIni.cs`, `SkinLibrary.cs` | Skin parsing and library paths referenced in documentation and commit evidence. | osu!mania skin semantics and loading. |
| `scripts/Screens/HudEditorScreen.cs` | HUD editor path named in recent commit facets. | HUD placement, preview and customization. |

## Flow Or Boundaries

`UI_DESIGN.md` names SIGNAL as the shared design system and describes code-built panels, background, navigation and other reusable components. `AGENTS.md` says interface spacing should use shared `Ui` values and factories, user-facing text should go through `Loc.T("key")`, and sliders should use the custom `ValueSlider`. It also cautions against allocating `StyleBoxFlat` every frame in performance-sensitive paths. Check component ownership and existing factory APIs before adding screen-specific styling.

The README documents user settings for display, language, play, song selection, shortcuts, key bindings, and layout. UI labels live in the localization table. Skin configuration is read from osu!mania `skin.ini`, with additional project-specific tuning and lane-direction settings persisted separately. The docs call out semantic details such as one-based `ColourN`, `@2x` logical sizing, fallback from missing long-note segment graphics, and stage side-art scaling. Confirm parser behavior and resource selection in the current source when changing these details.

`UI_DESIGN.md` says screens extend `Screen`, use shared screen-margin and navigation helpers, register in `scripts/App/ScreenCatalog.cs`, and avoid screen-type conditionals in `Game.cs`. These are the documented extension conventions for new UI routes.

## Verification

- Run `dotnet build` after screen, settings, localization or skin code changes.
- For screenshot checks, attach `Ui.BuildTheme()` to the test scene as required by `AGENTS.md`.
- A focused UI self-check can use a temporary C# scene under `scripts/Dev/`, then should be removed after headless verification.

## Agent Notes

- Use shared `Ui` helpers for layout and `Loc.T("key")` for copy. Confirm current factory names in source before writing screen changes.
- Preserve documented skin semantics and `@2x` scaling behavior when touching osu!mania skin support.
- Reusable interface extension routes through `scripts/App/ScreenCatalog.cs` according to `UI_DESIGN.md`. Verify the current catalog and screen base type before adding a page.
