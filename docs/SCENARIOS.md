# Scenario playback

A scenario is an ordered list of virtual failure and recovery events. Every run starts from the modeled topology with manual faults cleared. Existing operation, service, routing, redundancy, and capacity rules are evaluated at the baseline and again after each event.

## Edit a scenario

Open **Project → Scenarios**, then choose **New** or **Edit**. Select the target component and action, enter a delay in seconds, and optionally write an event note. Use **Add event** for a new item or **Apply to selected** to update one. Use **Earlier** and **Later** to move the selected event. The list displays planned timestamps and the total duration.

Each delay is relative to the preceding event. The first delay is measured from scenario start. For example, delays of 3 and 8 seconds put events at 00:03 and 00:11. Delays can range from 0 to 600 seconds, with millisecond precision. Zero-delay events run in list order. Event notes have a 240-character limit.

Save the project to persist the scenario, timing, and notes. Older project files that omit timing use a three-second delay and an empty note per event. Opening an older project preserves its saved project name.

## Watch or calculate a scenario

| Control | Behavior |
| --- | --- |
| Play | Runs the scenario live at the selected speed. The timeline shows elapsed time, the event, and applied-event count. |
| Pause and Resume | Freeze elapsed scenario time and continue with the remaining delay. Resume returns from any historical view to the latest live result. |
| Previous event | Pauses a live scenario and displays an already applied state. This does not undo its fault. |
| Next event | While paused, moves forward through viewed history or applies the next unapplied event. It leaves playback paused. |
| Live | Leaves the historical view and shows the most recent live state. |
| Stop | Cancels remaining timed events and keeps the last applied live faults. |
| Restart | Runs the last selected scenario again from its baseline. |
| Playback speed | 0.5×, 1×, 2×, and 5× apply to interactive playback and timeline replay. |
| Run instantly | Calculates the entire scenario in a worker session. The final state is displayed and the event history remains available. **Cancel run** discards staged results. |

Topology editing and manual failures are disabled during a run, including while paused. Component inspection, canvas navigation, and dependency traces remain available. Timed playback processes one event per dispatcher tick so ordered events do not collapse into a single frame. A busy desktop can delay presentation. The deterministic simulation does not depend on presentation speed.

At completion, the event panel shows the applied count and final incident state. The Impact panel shows how many steps were impaired, the number of remaining faults, and baseline-to-final metrics. Select **Previous event** after completion to review an outage without changing the final state.
