# Changelog

## Timed scenario playback

- Default scenario runs show timed failure and recovery states on the live canvas, in the inspector and in the event timeline.
- Added event delays and notes, playback progress, pause and resume, stop, restart and 5× speed. Instant runs remain available.
- Renamed the bundled project to InfraTwin Test Lab and organized technical documentation under docs/.

## Schema 2 workspace and simulation

- Separated component operation, service availability and scoped network access.
- Added typed network links, traffic contexts, hosting, external service dependencies and v1 migration.
- Corrected the demo uplink scenario and added reusable internet, database and web-pool exercises.
- Added configurable any/all/K-of-N redundancy, active/passive failback, optional capacity and demand redistribution.
- Added scenario authoring, replay with speed control, live-state return, distinct metrics and Markdown reports.
- Added topology search, dependency tracing, minimap, hierarchical layout, resizable and collapsible panels, multiselect, duplication and snap-to-grid.
- Preserved InfraTwin branding, canvas, component library, inspector, impact panel, dark styling, file commands and timeline.
- Removed full reevaluation for visual-only edits and added tests for the new behavior.

## Initial release

- Introduced the topology editor, manual failure and recovery, deterministic engine, demo and JSON projects.
