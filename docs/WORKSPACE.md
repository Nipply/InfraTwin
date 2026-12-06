# Workspace guide

## Build and navigate a topology

- Add components from the library. Drag to move them. Shift-click to add or remove nodes from the selection. Drag selected nodes together.
- Use **Find** or **Ctrl+F** to locate components. **Ctrl+D** duplicates the selected components and links within the selection.
- **View → Auto layout** and multi-node drags are reversible with **Undo**. **Toggle snap to grid** aligns drags to a 24-unit grid.
- Use **View → Fit selection** or press **F** with the canvas focused. Click the minimap to center the canvas at that point. Its visibility is controlled by the View menu.
- Drag the dividers to resize the side panels. Use **View** to collapse or restore a panel.

On macOS, Command also works for file and editing shortcuts. Canvas editing is primarily pointer-driven.

## Model relationships and run manual failures

Select the consumer, choose a relationship, click **Link…**, then select the other endpoint. Functional and hosting arrows run from provider to consumer. Network arrows represent the allowed direction. Select a link to edit its type, traffic context, or direction.

The inspector shows operation, service, and internal and external access separately. Expand **Network and importance** to designate origins, transit nodes, expected targets, or service weight. Click **Apply changes** after editing. **Manage owned groups** configures redundancy requirements. **Capacity (optional)** configures a resource and displays modeled utilization.

Use **Dependency trace** to highlight upstream providers or downstream consumers. Select a node and use **Fail component** or **Recover** for a manual experiment. **Reset simulation** clears manual faults. **Impact** shows causes, affected services, and model metrics.

## Work with project files and reports

New, Open, Save, and Save As retain layouts, components, relationships, groups, scripts, and capacity settings. Schema-1 projects are migrated. Required and optional edges from those files are labeled **Legacy required** and **Legacy optional** and preserve their original propagation. Reclassify an edge if it was intended as a network link. Use Save As to keep an older copy.

The latest 200 events and live failure state belong to the session. **Project → Export simulation report** writes a Markdown report for the live or historical state currently visible.
