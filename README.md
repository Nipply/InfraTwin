# InfraTwin

InfraTwin is a desktop application for modeling virtual IT infrastructure, testing service continuity, and tracing the effects of failures and recovery. The editor, simulations, project files, and reports run locally after installation.

## Main features

- Interactive topology editor with typed relationships, dependency traces, a minimap, and automatic layout.
- Separate operational status, service availability, and internal and external network reachability.
- Configurable redundancy, failover, and optional resource capacity.
- Timed failure and recovery scenarios, historical replay, and Markdown reports.
- Versioned local JSON projects with migration for older designs.

## Build and run

Install the .NET 10 SDK and use a desktop session with the native dependencies required by Avalonia on your platform. InfraTwin has been launched successfully by users on macOS and Windows. Native smoke testing also ran on Debian Linux with virtual X11. Formal platform certification is pending.

```sh
dotnet restore
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run -c Release --project src/InfraTwin.Desktop
```

## Quick start

1. The **InfraTwin Test Lab** opens with **Orders database** selected. Reload it from **Project → Load InfraTwin Test Lab**.
2. Open **Project → Scenarios**, choose **Database incident**, and select **Play**. At 1× the database fails at 00:03 and recovers at 00:11. Watch the canvas and Impact panel between the two events.
3. Use **Pause**, **Resume**, **Previous event**, **Next event**, **Stop**, or **Restart** in the event timeline. Stop keeps the last applied live state. Restart begins from the scenario baseline. **Run instantly** computes the final result and records the intermediate history for review.
4. To build your own model, use the component library and the inspector. **Project → Export simulation report** writes a Markdown report for the displayed state.

| Test Lab scenario | What to observe |
| --- | --- |
| Database incident | Commerce API, the web pool, and the order desk lose service while the unaffected backup stays available. |
| Internet continuity | The storefront loses external reachability while its internal access and service remain available. |
| Web pool failover | The first frontend failure reduces redundancy. The second takes storefront service offline. Staged recovery restores service and redistributes demand. |

![Database incident playing in the InfraTwin Test Lab](docs/images/database-incident.png)

## Documentation

- [Workspace controls and project files](docs/WORKSPACE.md)
- [Scenario playback and editing](docs/SCENARIOS.md)
- [Architecture and persistence](docs/ARCHITECTURE.md)
- [Simulation rules and metrics](docs/SIMULATION_MODEL.md)
- [Testing and platform checks](docs/QA_TEST_PLAN.md)
- [Known limitations](docs/KNOWN_LIMITATIONS.md)
- [Roadmap](docs/ROADMAP.md) and [changelog](CHANGELOG.md)

The application uses C#, .NET 10, Avalonia, System.Text.Json, and xUnit. The Core project evaluates the graph, Application owns simulation sessions and playback, Infrastructure handles JSON persistence, and Desktop presents the workspace.
