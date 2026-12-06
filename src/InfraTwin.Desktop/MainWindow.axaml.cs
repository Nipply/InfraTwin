using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using InfraTwin.Application;

namespace InfraTwin.Desktop;

public sealed partial class MainWindow : Window
{
    private static readonly FilePickerFileType ProjectFiles = new("InfraTwin project")
    {
        Patterns = ["*.infratwin.json", "*.json"],
        MimeTypes = ["application/json"]
    };

    private readonly WorkspaceViewModel model;
    private bool busy;
    private bool allowClose;

    public MainWindow() : this(App.CreateWorkspace()) { }

    public MainWindow(WorkspaceViewModel model)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        Canvas.ZoomChanged += value => ZoomReadout.Text = value;
        Canvas.Attach(model);
        Closed += (_, _) => Canvas.Detach();
        InitializePlayback();
        InitializeEditing();
        Closing += OnClosing;
    }

    private async void NewClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () =>
        {
            if (await ConfirmReplaceAsync())
            {
                model.NewProject();
                OpenWorkspace();
            }
        });

    private async void DemoClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () =>
        {
            if (await ConfirmReplaceAsync())
            {
                model.OpenDemo();
                OpenWorkspace();
            }
        });

    private async void OpenClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open InfraTwin project",
                AllowMultiple = false,
                FileTypeFilter = [ProjectFiles, FilePickerFileTypes.All]
            });
            if (files.FirstOrDefault() is not { } file)
                return;

            using (file)
            {
                var path = file.TryGetLocalPath() ??
                    throw new InvalidDataException("Choose a project stored on the local filesystem.");
                if (!await ConfirmReplaceAsync())
                    return;
                await model.OpenAsync(path);
                OpenWorkspace();
            }
        });

    private async void SaveClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () => { await SaveProjectAsync(); });

    private async void SaveAsClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () => { await SaveProjectAsync(saveAs: true); });

    private async void ExportClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () =>
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export simulation report", DefaultExtension = "md", SuggestedFileName = "InfraTwin-report.md",
                ShowOverwritePrompt = true, FileTypeChoices = [new FilePickerFileType("Markdown") { Patterns = ["*.md"] }]
            });
            if (file is null)
                return;
            using (file)
            {
                var destination = file.TryGetLocalPath() ??
                    throw new InvalidDataException("Choose a report location on the local filesystem.");
                await File.WriteAllTextAsync(destination, model.ExportReport());
                model.SetNotice($"Exported {Path.GetFileName(destination)}.");
            }
        });

    private async void RenameClicked(object? sender, RoutedEventArgs e) =>
        await RunProjectAction(async () =>
        {
            var input = new TextBox { Text = model.Project.Name, MaxLength = 100, MinWidth = 300 };
            var dialog = CreateDialog("Rename project", input, [("Cancel", "cancel"), ("Rename", "rename")]);
            dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
            input.KeyDown += (_, args) =>
            {
                if (args.Key == Key.Enter)
                    dialog.Close("rename");
            };
            if (await dialog.ShowDialog<string?>(this) == "rename")
                model.Rename(input.Text ?? "");
        });

    private async Task<bool> SaveProjectAsync(bool saveAs = false)
    {
        if (!saveAs && model.HasPath)
        {
            await model.SaveAsync();
            return true;
        }

        var suggested = string.Concat(model.Project.Name.Select(character => char.IsLetterOrDigit(character) ||
            character is '-' or '_' ? character : '-')).Trim('-');
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save InfraTwin project",
            DefaultExtension = "infratwin.json",
            SuggestedFileName = $"{(suggested.Length > 0 ? suggested : "infratwin")}.infratwin.json",
            FileTypeChoices = [ProjectFiles],
            ShowOverwritePrompt = true
        });
        if (file is null)
            return false;
        using (file)
        {
            var path = file.TryGetLocalPath() ??
                throw new InvalidDataException("Choose a destination on the local filesystem.");
            await model.SaveAsync(path);
            return true;
        }
    }

    private async Task<bool> ConfirmReplaceAsync()
    {
        if (!model.IsDirty)
            return true;
        var text = new TextBlock
        {
            Text = $"Save changes to {model.Project.Name} before continuing?",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        var dialog = CreateDialog("Unsaved changes", text,
            [("Cancel", "cancel"), ("Discard changes", "discard"), ("Save", "save")]);
        return (await dialog.ShowDialog<string?>(this)) switch
        {
            "discard" => true,
            "save" => await SaveProjectAsync(),
            _ => false
        };
    }

    private void OpenWorkspace()
    {
        DetailsTabs.SelectedIndex = 0;
        Canvas.Fit();
    }

    private async Task RunProjectAction(Func<Task> action)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            await action();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            model.SetNotice(error.Message);
            var text = new TextBlock { Text = error.Message, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MaxHeight = 260 };
            await CreateDialog("Project operation failed", text, [("Close", "close")]).ShowDialog<string?>(this);
        }
        finally
        {
            busy = false;
        }
    }

    private static Window CreateDialog(string title, Control content, (string Label, string Result)[] buttons,
        Func<string, bool>? accepts = null)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var dialog = new Window
        {
            Title = title,
            Width = 410,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel { Margin = new Thickness(18), Spacing = 16, Children = { content, row } }
        };
        for (var index = 0; index < buttons.Length; index++)
        {
            var (label, result) = buttons[index];
            var button = new Button { Content = label };
            if (index == buttons.Length - 1)
                button.Classes.Add("primary");
            button.Click += (_, _) =>
            {
                if (accepts?.Invoke(result) != false)
                    dialog.Close(result);
            };
            row.Children.Add(button);
        }
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); };
        return dialog;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (allowClose)
            return;
        if (busy || model.IsDirty)
            e.Cancel = true;
        if (busy || !model.IsDirty)
            return;

        // Let the current close request unwind before opening a modal or issuing a new close.
        await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(async () =>
            await RunProjectAction(async () =>
            {
                if (await ConfirmReplaceAsync())
                {
                    allowClose = true;
                    Close();
                }
            }), Avalonia.Threading.DispatcherPriority.Background);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || busy)
            return;
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            if (e.Key == Key.F) ShowFind();
            else if (!model.CanEdit) return;
            else if (e.Key == Key.D && e.Source is not TextBox) DuplicateClicked(null, e);
            else if (e.Key == Key.N) NewClicked(null, e);
            else if (e.Key == Key.O) OpenClicked(null, e);
            else if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) SaveAsClicked(null, e);
            else if (e.Key == Key.S) SaveClicked(null, e);
            else if (e.Source is not TextBox && e.Key == Key.Z && e.KeyModifiers.HasFlag(KeyModifiers.Shift)) model.Redo();
            else if (e.Source is not TextBox && e.Key == Key.Z) model.Undo();
            else if (e.Source is not TextBox && e.Key == Key.Y) model.Redo();
            else return;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && model.IsLinking)
        {
            model.CancelLink();
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.Source == Canvas)
        {
            Canvas.FitSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && e.Source == Canvas && model.CanEdit)
        {
            DeleteClicked(null, e);
            e.Handled = true;
        }
    }

    private void AddClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CatalogEntry entry })
            return;
        model.Add(entry, Canvas.Placement());
        DetailsTabs.SelectedIndex = 0;
        Canvas.RevealSelection();
        Canvas.Focus();
    }

    private void RevealImpactClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ImpactExplanation item })
            return;
        model.Select(item.ComponentId);
        Canvas.RevealSelection();
        DetailsTabs.SelectedIndex = 0;
    }

    private void InspectDependencyClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DependencyRow row })
            model.Select(null, row.Edge);
    }

    private void RemoveDependencyClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DependencyRow row })
            model.RemoveEdge(row.Edge);
    }

    private void ApplyClicked(object? sender, RoutedEventArgs e) => model.ApplyProperties();
    private void ApplyEdgeClicked(object? sender, RoutedEventArgs e) => model.ApplyEdgeKind();
    private async void DeleteClicked(object? sender, RoutedEventArgs e)
    {
        if (!model.CanEdit)
            return;
        if (model.HasSelection &&
            !await ConfirmDeleteAsync(model.DeletePrompt + " This edit can be undone."))
            return;
        model.DeleteSelection();
    }
    private void UndoClicked(object? sender, RoutedEventArgs e) => model.Undo();
    private void RedoClicked(object? sender, RoutedEventArgs e) => model.Redo();
    private void RunClicked(object? sender, RoutedEventArgs e) => model.Run();
    private void ResetClicked(object? sender, RoutedEventArgs e) => model.Reset();
    private void FitClicked(object? sender, RoutedEventArgs e) => Canvas.Fit();
    private void ZoomInClicked(object? sender, RoutedEventArgs e) => Canvas.ZoomBy(1.2);
    private void ZoomOutClicked(object? sender, RoutedEventArgs e) => Canvas.ZoomBy(1 / 1.2);
    private void CancelLinkClicked(object? sender, RoutedEventArgs e) => model.CancelLink();
    private void LinkClicked(object? sender, RoutedEventArgs e) { model.BeginLink(); Canvas.Focus(); }
    private void FailClicked(object? sender, RoutedEventArgs e) => model.SetFailed(true);
    private void RecoverClicked(object? sender, RoutedEventArgs e) => model.SetFailed(false);
    private void ShowImpactClicked(object? sender, RoutedEventArgs e) => DetailsTabs.SelectedIndex = 1;
}
