using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using InfraTwin.Core;

namespace InfraTwin.Desktop;

public sealed partial class MainWindow
{
    private readonly DispatcherTimer playbackTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private long lastTick;
    private double historicalWait;
    private bool playingHistory;
    private CancellationTokenSource? instantRun;
    private double PlaybackRate => PlaybackSpeed.SelectedIndex switch { 0 => .5, 2 => 2, 3 => 5, _ => 1 };

    private void InitializePlayback()
    {
        playbackTimer.Tick += (_, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(lastTick, now) * PlaybackRate;
            lastTick = now;
            if (model.IsScenarioPlaying)
                model.AdvanceScenario(elapsed);
            else if (playingHistory && model.HasNextHistory)
            {
                historicalWait += elapsed.TotalSeconds;
                if (historicalWait >= .9)
                {
                    historicalWait = 0;
                    model.StepReplay(1);
                }
            }
            if (!model.IsScenarioPlaying && (!playingHistory || !model.HasNextHistory))
                HaltTransport();
        };
        PlaybackSpeed.SelectionChanged += (_, _) => lastTick = Stopwatch.GetTimestamp();
        Closed += (_, _) =>
        {
            HaltTransport();
            model.StopScenario();
            instantRun?.Cancel();
        };
    }

    private void StartTransport()
    {
        lastTick = Stopwatch.GetTimestamp();
        historicalWait = 0;
        playbackTimer.Start();
        ReplayPlayButton.Content = "Pause";
    }

    private void HaltTransport()
    {
        playbackTimer.Stop();
        playingHistory = false;
        ReplayPlayButton.Content = model.IsScenarioActive ? "Resume" : "Play";
    }

    private void PreviousClicked(object? sender, RoutedEventArgs e)
    {
        if (model.IsScenarioActive)
            model.PauseScenario();
        HaltTransport();
        model.StepReplay(-1);
    }

    private void NextClicked(object? sender, RoutedEventArgs e)
    {
        if (model.IsScenarioActive)
            model.NextScenarioEvent();
        else
            model.StepReplay(1);
        HaltTransport();
    }

    private void LiveClicked(object? sender, RoutedEventArgs e)
    {
        HaltTransport();
        model.ReturnLive();
    }

    private void StopClicked(object? sender, RoutedEventArgs e)
    {
        instantRun?.Cancel();
        model.StopScenario();
        HaltTransport();
    }

    private void RestartClicked(object? sender, RoutedEventArgs e)
    {
        HaltTransport();
        model.RestartScenario();
        if (model.IsScenarioPlaying)
            StartTransport();
    }

    private void PlayClicked(object? sender, RoutedEventArgs e)
    {
        if (playbackTimer.IsEnabled)
        {
            if (model.IsScenarioActive)
                model.PauseScenario();
            HaltTransport();
            return;
        }
        if (model.IsScenarioActive)
        {
            model.ResumeScenario();
            StartTransport();
            return;
        }
        if (!model.HasNextHistory)
            model.Rewind();
        if (model.HasNextHistory)
        {
            playingHistory = true;
            StartTransport();
        }
    }

