# InfraTwin

InfraTwin is a desktop application for modeling virtual IT infrastructure, testing service continuity, and tracing the effects of failures and recovery. The editor, simulations, project files, and reports run locally after installation.

## Main features

- Interactive topology editor with typed relationships, dependency traces, a minimap, and automatic layout.
- Separate operational status, service availability, and internal and external network reachability.
- Configurable redundancy, failover, and optional resource capacity.
- Timed failure and recovery scenarios, historical replay, and Markdown reports.
- Versioned local JSON projects with migration for older designs.

## Build and run

Install the .NET 10 SDK and run these commands from the repository root. InfraTwin has been manually tested on macOS and Windows by the developer.

```sh
dotnet restore
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run -c Release --project src/InfraTwin.Desktop
```

## Quick start

1. The **InfraTwin Test Lab** opens with **Orders database** selected. Reload it from **Project → Load InfraTwin Test Lab**.
2. Open **Project → Scenarios**, choose **Database incident**, and select **Play**. At 1× the database fails at 00:03 and recovers at 00:11. Watch the canvas and Impact panel between the two events.
3. Use **Pause**, **Resume**, or **Stop** to inspect the outage. Try **Internet continuity** for external reachability loss or **Web pool failover** for staged recovery.

![Database incident playing in the InfraTwin Test Lab](docs/images/database-incident.png)

## Documentation

- [Workspace controls and project files](docs/WORKSPACE.md)
- [Scenario playback and editing](docs/SCENARIOS.md)
- [Architecture and persistence](docs/ARCHITECTURE.md)
- [Simulation rules and metrics](docs/SIMULATION_MODEL.md)
- [Testing and platform checks](docs/QA_TEST_PLAN.md)
- [Known limitations](docs/KNOWN_LIMITATIONS.md)
- [Roadmap](docs/ROADMAP.md) and [changelog](CHANGELOG.md)

The application uses C#, .NET 10, Avalonia, System.Text.Json, and xUnit.
