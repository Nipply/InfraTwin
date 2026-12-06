# Known limitations

| Area | Current boundary |
| --- | --- |
| Network fidelity | Models direction and declared traffic contexts. Protocol operation, subnet rules, ACL execution, route convergence and per-link faults are outside scope. There are two contexts, each of which can have multiple origins. |
| Service and failover | Worsening and restoration are instantaneous. Startup ordering, failover delay, data consistency and availability probabilities are outside scope. |
| Capacity | One resource per component. Partial service stays usable. Shared demand is allocated equally or to a single active member. |
| Playback and replay | The newest 200 events are session-only. Events from earlier semantic revisions remain readable as text. Scenario scripts and timing are saved. Timed playback evaluates one event per transport tick and keeps order if events share a timestamp. |
| Editing | Full keyboard-only canvas traversal and node-level screen-reader support are open. Inspector drafts require Apply. Duplication copies internal selected edges and capacity profiles and clears origin roles. It omits groups and scenarios. Undo restores deleted topology references. Deleted components lose their manual fault flags. |
| Visualization | Layout spaces cards without an obstacle router. Dense diagrams can require zooming or manual positioning. Group lines are projections. Edit membership on the owner. |
| Reporting and AI | Markdown is supported. PDF and a usable desktop AI provider require further work. No provider is configured and no project information is sent externally. |
| Platforms | Desktop launch has been observed on macOS and Windows. Formal platform, HiDPI and screen-reader testing remains open. |
