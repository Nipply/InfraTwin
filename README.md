# InfraTwin

InfraTwin is a desktop application for building virtual models of your own IT infrastructure from scratch. Define the components, network links, and service dependencies, then run custom failure and recovery scenarios to see how outages affect service availability and network reachability.

Simulations run locally against the model without connecting to or changing live systems. Use the results to compare designs before making production changes. The outcomes reflect the relationships and assumptions you define in the model.

## Main features

- Interactive topology editor with typed relationships, dependency traces, a minimap, and automatic layout.
- Separate operational status, service availability, and internal and external network reachability.
- Configurable redundancy, failover, and optional resource capacity.
- Timed failure and recovery scenarios, historical replay, and Markdown reports.
- Versioned local JSON projects with migration for older designs.

## Use cases

- **Infrastructure planning and architecture validation** — Map dependencies and check how component failures affect a proposed design.
- **Disaster recovery and service continuity** — Rehearse recovery steps and see how redundancy and failover affect modeled services.
- **Change planning** — Run the same scenario before and after a design change to compare the outcomes.
- **Technical education and training** — Explore how network links, service dependencies, and capacity affect the behavior of a system.

## Build and run

Install Git and the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) for your operating system and processor. Desktop launches have been verified manually on macOS and Windows. The first restore downloads the project's NuGet dependencies.

Clone the repository, build the app, run the automated tests, and launch the desktop workspace:

```sh
git clone https://github.com/Nipply/InfraTwin.git
cd InfraTwin
dotnet restore
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run -c Release --project src/InfraTwin.Desktop
```

## Create your own infrastructure

1. Click **New** to start a blank project. Add components from the library, give them names and settings in the inspector, then click **Apply changes**.
2. Select a component, choose a relationship such as **Network link** or **Required service**, and click **Link…** to select the other endpoint. For service dependencies, select the consumer first and link it to its provider.
3. Use **Manage owned groups…** on the component that depends on a group to set redundancy and failover rules. Use **Capacity (optional)** in the inspector to set a component's limit and local demand.
4. For a quick check, select a component and click **Fail component** or **Recover**. To create a repeatable exercise, go to **Project → Scenarios → New** and add **Fail** and **Recover** events with delays. Save the scenario and select **Play**. Use **Impact** to see which components and services are affected.
5. Click **Save** to write the model and scenarios to a local JSON project. Use **Open** to reload and edit it, or **Project → Save as…** to keep a separate copy for comparison.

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
