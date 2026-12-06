# QA test plan

## Automated test suite

```sh
dotnet build -c Release
dotnet test -c Release --no-build
```

The Release suite exercises the simulation layers and workspace editing behavior. Playback tests advance simulated time directly without waiting for real delays.

| Area | Assertions |
| --- | --- |
| State separation | Uplink isolation, internal/external contexts, direction, endpoint versus transit, external service and hosting |
| Functional propagation | Required and optional services, indirect paths, cycles, independent components, multiple faults and reset |
| Redundancy and capacity | Any, All, Minimum, passive promotion and failback, insufficient quorum, warning threshold, redistribution and recovery |
| Persistence | v1 migration, metadata preservation, groups, scenario timing and notes, older untimed scenarios, capacity, malformed JSON, unsupported schemas and invalid references |
| Workflows | Timed failure and recovery, equal-timestamp ordering, pause and resume, stopping, cancellation, overlap prevention, replay isolation, instant-run parity, layout, trace and undo/redo |
| Scale | Evaluation and recovery on a 500-component, 4,000-edge cyclic model |
| Optional AI adapter | Explicit authorization, missing provider, deadline and malformed response |

## Synthetic performance

Release measurements on the Debian verification runtime used cyclic fixtures with eight outgoing relationships per node, including six functional and two network links. Both contexts were configured and three components were manually failed. Each case discarded 10 warm-up runs and measured 30 more. Open includes warm local file reading, parsing and validation. Allocation counts are managed bytes allocated on the simulation thread per evaluation. They do not represent retained memory or the process working set.

| Components / relationships | Evaluation median / p95 | Evaluation allocations | Dependency trace median | Layout median | JSON open median |
| --- | ---: | ---: | ---: | ---: | ---: |
| 50 / 400 | 1.34 / 2.00 ms | 549 KiB | 0.20 ms | 0.31 ms | 1.22 ms |
| 250 / 2,000 | 6.13 / 8.01 ms | 2,990 KiB | 0.67 ms | 1.41 ms | 9.60 ms |
| 500 / 4,000 | 16.38 / 21.51 ms | 6,960 KiB | 1.01 ms | 3.43 ms | 5.01 ms |

Elapsed times varied between runs. The JSON results include warm filesystem and runtime effects. Frame rate and input latency were not measured.

## Desktop walkthrough

| Step | Action | Expected |
| --- | --- | --- |
| 1 | Launch the app and load InfraTwin Test Lab from Project | 12 components. The two configured coverage metrics show 100%. |
| 2 | Fail Internet uplink and select Storefront LB | Uplink is Offline. Storefront is Online and Available internally and Unreachable externally. Impact includes a nominal route and 0% external coverage. |
| 3 | Recover the uplink, then fail Orders database | Commerce API is Online with Unavailable service. Storefront and order desk lose service. Backup stays available. |
| 4 | Play Database incident from Project → Scenarios | The database fails at 00:03 and recovers at 00:11 at 1×. The timeline, canvas and Impact panel show both changes. |
| 5 | Pause during the outage, use Previous, Next, Resume, all speeds and Stop | Pause freezes elapsed time. History stays read-only. Stop keeps the last applied live state. Restart begins again at the scenario baseline. |
| 6 | Enter an invalid K or primary in a redundancy group, then valid values | Invalid values show an error without saving. Valid policies survive save/reopen. |
| 7 | Create a scenario, reorder steps, save and reopen | Name, description and steps survive. Execution starts from the no-manual-fault baseline. |
| 8 | Change a link to one-way and internal-only | The inspector and canvas reflect direction and access. Traversal respects both. |
| 9 | Search, shift-select, move, duplicate, fit and undo | Actions affect only the intended selection. Auto Layout undoes as one edit. |
| 10 | Resize and collapse the side panes. Pan, zoom and click the minimap | Viewport updates and panes can be restored from View. |
| 11 | Open a v1 file. Save a v2 copy and reopen it | The inspector shows migrated dependency types and permits reclassification. |
| 12 | Export Markdown while replaying an outage | Report labels historical state and includes scenario data, component states, redundancy and event history. |
| 13 | Open invalid JSON, cancel a dirty-project prompt, then confirm deletion | Errors are readable. Cancelling preserves the project. Undo restores deleted topology references. |

Repeat the walkthrough on macOS and Windows. Check high-DPI windows, system file dialogs, keyboard-only navigation, screen readers and dense-graph paint responsiveness. Those checks remain unverified.