    private async void ScenariosClicked(object? sender, RoutedEventArgs e)
    {
        if (!model.CanEdit)
            return;
        HaltTransport();
        while (true)
        {
            var choices = new ComboBox { ItemsSource = model.Project.SavedScenarios.Select(item =>
                new Choice<Scenario>(item, item.Name)).ToArray(), SelectedIndex = 0 };
            var description = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
            void ShowDescription() => description.Text = choices.SelectedItem is Choice<Scenario> choice
                ? $"{choice.Value.Description}\n{choice.Value.Steps.Count} events · {WorkspaceViewModel.TimeLabel(choice.Value.Duration)} planned"
                : "Create a scenario with an ordered list of model failures and recoveries.";
            choices.SelectionChanged += (_, _) => ShowDescription();
            ShowDescription();
            var buttons = choices.Items.Count > 0
                ? new[] { ("New", "new"), ("Edit", "edit"), ("Delete", "delete"), ("Run instantly", "instant"), ("Play", "run") }
                : new[] { ("Close", "close"), ("New", "new") };
            var dialog = CreateDialog("Simulation scenarios", new StackPanel { Spacing = 10, Children = { choices, description } }, buttons);
            var action = await dialog.ShowDialog<string?>(this);
            var selected = (choices.SelectedItem as Choice<Scenario>)?.Value;
            switch (action)
            {
                case "new": await EditScenarioAsync(null); break;
                case "edit" when selected is not null: await EditScenarioAsync(selected); break;
                case "delete" when selected is not null:
                    if (await ConfirmDeleteAsync($"Delete scenario “{selected.Name}”?"))
                        model.DeleteScenario(selected.Id);
                    break;
                case "run" when selected is not null:
                    model.StartScenario(selected);
                    DetailsTabs.SelectedIndex = 1;
                    if (model.IsScenarioPlaying)
                        StartTransport();
                    return;
                case "instant" when selected is not null:
                    using (var cancellation = new CancellationTokenSource())
                    {
                        instantRun = cancellation;
                        InstantCancelButton.IsVisible = true;
                        try
                        {
                            await RunProjectAction(async () =>
                            {
                                await model.RunScenarioAsync(selected, cancellation.Token);
                                DetailsTabs.SelectedIndex = 1;
                            });
                        }
                        finally
                        {
                            instantRun = null;
                            InstantCancelButton.IsVisible = false;
                        }
                    }
                    return;
                default: return;
            }
        }
    }

    private async Task EditScenarioAsync(Scenario? scenario)
    {
        if (model.Project.Components.Count == 0)
        {
            await CreateDialog("Scenario needs components", Label("Add a component before creating a scenario."),
                [("Close", "close")]).ShowDialog<string?>(this);
            return;
        }
        var name = new TextBox { Text = scenario?.Name, MaxLength = 80, Watermark = "Scenario name" };
        var description = new TextBox { Text = scenario?.Description, MaxLength = 2000, Watermark = "Description", AcceptsReturn = true, Height = 65 };
        var stepNode = NodePicker(model.Project.Components);
        var stepAction = new ComboBox { ItemsSource = Enum.GetValues<ScenarioAction>(), SelectedIndex = 0 };
        var stepDelay = new NumericUpDown { Minimum = 0, Maximum = 600, Increment = 1, FormatString = "0.###",
            Value = ScenarioStep.DefaultDelayMilliseconds / 1000m };
        var stepNote = new TextBox { MaxLength = 240, Watermark = "Optional event note" };
        var steps = scenario?.Steps.ToList() ?? [];
        var stepList = new ListBox { Height = 132 };
        var plan = Label("");
        var editorError = Label("");
        editorError.Foreground = Visuals.Offline;
        editorError.IsVisible = false;
        var add = new Button { Content = "Add event" };
        var update = new Button { Content = "Apply to selected" };
        var remove = new Button { Content = "Remove" };
        var up = new Button { Content = "Earlier" };
        var down = new Button { Content = "Later" };
        var nodes = model.Project.Components.Select(node => node.Id).ToList();

        void ShowSteps(int selectedIndex)
        {
            long elapsed = 0;
            stepList.ItemsSource = steps.Select(step =>
            {
                elapsed += step.DelayMilliseconds;
                var at = WorkspaceViewModel.TimeLabel(TimeSpan.FromMilliseconds(elapsed), precise: true);
                var component = model.Project.Components.First(node => node.Id == step.ComponentId);
                return $"{at}  {step.Action} · {component.Name}";
            }).ToArray();
            stepList.SelectedIndex = selectedIndex;
            plan.Text = $"{steps.Count} events · total {WorkspaceViewModel.TimeLabel(TimeSpan.FromMilliseconds(elapsed), precise: true)}";
            add.IsEnabled = steps.Count < 100;
        }

        stepList.SelectionChanged += (_, _) =>
        {
            var index = stepList.SelectedIndex;
            update.IsEnabled = remove.IsEnabled = index >= 0;
            up.IsEnabled = index > 0;
            down.IsEnabled = index >= 0 && index < steps.Count - 1;
            if (index < 0 || index >= steps.Count)
                return;
            var step = steps[index];
            stepNode.SelectedIndex = nodes.IndexOf(step.ComponentId);
            stepAction.SelectedItem = step.Action;
            stepDelay.Value = step.DelayMilliseconds / 1000m;
            stepNote.Text = step.Description;
            editorError.IsVisible = false;
        };

        ScenarioStep? ReadEvent()
        {
            if (stepNode.SelectedItem is Choice<Guid> node && stepAction.SelectedItem is ScenarioAction action &&
                stepDelay.Value is >= 0 and <= 600 && stepDelay.Value.Value * 1000 is var milliseconds &&
                milliseconds == decimal.Truncate(milliseconds))
                return new ScenarioStep(node.Value, action, (int)milliseconds, stepNote.Text ?? "");
            editorError.Text = "Choose a component and enter 0–600 seconds with up to three decimal places.";
            editorError.IsVisible = true;
            return null;
        }

        add.Click += (_, _) =>
        {
            if (steps.Count >= 100 || ReadEvent() is not { } step)
                return;
            steps.Add(step);
            ShowSteps(steps.Count - 1);
        };
        update.Click += (_, _) =>
        {
            if (stepList.SelectedIndex is var index && index >= 0 && ReadEvent() is { } step)
            {
                steps[index] = step;
                ShowSteps(index);
            }
        };
        remove.Click += (_, _) =>
        {
            var index = stepList.SelectedIndex;
            if (index < 0)
                return;
            steps.RemoveAt(index);
            ShowSteps(Math.Min(index, steps.Count - 1));
        };
        void MoveStep(int delta)
        {
            var old = stepList.SelectedIndex;
            var target = old + delta;
            if (old < 0 || target < 0 || target >= steps.Count)
                return;
            (steps[old], steps[target]) = (steps[target], steps[old]);
            ShowSteps(target);
        }
        up.Click += (_, _) => MoveStep(-1);
        down.Click += (_, _) => MoveStep(1);
        update.IsEnabled = remove.IsEnabled = up.IsEnabled = down.IsEnabled = false;
        ShowSteps(steps.Count > 0 ? 0 : -1);

        var fields = new StackPanel { Spacing = 7, Children =
        {
            Label("Scenario name"), name, Label("Description"), description,
            Label("Execution order and planned timestamps"), stepList, Row(up, down, remove), plan,
            Label("Event component"), stepNode, Row(stepAction, Label("Delay (seconds)"), stepDelay),
            stepNote, Row(add, update), editorError,
            Label("Delays are measured from the previous event or from scenario start.")
        } };
        await ShowValidatedAsync(scenario is null ? "New scenario" : "Edit scenario", fields,
            () => model.SaveScenario(new Scenario(scenario?.Id ?? Guid.NewGuid(),
                (name.Text ?? "").Trim(), description.Text ?? "", steps.ToArray())));
    }

