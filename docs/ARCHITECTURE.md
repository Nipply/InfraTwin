# Architecture

InfraTwin keeps its five-project structure. The Avalonia composition root injects the simulation session, analysis service and project store into the workspace view model. Core is independent of the desktop and of network providers.

```mermaid
flowchart TB
    Desktop["Desktop · Editor, inspector, replay"]
    Application["Application · Session, analysis, report"]
    Core["Core · Graph model and evaluation"]
    Infrastructure["Infrastructure · JSON and migration"]
    Tests["Tests · Engine, files, workflow"]
    Desktop --> Application
    Desktop --> Infrastructure
    Infrastructure --> Application
    Application --> Core
    Tests --> Desktop
    Tests --> Infrastructure
```

| Area | Main source |
| --- | --- |
| Domain, limits and reference cleanup | InfraTwin.Core/Topology.cs |
| Operation, service, redundancy and capacity | InfraTwin.Core/SimulationEngine.cs |
| Context-filtered network traversal | InfraTwin.Core/NetworkGraph.cs |
| Layout and topology exploration | InfraTwin.Core/TopologyLayout.cs |
| Scenario execution, history and replay | InfraTwin.Application/ScenarioPlayback.cs and SimulationSession.cs |
| Deterministic explanation and Markdown reports | InfraTwin.Application/Analysis.cs and SimulationReport.cs |
| Optional provider contract | InfraTwin.Application/IncidentCommentary.cs |
| File validation and migration | InfraTwin.Infrastructure/JsonProjectStore.cs |
| UI orchestration and rendering | InfraTwin.Desktop/Workspace*.cs, TopologyCanvas.cs and MainWindow.axaml |

## State and history

Topology edits replace project snapshots. A group drag, layout, or multi-delete uses one of the last 50 undo entries. Validation precedes commit. Removing a component cleans up relationships, scenario steps and groups. Undo restores the prior topology, including references.

Operation and service evaluators use monotone work queues. Routing uses context-specific breadth-first traversal with a predecessor map. Layout collapses strongly connected regions, ranks the resulting directed graph and stacks disconnected parts in separate bands. It avoids card overlaps without doing full crossing minimization.

Interactive playback starts a live scenario at its no-manual-fault baseline. The desktop transport supplies scaled elapsed time to the application-level playback cursor. Each event uses the existing session to evaluate the model and record the resulting fault set. The engine receives a topology and a fault set, with no wall-clock input.

The same transport drives read-only historical replay. Replay evaluates sorted fault IDs against the current semantic revision without changing the live fault set. Older-revision entries remain readable as text. Previous event pauses an active scenario and views applied snapshots. Resume restores the last live result and continues the pending schedule.

Run instantly uses the same event evaluator in an isolated worker session. It publishes the final state and event history after successful completion. Cancellation discards staged results. An active-run guard prevents interactive and instant runs from overlapping. The desktop disables topology edits and manual failures while playback is active or paused.

## Persistence

Schema 2 adds origin and target flags, transit behavior, importance, optional capacity profiles, typed relationships, redundancy groups and scenario steps. Enums serialize as readable strings. Limits include 16 MB per JSON file, 500 components, 4,000 relationships, 100 groups, 100 scenarios and 100 steps per scenario. Scenario events optionally store a delay in milliseconds and a short note. Files without these fields load with a three-second delay and an empty note for each event.

Schema-1 required and optional relationships map to explicit legacy kinds. Migration retains IDs, positions, names, descriptions and configuration. It cannot infer which saved edges were intended as network links. Unknown schema versions, invalid enum values, invalid group configurations and invalid references are rejected. A successful save writes the current schema through a temporary file and same-directory replacement. Viewport, live faults, replay and undo histories are session data.

## Analysis boundary

Deterministic explanations and report content come from the structured simulation result. The optional commentary adapter accepts an explicit authorization flag and passes a bounded, anonymized projection to an injected provider. Missing configuration, timeout, invalid response and provider failure have explicit outcomes. Commentary has no write path into simulation state. The desktop registers no remote provider.
