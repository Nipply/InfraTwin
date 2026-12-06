using InfraTwin.Core;
using InfraTwin.Application;

namespace InfraTwin.Desktop;

public sealed record RelationshipOption(DependencyKind Kind, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class WorkspaceViewModel
{
    private int? replayIndex;
    private SimulationResult? liveResult;
    public bool IsReplay => replayIndex is not null;
    private ScenarioPlayback? playback;
    private Guid? lastScenarioId;
    private IReadOnlyList<SimulationEvent> BrowseEvents => playback is { IsActive: true } active ? active.History : session.ReplayableEvents;
    public bool CanEdit => !session.IsScenarioActive;
    public bool IsScenarioActive => playback?.IsActive == true;
    public bool IsScenarioPlaying => playback?.State == ScenarioPlaybackState.Playing;
    public bool CanPlay => IsScenarioActive || (CanEdit && BrowseEvents.Count > 1);
    public bool CanPrevious => (CanEdit || IsScenarioActive) && (replayIndex ?? BrowseEvents.Count - 1) > 0;
    public bool CanNext => IsScenarioActive || HasNextHistory;
    public bool HasNextHistory => replayIndex is int index && index < BrowseEvents.Count - 1;
    public bool CanRestart => lastScenarioId is Guid id && Project.SavedScenarios.Any(scenario => scenario.Id == id) &&
        (IsScenarioActive || CanEdit);
    public string ReplayLabel => replayIndex is int index
        ? $"Historical {index + 1}/{BrowseEvents.Count} · {BrowseEvents[index].Action}"
        : playback is { } run ? $"{run.Scenario.Name} · {run.State}" : "Live simulation";
    public string PlaybackElapsed
    {
        get
        {
            if (replayIndex is int index)
                return BrowseEvents[index].ScenarioTime is TimeSpan historicalTime ? "+" + TimeLabel(historicalTime) : "";
            return playback is { } run ? $"{TimeLabel(run.Elapsed)} / {TimeLabel(run.Scenario.Duration)}" : "";
        }
    }
    public string PlaybackEvent => IsReplay ? DescribeEvent(BrowseEvents[replayIndex!.Value]) : playback is { } run
        ? run.State switch
        {
            ScenarioPlaybackState.Completed => $"Completed {run.Applied}/{run.Scenario.Steps.Count} events · {Summary}",
            ScenarioPlaybackState.Stopped => $"Stopped after {run.Applied}/{run.Scenario.Steps.Count} events · current state kept",
            _ => run.Applied == 0 ? $"0/{run.Scenario.Steps.Count} events · {run.History[0].Action}" : DescribeEvent(run.History[^1])
        }
        : "";

    private static string DescribeEvent(SimulationEvent item) =>
        item.Note.Length > 0 ? $"{item.Action} · {item.Note}" : item.Action;
    internal static string TimeLabel(TimeSpan time, bool precise = false) =>
        $"{(int)time.TotalMinutes:00}:{time.Seconds:00}.{(precise ? time.Milliseconds.ToString("000") : (time.Milliseconds / 100).ToString())}";

    public bool DraftTransit { get; set; }
    public bool DraftInternalOrigin { get; set; }
    public bool DraftExternalOrigin { get; set; }
    public bool DraftInternalTarget { get; set; }
    public bool DraftExternalTarget { get; set; }
    public decimal? DraftImportance { get; set; }
    public bool DraftCapacityEnabled { get; set; }
    public ResourceKind DraftResource { get; set; }
    public decimal? DraftLimit { get; set; }
    public decimal? DraftDemand { get; set; }
    public decimal? DraftThreshold { get; set; }
    public IReadOnlyList<ResourceKind> ResourceKinds { get; } = Enum.GetValues<ResourceKind>();
    public string SelectedUtilization => SelectedId is Guid id && Result.Components[id].Capacity is { } capacity
        ? capacity.Utilization is double percent ? $"{percent:0}% · {capacity.Demand:0.##}/{capacity.Limit:0.##} {capacity.Resource.ToString().ToLowerInvariant()} units"
            : "Unavailable while offline" : "No capacity profile";
    public string ExportReport() => SimulationReport.Markdown(Project, Result, session.Events, session.LastScenario, ReplayLabel);
    public bool IsNetworkDraft => EdgeRelationship?.Kind == DependencyKind.Network;
    public bool EdgeOneWay { get; set; }
    public NetworkContext EdgeTraffic { get; set; }
    public IReadOnlyList<NetworkContext> EdgeContexts { get; } = [NetworkContext.Both, NetworkContext.Internal, NetworkContext.External];
    public string RelationshipHelp => SelectedEdge?.Kind switch
    {
        DependencyKind.Network => "Carries traffic when endpoints and transit devices are operating.",
        DependencyKind.Hosting => "The guest's operation depends on its host.",
        DependencyKind.ExternalService => "The consumer needs the provider's service and a modeled internal route to it.",
        DependencyKind.LegacyRequired or DependencyKind.LegacyOptional => "Migrated from v1. This edge still propagates operational state. Change its type to adopt the newer model.",
        _ => "Provider service state affects consumer service availability."
    };
    public string SelectedService => SelectedId is Guid id ? SimulationEngine.Describe(Result.Components[id].Service) : "-";
    public string SelectedInternal => SelectedId is Guid id ? Result.Components[id].Internal.ToString() : "-";
    public string SelectedExternal => SelectedId is Guid id ? Result.Components[id].External.ToString() : "-";

    public IReadOnlyList<string> SelectedGroups => Project.Groups
        .Where(group => group.ConsumerId == SelectedId || SelectedId is Guid id && group.Members.Contains(id))
        .Select(group =>
        {
            var state = Result.Groups[group.Id];
            var active = string.Join(", ", state.ActiveMembers.Select(NameOf));
            return $"{group.Name} · {state.Usable}/{state.Total} usable · requires {state.Required} · " +
                $"{SimulationEngine.Describe(state.Service)}\nActive: {(active.Length > 0 ? active : "none")}";
        }).ToArray();
    public string OpsMetric => SimulationMetrics.Show(Result.Metrics.Operational);
    public string GroupMetric => SimulationMetrics.Show(Result.Metrics.Redundancy);
    public string InternalMetric => SimulationMetrics.Show(Result.Metrics.Internal);
    public string ExternalMetric => SimulationMetrics.Show(Result.Metrics.External);
    public string PriorityMetric => SimulationMetrics.Show(Result.Metrics.ImportantServices);
    public string RecoveryMetric
    {
        get
        {
            var count = Result.Components.Values.Count(node => node.IsDirectFailure);
            return count != 0 ? $"{count} active manual failure(s)" :
                HasIncidents ? "No manual faults · modeled impacts remain" : "No active modeled impacts";
        }
    }
    public string ScenarioComparison => session.LastScenario is { } run
        ? $"{run.Name} · {run.ImpairedSteps}/{run.Steps} steps impaired · remaining faults {run.RemainingFailures}\n" +
          $"Baseline → final · Service {Delta(run.Baseline.Services, run.Final.Services)} · External {Delta(run.Baseline.External, run.Final.External)}"
        : "";
    public bool HasScenarioComparison => session.LastScenario is not null;

    public void Rewind()
    {
        var current = replayIndex ?? BrowseEvents.Count - 1;
        if (current > 0)
            StepReplay(-current);
    }

    public void StepReplay(int delta)
    {
        if (!CanEdit && !IsScenarioActive)
            return;
        var events = BrowseEvents;
        var next = (replayIndex ?? events.Count - 1) + delta;
        if (next < 0 || next >= events.Count)
            return;
        liveResult ??= Result;
        replayIndex = next;
        UpdateResult(session.Replay(Project, events[next]));
    }

    public void ReturnLive()
    {
        if (liveResult is not { } previous)
            return;
        replayIndex = null;
        liveResult = null;
        UpdateResult(previous);
    }

    public void StartScenario(Scenario scenario)
    {
        if (!CanEdit)
            return;
        ReturnLive();
        CancelLink();
        playback = session.BeginScenario(Project, scenario);
        lastScenarioId = scenario.Id;
        UpdateResult(playback.Result);
        SetNotice($"{scenario.Name} started from the baseline.");
    }

    public void AdvanceScenario(TimeSpan simulationTime)
    {
        if (playback is not { State: ScenarioPlaybackState.Playing } run)
            return;
        if (run.Advance(simulationTime))
            ShowScenarioResult(run);
        else
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(PlaybackElapsed)));
    }

    public void PauseScenario()
    {
        playback?.Pause();
        Notify();
    }

    public void ResumeScenario()
    {
        ReturnLive();
        playback?.Resume();
        Notify();
    }

    public void NextScenarioEvent()
    {
        if (playback is not { IsActive: true } run)
            return;
        run.Pause();
        if (HasNextHistory)
        {
            StepReplay(1);
            return;
        }
        ReturnLive();
        if (run.Next())
            ShowScenarioResult(run);
    }

    public void StopScenario()
    {
        ReturnLive();
        if (playback is not { IsActive: true } run)
            return;
        run.Stop();
        UpdateResult(run.Result);
        SetNotice("Scenario stopped. The last applied live state was kept.");
    }

    public void RestartScenario()
    {
        if (!CanRestart || Project.SavedScenarios.FirstOrDefault(scenario => scenario.Id == lastScenarioId) is not { } scenario)
            return;
        StopScenario();
        StartScenario(scenario);
    }

    private void ShowScenarioResult(ScenarioPlayback run)
    {
        UpdateResult(run.Result);
        SetNotice(run.State == ScenarioPlaybackState.Completed
            ? $"{run.Scenario.Name} complete · {run.Applied} events · {Summary}" : Summary);
    }

    public async Task RunScenarioAsync(Scenario scenario, CancellationToken cancellationToken = default)
    {
        if (!CanEdit)
            return;
        ReturnLive();
        CancelLink();
        playback = null;
        lastScenarioId = scenario.Id;
        SetNotice($"Calculating {scenario.Name}…");
        var run = session.RunScenarioAsync(Project, scenario, cancellationToken);
        Notify();
        try
        {
            UpdateResult(await run);
            SetNotice($"{scenario.Name} complete · {scenario.Steps.Count} events · {Summary}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            SetNotice("Instant run cancelled. The previous live state was kept.");
        }
        finally
        {
            Notify();
        }
    }

    public bool SaveScenario(Scenario scenario) => TryEdit(Project with
    {
        Scenarios = Project.SavedScenarios.Any(item => item.Id == scenario.Id)
            ? Project.SavedScenarios.Select(item => item.Id == scenario.Id ? scenario : item).ToArray()
            : [.. Project.SavedScenarios, scenario]
    });
    public bool DeleteScenario(Guid id) => TryEdit(Project with
    {
        Scenarios = Project.SavedScenarios.Where(item => item.Id != id).ToArray()
    });
    public bool SaveGroup(RedundancyGroup group) => TryEdit(Project with
    {
        RedundancyGroups = [.. Project.Groups.Where(item => item.Id != group.Id), group]
    });
    public bool DeleteGroup(Guid id) => TryEdit(Project with
    {
        RedundancyGroups = Project.Groups.Where(item => item.Id != id).ToArray()
    });

    private bool TryEdit(Topology candidate)
    {
        try
        {
            if (!CanEdit)
                return false;
            Commit(candidate);
            return true;
        }
        catch (InvalidDataException error)
        {
            SetNotice(error.Message);
            return false;
        }
    }

    public static string RelationshipLabel(DependencyKind kind) => kind switch
    {
        DependencyKind.Required => "Required service",
        DependencyKind.Optional => "Optional service",
        DependencyKind.Network => "Network link",
        DependencyKind.ExternalService => "External service",
        DependencyKind.Hosting => "Hosting",
        DependencyKind.LegacyRequired => "Legacy required",
        DependencyKind.LegacyOptional => "Legacy optional",
        _ => kind.ToString()
    };

    private static NetworkContext Contexts(bool inside, bool outside) =>
        (inside ? NetworkContext.Internal : NetworkContext.None) | (outside ? NetworkContext.External : NetworkContext.None);
    private static string Delta(double? baseline, double? final) =>
        $"{SimulationMetrics.Show(baseline)} → {SimulationMetrics.Show(final)}";
}