    private async void GroupsClicked(object? sender, RoutedEventArgs e)
    {
        if (model.SelectedId is not Guid consumer)
            return;
        if (!model.CanEdit)
            return;
        HaltTransport();
        while (true)
        {
            var choices = new ComboBox
            {
                ItemsSource = model.Project.Groups.Where(group => group.ConsumerId == consumer)
                    .Select(group => new Choice<RedundancyGroup>(group, group.Name)).ToArray(), SelectedIndex = 0
            };
            var buttons = choices.Items.Count > 0
                ? new[] { ("Close", "close"), ("Delete", "delete"), ("Edit", "edit"), ("New", "new") }
                : new[] { ("Close", "close"), ("New", "new") };
            var dialog = CreateDialog("Redundancy groups",
                new StackPanel { Spacing = 10, Children = { Label("The selected component consumes the group's service."), choices } }, buttons);
            var action = await dialog.ShowDialog<string?>(this);
            var selected = (choices.SelectedItem as Choice<RedundancyGroup>)?.Value;
            switch (action)
            {
                case "new": await EditGroupAsync(consumer, null); break;
                case "edit" when selected is not null: await EditGroupAsync(consumer, selected); break;
                case "delete" when selected is not null:
                    if (await ConfirmDeleteAsync($"Delete group “{selected.Name}”?"))
                        model.DeleteGroup(selected.Id);
                    break;
                default: return;
            }
        }
    }

