using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace InfraTwin.Desktop;

public sealed partial class MainWindow
{
    private double libraryWidth = 202;
    private double inspectorWidth = 300;

    private void InitializeEditing()
    {
        WorkspaceColumns.ColumnDefinitions[0].MinWidth = 150;
        WorkspaceColumns.ColumnDefinitions[0].MaxWidth = 285;
        WorkspaceColumns.ColumnDefinitions[4].MinWidth = 260;
        WorkspaceColumns.ColumnDefinitions[4].MaxWidth = 375;
        InspectorPane.SizeChanged += (_, _) =>
        {
            var width = Math.Max(1, InspectorPane.Bounds.Width - 34);
            InspectorContent.Width = width;
            ImpactContent.Width = width;
        };
        if (FindToggle.Flyout is Flyout find)
            find.Opened += (_, _) =>
            {
                if (find.Content is StackPanel { Children: [TextBox input, ..] })
                    Dispatcher.UIThread.Post(() => { input.Focus(); input.SelectAll(); }, DispatcherPriority.Input);
            };
    }

    private void ShowFind() => FindToggle.Flyout?.ShowAt(FindToggle);
    private void SearchHitClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GraphSearchHit hit })
        {
            model.Select(hit.Id);
            Canvas.RevealSelection();
            DetailsTabs.SelectedIndex = 0;
            FindToggle.Flyout?.Hide();
            Canvas.Focus();
        }
    }

    private void LayoutClicked(object? sender, RoutedEventArgs e) { model.Layout(); Canvas.Fit(); }
    private void FitSelectionClicked(object? sender, RoutedEventArgs e) => Canvas.FitSelection();
    private void DuplicateClicked(object? sender, RoutedEventArgs e) { model.Duplicate(); Canvas.RevealSelection(); }
    private void MinimapClicked(object? sender, RoutedEventArgs e) => Canvas.ToggleMinimap();
    private void ToggleSnapClicked(object? sender, RoutedEventArgs e)
    {
        model.SnapToGrid = !model.SnapToGrid;
        model.SetNotice(model.SnapToGrid ? "Snap to grid enabled." : "Snap to grid disabled.");
    }

    private void ToggleLibraryClicked(object? sender, RoutedEventArgs e) =>
        TogglePane(LibraryPane, LibrarySplitter, 0, 1, ref libraryWidth);

    private void ToggleInspectorClicked(object? sender, RoutedEventArgs e) =>
        TogglePane(InspectorPane, InspectorSplitter, 4, 3, ref inspectorWidth);

    private void TogglePane(Control pane, GridSplitter splitter, int index, int splitterIndex, ref double width)
    {
        var column = WorkspaceColumns.ColumnDefinitions[index];
        if (pane.IsVisible)
            width = pane.Bounds.Width;
        pane.IsVisible = !pane.IsVisible;
        splitter.IsVisible = pane.IsVisible;
        column.MinWidth = pane.IsVisible ? pane.MinWidth : 0;
        column.Width = new GridLength(pane.IsVisible ? width : 0);
        WorkspaceColumns.ColumnDefinitions[splitterIndex].Width = new GridLength(pane.IsVisible ? 5 : 0);
    }
}
