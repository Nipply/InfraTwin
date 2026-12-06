# Architecture

The Avalonia app wires the simulation session, analysis service, and project store into the workspace view model. Core runs independently of the desktop UI and network providers.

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
| Topology and simulation | [Topology.cs](../src/InfraTwin.Core/Topology.cs), [SimulationEngine.cs](../src/InfraTwin.Core/SimulationEngine.cs) |
| Network traversal and layout | [NetworkGraph.cs](../src/InfraTwin.Core/NetworkGraph.cs), [TopologyLayout.cs](../src/InfraTwin.Core/TopologyLayout.cs) |
| Sessions and timed playback | [SimulationSession.cs](../src/InfraTwin.Application/SimulationSession.cs), [ScenarioPlayback.cs](../src/InfraTwin.Application/ScenarioPlayback.cs) |
| Analysis and reports | [Analysis.cs](../src/InfraTwin.Application/Analysis.cs), [SimulationReport.cs](../src/InfraTwin.Application/SimulationReport.cs) |
| Optional AI adapter | [IncidentCommentary.cs](../src/InfraTwin.Application/IncidentCommentary.cs) |
| JSON storage and migration | [JsonProjectStore.cs](../src/InfraTwin.Infrastructure/JsonProjectStore.cs) |
| Desktop workspace | [WorkspaceViewModel.cs](../src/InfraTwin.Desktop/WorkspaceViewModel.cs), [TopologyCanvas.cs](../src/InfraTwin.Desktop/TopologyCanvas.cs) |

## State and history

The workspace keeps up to 50 undo entries. A group drag, layout, or multi-delete uses one entry. Deleting a component cleans up its relationships, scenario steps, and groups. Undo restores those references.

Operation and service states propagate through work queues. Routing uses breadth-first search for each traffic context. Automatic layout groups cycles, ranks the resulting graph, and places disconnected parts in separate bands.

Scenarios start with manual faults cleared. The desktop controls playback speed, and the engine recalculates the model from the fault set after each event. Replay reads the recorded fault sets without changing the live result. After a model edit, earlier entries remain readable in the timeline. **Run instantly** uses the same evaluator in a background session and publishes its results when it finishes.

## Persistence

Schema 2 adds origin and target flags, transit behavior, importance, optional capacity profiles, typed relationships, redundancy groups and scenario steps. Enums serialize as readable strings. Limits include 16 MB per JSON file, 500 components, 4,000 relationships, 100 groups, 100 scenarios and 100 steps per scenario. Scenario events optionally store a delay in milliseconds and a short note. Files without these fields load with a three-second delay and an empty note for each event.

Schema-1 required and optional relationships map to explicit legacy kinds. Migration retains IDs, positions, names, descriptions and configuration. It cannot infer which saved edges were intended as network links. Unknown schema versions, invalid enum values, invalid group configurations and invalid references are rejected. A successful save writes the current schema through a temporary file and same-directory replacement. Viewport, live faults, replay and undo histories are session data.

## Analysis and reports

Explanations and Markdown reports use the simulation results. The optional AI adapter sends a limited, anonymized summary to a configured provider only when authorized. Its response cannot change simulation state. The desktop app has no provider configured.