    private async Task EditGroupAsync(Guid consumer, RedundancyGroup? group)
    {
        var candidates = model.Project.Components.Where(node => node.Id != consumer).ToArray();
        var name = new TextBox { Text = group?.Name, MaxLength = 80, Watermark = "Group name" };
        var policy = new ComboBox { ItemsSource = new[]
        {
            new Choice<GroupPolicy>(GroupPolicy.Any, "Any one"),
            new Choice<GroupPolicy>(GroupPolicy.All, "All members"),
            new Choice<GroupPolicy>(GroupPolicy.Minimum, "Minimum K of N")
        }, SelectedIndex = (int)(group?.Policy ?? GroupPolicy.Any) };
        var threshold = new NumericUpDown { Minimum = 1, Maximum = Topology.MaxComponents, Value = group?.Minimum ?? 1,
            FormatString = "0" };
        var mode = new ComboBox { ItemsSource = new[]
        {
            new Choice<GroupMode>(GroupMode.ActiveActive, "Active / active"),
            new Choice<GroupMode>(GroupMode.ActivePassive, "Active / passive")
        }, SelectedIndex = (int)(group?.Mode ?? GroupMode.ActiveActive) };
        var primary = NodePicker(candidates, group?.PrimaryId);
        var demand = new NumericUpDown { Minimum = 0, Maximum = (decimal)Topology.MaxResource,
            Value = (decimal)(group?.Demand ?? 0) };
        // Existing member ordering remains stable on edit. Newly selected standbys follow project order.
        var members = (group?.Members ?? []).Concat(candidates.Select(node => node.Id)).Distinct()
            .Select(id => (Id: id, Input: new CheckBox
            {
                Content = model.Project.Components.First(node => node.Id == id).Name,
                IsChecked = group?.Members.Contains(id) ?? false
            })).ToArray();
        var memberList = new ScrollViewer { Height = 125, Content = new StackPanel() };
        var checks = (StackPanel)memberList.Content;
        foreach (var member in members)
            checks.Children.Add(member.Input);
        var field = new StackPanel { Spacing = 7, Children =
        {
            Label("Group name"), name, Label("Availability policy"), policy, Label("K for minimum policy"), threshold,
            Label("Mode"), mode, Label("Primary for active/passive"), primary,
            Label("Shared demand (0 disables redistribution)"), demand,
            Label("Members (standby order follows this list)"), memberList
        } };
        await ShowValidatedAsync(group is null ? "New redundancy group" : "Edit redundancy group", field, () => model.SaveGroup(new RedundancyGroup(group?.Id ?? Guid.NewGuid(),
            (name.Text ?? "").Trim(), consumer, members.Where(member => member.Input.IsChecked == true).Select(member => member.Id).ToArray(),
            ((Choice<GroupPolicy>)policy.SelectedItem!).Value, (int)(threshold.Value ?? 0),
            ((Choice<GroupMode>)mode.SelectedItem!).Value,
            mode.SelectedIndex == 1 ? (primary.SelectedItem as Choice<Guid>)?.Value : null, (double)(demand.Value ?? -1))));
    }

    private async Task ShowValidatedAsync(string title, StackPanel content, Func<bool> accept)
    {
        var error = Label("");
        error.Foreground = Visuals.Offline;
        error.IsVisible = false;
        content.Children.Add(error);
        var dialog = CreateDialog(title, content, [("Cancel", "cancel"), ("Save", "save")], action =>
        {
            if (action != "save" || accept())
                return true;
            error.Text = model.Notice;
            error.IsVisible = true;
            return false;
        });
        await dialog.ShowDialog<string?>(this);
    }

    private async Task<bool> ConfirmDeleteAsync(string message) =>
        await CreateDialog("Confirm removal", Label(message), [("Cancel", "cancel"), ("Delete", "delete")])
            .ShowDialog<string?>(this) == "delete";

    private static TextBlock Label(string text) => new() { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private static StackPanel Row(params Control[] controls)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var control in controls)
            row.Children.Add(control);
        return row;
    }
    private static ComboBox NodePicker(IEnumerable<Component> nodes, Guid? selected = null)
    {
        var choices = nodes.Select(node => new Choice<Guid>(node.Id, node.Name)).ToArray();
        return new ComboBox { ItemsSource = choices,
            SelectedIndex = selected is Guid id ? Array.FindIndex(choices, choice => choice.Value == id) : 0 };
    }
    private sealed record Choice<T>(T Value, string Name) { public override string ToString() => Name; }
}
