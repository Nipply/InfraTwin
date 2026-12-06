# Known limitations

- **Network model** — Links carry internal or external traffic according to their direction and context. The model has no protocol behavior, subnet rules, ACL execution, route convergence, or individual link failures.
- **Service and failover** — State changes are immediate in the simulation. Startup ordering, failover delays, data consistency, and failure probabilities are outside the model.
- **Capacity** — Each component has one resource profile. A group splits demand equally across active members or assigns it to a single active member.
- **Playback** — Projects save scenario timing and steps. The latest 200 events stay in the current session. Events from earlier model revisions remain readable in the timeline.
- **Editing** — Keyboard-only canvas navigation and screen-reader support are incomplete. Duplicating a selection copies links within the selection and capacity profiles. It clears network origin roles and leaves groups and scenarios out of the copies.
- **Layout** — Auto layout spaces cards. Links can cross cards, so dense diagrams may need zooming or manual positioning.
- **Reports and AI** — Reports are available in Markdown. An optional AI adapter exists, and the desktop app currently has no configured provider. The app runs without AI.
