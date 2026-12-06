# Testing

## Automated tests

Run the xUnit suite from the repository root:

```sh
dotnet test -c Release
```

The tests cover dependency and network failures, redundancy, capacity, JSON project files and migration, and workspace edits such as undo and redo. Playback tests advance simulated time directly to check event order, recovery, pause and resume, cancellation, and replay. The optional AI adapter is tested without a live provider.

## Manual testing

InfraTwin has been manually tested on macOS and Windows by the developer. A separate desktop check on Debian Linux using a virtual X11 display exercised the database outage, pause and resume, recovery, the timing editor, and stopping during an outage.

To try playback, load **InfraTwin Test Lab** and run **Database incident** at 1×. The database should fail at 00:03 and recover at 00:11. Pause during the outage and check that elapsed time holds. Stop should keep the current failure visible, and Restart should begin from the scenario baseline.

Keyboard-only canvas navigation and screen-reader support are incomplete. See [Known limitations](KNOWN_LIMITATIONS.md).
