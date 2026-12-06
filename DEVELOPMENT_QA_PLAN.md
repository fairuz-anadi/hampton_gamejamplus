# Development QA plan — The Promised Port

A lightweight way to work on the UI and audio without playing the whole voyage, on an 8 GB laptop.
This file is the Phase 0 audit: what the project already is, what the toolkit will add, and the risks.
Everything below was read from the project on 7 Dec 2026 (main at `196cca8`). Nothing here is invented: where a
feature the brief asks for doesn't exist in the game, it says so.

## 1. What the project is

| Area | Finding |
|---|---|
| Engine | Unity **6000.6.7f1** (Unity 6.6), Mono backend, new Input System only |
| Render pipeline | **URP 17.6**. Two quality levels: `Mobile` (Mobile_RPAsset: MSAA off, render scale 0.8, 1024 shadows, no extra-light shadows) and `PC` (PC_RPAsset: MSAA 4x, 4096 main and extra-light shadow maps). The editor uses **PC** (`m_CurrentQuality: 1`). |
| Packages | Cinemachine 6.6, AI Navigation, ProBuilder, Input System, uGUI 2.6. **No** DOTween / LeanTween, **no** Timeline package, **no** UI Toolkit screens. |
| Scenes in build | `MainMenu` (3D opening + menu), `Ship` (the voyage), `Results` (ending film + ending screen). Sandboxes in `Scenes/Sandbox` (not in build). |
| Scene loading | `GameSystems` hooks `SceneManager.sceneLoaded` and spawns the core systems (GameManager, MeterSystem, OrderDirector, IceWarnings, PauseMenu, debug tools) when the scene is `Ship` or ends in `_Systems`. Results gets `ResultsScreen`; MainMenu keeps `OpeningDirector`. |
| Game state | `GameManager`: `Menu → Part1 → Part2 → Part3 → Iceberg → Results`. The run is 12 Captain's orders (`Data/Resources/Orders`), three hidden meters (`MeterSystem`: Captain's Trust, Ship Safety, Crew Trust, 0–100) and 4 endings (`EndingEvaluator`). `RunRecord` (static) carries the run into Results. |
| Events | `GameEvents` (static C# events): StateChanged, PartChanged, TruthStarted, OrderIssued, OrderResolved, FakeNoticed, MetersChanged, Station*, IceWarning*, SmartlyDone. **The UI only listens to these**, which is what makes a workbench possible. |

### There is no health, score, level, checkpoint, enemy or invincibility system
The brief lists these. The game has none of them, so the toolkit will **not** fake them. The game's real equivalents:

| Brief asks for | What this game actually has |
|---|---|
| Health / score | The three meters (0–100 each) |
| Levels / checkpoints | Parts 1–3, then the iceberg (`GameManager.DebugSkipPart`, `StartIceberg`) |
| Victory / defeat | The 4 endings: Dawn (WhatIf), Many saved, The Captain's Night, Man Overboard |
| Enemies | None. The closest are the bots and the hidden Stoker (sabotage) |
| Level completion | Resolving orders (obey / fake / refuse / expire) |

## 2. The UI

- **System:** uGUI with **legacy `Text`** (fonts Pirata One, Patrick Hand, Bungee, Crimson Text, Cinzel, Special Elite). Almost every screen **builds its own Canvas in code** at runtime; only two prefabs exist: `Prefabs/UI/Resources/HUD.prefab` (built by `HudBuilder`) and `MiniMap.prefab` (built by `MiniMapBuilder`). Shapes come from `UiShapes` (rounded 9-sliced sprites made in code) and the theme from `Resources/UiTheme`.
- **IMGUI** (`OnGUI`) is still used by: `DebugTools`, `MainMenuScreen` (fallback menu), `CaptainDirector`, `OffMoments`, `TutorialHints`, `IcebergSequence`, `MusterVote` (switched off).
- **Self-spawning:** HUD, MiniMap, MiniMapZoom, MissionPanel, MutinyWarning, ChoiceFeedback, RememberNotes, TaskPointer, HelpBubble, CaptainNarrator, AudioManager spawn themselves **only in gameplay scenes** (`Ship` or `*_Systems`). PartCard, CrewWhispers, ChartView, PlayerThought, ShipClues are added by `GameSystems` in `Ship` only.

### Screens and what each one needs

| Screen | Script(s) | Driven by | Needs at runtime |
|---|---|---|---|
| Meters panel (**not in the HUD**: the meters are hidden by design; `MeterPanel` exists in code but `HUD.prefab` has no instance) | `MeterPanel`, `MeterBar` | `MetersChanged` | `MeterSystem.Instance` |
| HUD: order cards | `OrderCards`, `OrderCardUI` | `OrderIssued`, `OrderResolved` | an `ActiveOrder` (assignee may be null) |
| HUD: instruments, day dial | `ShipReadout`, `TimeOfDayDial` | GameManager, OffMoments, DayNightCycle | null-safe, but **hidden** unless a GameManager in Parts 1–3, OffMoments and a DayNightCycle exist |
| HUD: Captain's subtitles | `CaptainSubtitles` | CaptainDirector, AudioManager | Captain systems (not in workbench) |
| Mission panel | `MissionPanel` | orders, crew | CrewRegistry, GameManager, OrderDirector, SideJobs |
| Answer feedback card, "remember" notes | `ChoiceFeedback`, `RememberNotes` | orders | CrewRegistry, GameManager |
| Captain's patience / last warning | `MutinyWarning` | `MutinyWatch` | crew, GameManager |
| Speed stamp | `SmartStamp` | `SmartlyDone` | none |
| Part title cards | `PartCard` | `StateChanged` | freezes `Time.timeScale` while showing |
| Grey Cove reveal | `GreyCoveReveal` | CaptainDirector | — |
| Pause menu, settings | `PauseMenu`, `GameSettings` | Esc / Start | GameManager |
| Ending screen | `ResultsScreen` (+ `EndingPainter`) | **`RunRecord` only** | none: ideal for previews |
| Ending film | `EndingCinematic` | `RunRecord` | the Results scene's stage |
| Opening, main menu, settings | `OpeningDirector`, `OpeningMenu`, `SkipIntroButton` | MainMenu scene | the 3D opening |
| Talking to the Captain, chart, clues, code lock | `CaptainTalk`, `ChartView`, `ClueCloseUp`, `CodeLock` | in-world interaction | a player near the object |

## 3. Animation

- **UI animation is hand-written**: fades, slides, stamps and pops are done in `Update` with `Mathf.MoveTowards` / lerps, almost all on **`Time.unscaledDeltaTime`** (23 UI scripts). No coroutine-based UI tweens, no tween library, no Timeline. So "scrubbing" a UI animation means driving its own time value; there is no shared clip to scrub.
- **Characters:** Animator controllers `Captain`, `CrewCinematic`, `CrewLocomotion`, `CrewLocomotion_Human`; work loops built by `WorkAnimationsBuilder`; gestures in `Resources/CrewGestures`. These can be sampled with `AnimationClip.SampleAnimation` / `Animator.Update`, which the team already does in `WorkAnimationsPreview`.
- **Cinematics:** `CinematicPath` (timed camera keys) for the opening and ending films.

## 4. Audio

- `AudioBank` (Resources, built by **Port → Samprity → Build Audio**) holds every clip plus the mixer **`Audio/Mixer/PortMixer.mixer`** with groups `music, ambience, sfx, stations, footsteps, voice`.
- `AudioManager` (668 lines) spawns in gameplay scenes and Results: ambience, music per part, footsteps, station sounds, the Captain's speaker, the finale.
- `CaptainNarrator` + `CaptainVoiceBank` (202 recordings) play the Captain's voice by matching his text box. `UiStingers` (meter chimes), `SplashSound` (made in code), `AudioCategory` (Music / Effects sliders).

## 5. Debug and test tools that already exist

- **`DebugTools`** (Editor and Development builds only, added by `GameSystems` when `Debug.isDebugBuild`): F1 next part, F2 meter presets, F3 iceberg, F4 reveal Stoker, F5/F6/F7 obey/fake/refuse, F8 restart, **F9** panel, **F10** deliver ice warning, F11 Stoker hides a warning, 1/2/3 at the iceberg.
  → **F1–F11 are all taken.** The new debug panel cannot use F10 as the brief suggests. Proposed: **F12** (or the backquote key).
- **Headless check suites** in `Scripts/Editor/*Checks.cs` (Audio, Bot, Captain, Choice, Clue, DialogFit, Ending, Iceberg, Movement, Narrator, Opening, plus BalanceReport). They run with `-batchmode -executeMethod X.RunBatch`, enter Play mode, and `EndingChecks` / `OpeningChecks` already photograph frames by rendering the camera into a RenderTexture, temporarily switching overlay canvases to camera space so the UI is in the picture. **The toolkit reuses this pattern** rather than inventing a new one.
- `Port → Play Ship`, `SandboxLauncher`, `SandboxGameRunner`, `WorkAnimationsPreview`, `SkyShots`.

## 6. Performance: likely bottlenecks on this laptop

The laptop has **Intel UHD integrated graphics (1 GB shared)** and 7.7 GB RAM. Measured facts, not guesses:

1. **Shadows.** The `ShipDeck` prefab has 19 lights, **13 of them with soft shadows**, and the PC asset gives extra-light shadows a **4096** atlas. Unity logs "Reduced additional punctual light shadows resolution by 2 to make 18–36 shadow maps fit" every frame in Play mode, which means it is re-fitting the atlas constantly.
2. **MSAA 4x** at full render scale on the PC quality level.
3. **Many runtime canvases** (≈25 scripts each build one); a full-screen canvas rebuild on every text change can show up as CPU spikes.
4. **Batch mode / first open**: shader compilation and the asset search index ran for minutes on first open; that is one-off, not gameplay lag.

These are candidates to *measure* in Phase 5, not conclusions. The low-resource configuration (Phase 5) will switch to the existing **Mobile** quality level **at runtime in the editor only**, never by changing project settings.

## 7. What blocks UI from running on its own

- Gameplay-scene gating: name a scene `UI_Workbench` (not `*_Systems`) and **nothing self-spawns**: no ship, crew, AI, NavMesh, audio manager, Captain. That is exactly the light scene we want; the workbench then spawns only the production UI it needs.
- Screens that read `CrewRegistry` need a crew member: the workbench registers one **mock `ICrewActor`** (seat 1, human), the same interface the real players use.
- `ActiveOrder`'s constructor is `internal`, so the workbench (same assembly) can build real orders from the real `OrderData` assets without `OrderDirector`, and resolve them by raising the same `GameEvents` the director raises.
- `CaptainSubtitles`, `MissionPanel`, `MutinyWarning`, `ChoiceFeedback` reach into GameManager / Captain / crew systems; they come later, after checking each is null-safe, or with a thin adapter.
- `PartCard` sets `Time.timeScale = 0` while showing; the workbench must restore it.

## 8. The plan

| Phase | Deliverable | Approach |
|---|---|---|
| 1 | `Scenes/Sandbox/UI_Workbench.unity` + `Scripts/QA/UIWorkbench.cs` | Built from code by **Port → QA → Build UI Workbench** (team rule: no hand-edited scene YAML; not added to Build Settings). Spawns the **real** `HUD` prefab and a **real** `MeterSystem`, registers a mock crew member, and offers an IMGUI control panel: meters (sliders + empty / start / extreme presets), issue any of the 12 real orders, resolve it obey / fake / refuse / expire, background dark / bright / grey, and the ending screen for each of the 4 endings from deterministic `RunRecord` data. |
| 1 (check) | `Editor/QA/UIWorkbenchChecks.cs` | Headless: opens the workbench, steps through states, fails on any error, writes PNGs + `manifest.json` to `QA_Captures/` (outside Assets, git-ignored). |
| 2 | Debug panel | Extends `DebugTools` (doesn't replace it) on **F12**: part select, iceberg, ending simulation, meters, freeze (`timeScale 0`), time scale slider, trigger UI screens. Same `Debug.isDebugBuild` guard. |
| 3 | Screenshot pipeline | Generalise the checks' capture: chosen states × resolutions (1920×1080, 1280×720, 2560×1080, 1280×1024), manifest, HTML contact sheet, before/after folders. Dev panel never in shots (IMGUI isn't rendered into the camera texture). |
| 4 | Animation inspection | For the UI: step a screen's own animation with a fixed time step and capture at 0/25/50/75/100 %. For characters: `SampleAnimation` at normalized times. Reports *what the animation does*, separately from frame timing. |
| 5 | Performance | `ProfilerRecorder` (main thread, GC alloc, memory) + `FrameTimingManager` (CPU/GPU) in a separate run with no captures; CSV/JSON summary; runtime low-resource switch to `Mobile` quality. |
| 6 | Audio workbench | Uses `AudioBank` and `PortMixer`: per-clip preview, group volumes, loop, fades, two-clip overlap; reports clips missing from the bank. |
| 7 | `UI_AUDIT.md` | From real captures, with file references, classified Critical/High/Medium/Low. No redesigns without approval. |
| — | `QA_WORKFLOW.md` | How to use all of it, written last. |

## 9. Phase 1 status (7 Dec 2026)

Built and validated headless (`UIWorkbenchChecks`: 14/14 PASS, no errors, 17 captures):
- `Scenes/Sandbox/UI_Workbench.unity` (built by **Port → QA → Build UI Workbench**; open and play with **Port → QA → Open UI Workbench**), `Scripts/QA/UIWorkbench.cs`, `Scripts/Editor/QA/UIWorkbenchBuilder.cs`, `Scripts/Editor/QA/UIWorkbenchChecks.cs`. `QA_Captures/` added to `.gitignore`.
- Works: the real HUD's order cards (issue any of the 12 orders, obey / fake / refuse / expire, freeze timers, up to 2 cards), the real ending screen for all 4 endings from a deterministic run, meter presets (empty / start / low / high / extreme), 3 backgrounds, captures at 1920×1080, 1280×720, 2560×1080 and 1280×960 with `manifest.json`.
- Seen in the captures: the first order card folds to its timer circle a few seconds after a second card arrives (production behaviour, not a bug).

Not yet covered, next steps for Phase 1:
- **Instruments and day dial** stay hidden: they need a GameManager in a story part, OffMoments and a DayNightCycle. Needs a thin adapter that doesn't start a run.
- **Feedback card, "remember" notes, mission panel, Captain's patience, part cards, speed stamp, pause menu**: not spawned yet; each needs its own null-safety check first.
- **Soft text in captures.** HUD text looks softer than expected at 1920×1080. The batch window is 640×480; a second render pass didn't change it. Cause not confirmed (capture artifact vs the HUD's 8-direction outline). To settle in Phase 3 by comparing with a capture taken from the real Game view.
- **Not tried by a person in the editor yet**: the IMGUI control panel, dragging, F12.

## 10. Risks

- **Not tested in Play mode with a person at the keyboard.** I validate with the headless checks; anything they can't see (feel, real-time smoothness) is reported as untested.
- **Batch-mode timing is not real-time.** Captures prove layout and state, never smoothness. Performance numbers only come from Phase 5 runs.
- **Unity must be closed** while batch checks run (one Unity instance at a time on 8 GB).
- **Production code stays untouched in Phase 1.** If a screen can't run without editing its script, that is listed here rather than patched silently.
- **Dev-only code:** runtime QA scripts are wrapped in `#if UNITY_EDITOR || DEVELOPMENT_BUILD` and the workbench scene is not in Build Settings, so a Release build contains neither.
- **Repo rule:** the team's CLAUDE.md says not to commit; changes are left for a person to review. Generated captures go to `QA_Captures/`, which is git-ignored.
