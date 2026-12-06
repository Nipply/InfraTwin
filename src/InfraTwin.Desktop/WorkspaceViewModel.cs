using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Media;
using InfraTwin.Application;
using InfraTwin.Core;
using Component = InfraTwin.Core.Component;

namespace InfraTwin.Desktop;

public sealed record DependencyRow(Dependency Edge, string Label);

public sealed partial class WorkspaceViewModel : INotifyPropertyChanged
{
    private readonly SimulationSession session;
    private readonly IInfrastructureAnalysisService analysisService;
    private readonly IProjectStore store;
    private readonly List<Topology> undo = [];
    private readonly Stack<Topology> redo = new();
    private Topology saved;
    private string search = "";
    private string? path;

    public WorkspaceViewModel(SimulationSession session, IInfrastructureAnalysisService analysisService, IProjectStore store)
    {
        this.session = session;
        this.analysisService = analysisService;
        this.store = store;
        Project = saved = DemoTopology.Create();
        Result = session.Start(Project, "Demo project loaded");
        Analysis = analysisService.Analyze(Project, Result);
        SelectedId = Project.Components.First(node => node.Type == ComponentType.DatabaseServer).Id;
        selection = [SelectedId.Value];
        NewRelationship = DependencyKinds[0];
        LoadDraft();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? CanvasChanged;

    public Topology Project { get; private set; }
    public SimulationResult Result { get; private set; }
    public IncidentAnalysis Analysis { get; private set; }
    public Guid? SelectedId { get; private set; }
    public Guid? LinkConsumerId { get; private set; }
    public Dependency? SelectedEdge { get; private set; }
    public Component? Selected => Project.Components.FirstOrDefault(node => node.Id == SelectedId);
    public bool HasSelection => Selected is not null;
    public bool HasNoSelection => !HasSelection && SelectedEdge is null;
    public bool HasEdgeSelection => SelectedEdge is not null;
    public bool HasPath => path is not null;
    public bool IsDirty => !ReferenceEquals(Project, saved);
    public bool CanUndo => CanEdit && undo.Count > 0;
    public bool CanRedo => CanEdit && redo.Count > 0;
    public bool IsLinking => LinkConsumerId is not null;
    public bool CanFail => CanEdit && !IsReplay && SelectedId is Guid id && !Result.Components[id].IsDirectFailure;
    public bool CanRecover => CanEdit && !IsReplay && SelectedId is Guid id && Result.Components[id].IsDirectFailure;
    public bool HasIncidents => Analysis.DirectFailures.Count > 0 || Analysis.AffectedComponents.Count > 0;
    public bool HasDependencyRows => Dependencies.Count > 0;
    public bool HasSelectedPaths => SelectedPaths.Count > 0;
    public string SelectedTitle => Selected?.Name ?? "";
    public string SelectedType => Selected is { } node ? ComponentCatalog.For(node.Type).Name : "";
    public CatalogEntry? SelectedCatalog => Selected is { } node ? ComponentCatalog.For(node.Type) : null;
    public string SelectedStatus => SelectedId is Guid id ? Result.Components[id].Status.ToString() : "";
    public string SelectedOrigin => SelectedId is Guid id ? Result.Components[id] switch
    {
        { IsDirectFailure: true } => "Direct failure",
        { HasConnectivityLoss: true } => "Connectivity impact",
        { IsAffected: true } => "Modeled impact",
        _ => "Nominal"
    } : "";
    public IBrush SelectedStatusBrush => SelectedId is Guid id
        ? Visuals.StatusBrush(Result.Components[id].Status) : Visuals.Online;
    public string ProjectTitle => Project.Name + (IsDirty ? " *" : "");
    public string WindowTitle => $"{ProjectTitle} | InfraTwin";
    public string Health => SimulationMetrics.Show(Result.Metrics.Services);
    public string HealthLabel => Result.Total == 0 ? "No components"
        : HasIncidents ? "Modeled impact" : "Nominal";
    public IBrush HealthBrush => Result.Total == 0 ? Visuals.Muted : Result.Offline > 0 ? Visuals.Offline
        : HasIncidents ? Visuals.Degraded : Visuals.Online;
    public string TotalLabel => $"{Result.Total} components";
    public string OnlineLabel => $"{Result.Online} online";
    public string DegradedLabel => $"{Result.Degraded} degraded";
    public string OfflineLabel => $"{Result.Offline} offline";
    public string Summary => Analysis.Summary;
    public string FailureHeading => $"DIRECT FAILURES  /  {Analysis.DirectFailures.Count}";
    public string ImpactHeading => $"DOWNSTREAM IMPACT  /  {Analysis.AffectedComponents.Count}";
    public string SelectedExplanation => Analysis.AffectedComponents.FirstOrDefault(item => item.ComponentId == SelectedId)?.Summary
        ?? (CanRecover ? "This failure was triggered manually." : "No active dependency impact on this component.");
    public IReadOnlyList<string> SelectedPaths => Analysis.AffectedComponents.FirstOrDefault(item => item.ComponentId == SelectedId)?.Chains ?? [];
    public IReadOnlyList<DependencyRow> Dependencies => Project.Dependencies
        .Where(edge => edge.ConsumerId == SelectedId || edge.IsNetwork && edge.ProviderId == SelectedId)
        .Select(edge => new DependencyRow(edge, $"{NameOf(edge.ConsumerId == SelectedId ? edge.ProviderId : edge.ConsumerId)} · {RelationshipLabel(edge.Kind)}")).ToArray();
    public string EdgeLabel => SelectedEdge is { } edge
        ? $"{NameOf(edge.ProviderId)} {(edge.IsNetwork && !edge.OneWay ? "↔" : "→")} {NameOf(edge.ConsumerId)} · {RelationshipLabel(edge.Kind)}"
        : "";
    public IReadOnlyList<SimulationEventRow> Events => session.Events.Select(item => new SimulationEventRow(item)).ToArray();
    public IReadOnlyList<CatalogEntry> Types => ComponentCatalog.Entries;
    public IReadOnlyList<RelationshipOption> DependencyKinds { get; } = Enum.GetValues<DependencyKind>()
        .Select(kind => new RelationshipOption(kind, RelationshipLabel(kind))).ToArray();
    public IReadOnlyList<RelationshipOption> NewDependencyKinds => DependencyKinds.Take(5).ToArray();
    public RelationshipOption? NewRelationship { get; set; }
    private RelationshipOption? edgeRelationship;
    public RelationshipOption? EdgeRelationship
    {
        get => edgeRelationship;
        set
        {
            edgeRelationship = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNetworkDraft)));
        }
    }
    public string DraftName { get; set; } = "";
    public string DraftDescription { get; set; } = "";
    public string DraftConfiguration { get; set; } = "";
    public CatalogEntry? DraftType { get; set; }
    public string Notice { get; private set; } = "Demo ready · Select Fail component to trace the database outage.";

    public string Search
    {
        get => search;
        set
        {
            search = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Palette)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NoPaletteResults)));
        }
    }

    public IReadOnlyList<CatalogGroup> Palette => ComponentCatalog.Groups
        .Select(group => group with { Entries = group.Entries
            .Where(entry => entry.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray() })
        .Where(group => group.Entries.Count > 0).ToArray();
    public bool NoPaletteResults => Palette.Count == 0;

    public void SetNotice(string message)
    {
        Notice = message;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Notice)));
    }

    public void Select(Guid? id, Dependency? edge = null)
    {
        if (SelectedId == id && SelectedEdge == edge && selection.Count <= 1)
            return;
        SelectedId = id;
        selection = id is Guid selected ? [selected] : [];
        SelectedEdge = edge;
        if (edge is not null)
        {
            EdgeRelationship = DependencyKinds.First(option => option.Kind == edge.Kind);
            EdgeOneWay = edge.OneWay;
            EdgeTraffic = edge.Traffic;
        }
        LoadDraft();
        Notify();
    }

    public void BeginLink()
    {
        if (!CanEdit)
            return;
        if (SelectedId is not Guid id)
            return;
        LinkConsumerId = id;
        SetNotice($"Dependency mode · Select the provider for {NameOf(id)}. Esc cancels.");
        Notify();
    }

    public void CancelLink()
    {
        if (!IsLinking)
            return;
        LinkConsumerId = null;
        SetNotice("Dependency mode cancelled.");
        Notify();
    }

    public void EndLink(Guid provider)
    {
        if (!CanEdit)
            return;
        if (LinkConsumerId is not Guid consumer)
            return;
        if (consumer == provider)
        {
            SetNotice("Choose a different component as the provider.");
            return;
        }
        var edge = new Dependency(consumer, provider, NewRelationship?.Kind ?? DependencyKind.Required);
        if (TryEdit(Project with { Dependencies = [.. Project.Dependencies, edge] }))
        {
            LinkConsumerId = null;
            SetNotice($"Added {RelationshipLabel(edge.Kind)} · {NameOf(provider)} → {NameOf(consumer)}.");
            Notify();
        }
    }

    public void Add(CatalogEntry entry, CanvasPosition position)
    {
        if (!CanEdit)
            return;
        if (Project.Components.Count >= Topology.MaxComponents)
        {
            SetNotice($"The project reached the {Topology.MaxComponents}-component limit.");
            return;
        }

        ReturnLive();
        string name = entry.Name;
        for (var suffix = 2; Project.Components.Any(node => node.Name == name); suffix++)
            name = $"{entry.Name} {suffix}";
        var node = new Component(Guid.NewGuid(), name, entry.Type, "", Clamp(position));
        LinkConsumerId = null;
        SelectedId = node.Id;
        selection = [node.Id];
        SelectedEdge = null;
        Commit(Project with { Components = [.. Project.Components, node] }, reloadDraft: true);
        SetNotice($"Added {name}.");
    }

    public void ApplyProperties()
    {
        if (!CanEdit)
            return;
        if (Selected is not { } node)
            return;
        try
        {
            var updated = node with
            {
                Name = (DraftName ?? "").Trim(),
                Description = (DraftDescription ?? "").Trim(),
                Type = DraftType?.Type ?? node.Type,
                Configuration = ParseConfiguration(DraftConfiguration ?? ""),
                Origins = Contexts(DraftInternalOrigin, DraftExternalOrigin),
                ExpectedReach = Contexts(DraftInternalTarget, DraftExternalTarget),
                RoutesTraffic = DraftTransit,
                Importance = DraftImportance is >= 1 and <= 100 ? (int)DraftImportance.Value : 0,
                Capacity = DraftCapacityEnabled ? new CapacityProfile(DraftResource, (double)(DraftLimit ?? 0),
                    (double)(DraftDemand ?? -1), (double)(DraftThreshold ?? 0)) : null
            };
            Replace(updated, reloadDraft: true);
            SetNotice($"Updated {updated.Name}.");
        }
        catch (InvalidDataException error)
        {
            SetNotice(error.Message);
        }
    }

    public void ApplyEdgeKind()
    {
        if (!CanEdit)
            return;
        if (SelectedEdge is not { } edge || EdgeRelationship is not { } option)
            return;
        var network = option.Kind == DependencyKind.Network;
        var updated = edge with
        {
            Kind = option.Kind, OneWay = network && EdgeOneWay,
            Traffic = network ? EdgeTraffic : NetworkContext.Both
        };
        if (updated != edge && TryEdit(Project with
            { Dependencies = Project.Dependencies.Select(item => item == edge ? updated : item).ToArray() }))
        {
            SelectedEdge = updated;
            SetNotice("Relationship updated.");
            Notify();
        }
    }

    public void RemoveEdge(Dependency edge)
    {
        if (!CanEdit)
            return;
        if (SelectedEdge == edge)
            SelectedEdge = null;
        Commit(Project with { Dependencies = Project.Dependencies.Where(item => item != edge).ToArray() });
        SetNotice("Dependency removed.");
    }

    public void DeleteSelection()
    {
        if (!CanEdit)
            return;
        if (SelectedEdge is { } edge)
        {
            RemoveEdge(edge);
            return;
        }
        if (selection.Count == 0)
            return;
        var count = selection.Count;
        var changed = Project;
        foreach (var id in selection)
            changed = changed.RemoveComponent(id);
        SelectedId = null;
        selection = [];
        LinkConsumerId = null;
        Commit(changed, reloadDraft: true);
        SetNotice($"Removed {count} component(s) and updated references.");
    }

    public void Rename(string name)
    {
        if (!CanEdit)
            return;
        name = name.Trim();
        if (Project.Name == name)
            return;
        if (TryEdit(Project with { Name = name }))
            SetNotice($"Renamed project to {name}.");
    }

    public void SetFailed(bool failed)
    {
        if (SelectedId is not Guid id || (failed ? !CanFail : !CanRecover))
            return;
        playback = null;
        UpdateResult(session.SetFailed(Project, id, failed));
        SetNotice(Summary);
    }

    public void Run()
    {
        if (!CanEdit)
            return;
        ReturnLive();
        playback = null;
        UpdateResult(session.Run(Project));
        SetNotice(Summary);
    }

    public void Reset()
    {
        if (!CanEdit)
            return;
        ReturnLive();
        playback = null;
        UpdateResult(session.Reset(Project));
        SetNotice("All manual failures cleared.");
    }

    public void Undo()
    {
        if (!CanUndo)
            return;
        ReturnLive();
        var before = Project;
        redo.Push(Project);
        Project = undo[^1];
        undo.RemoveAt(undo.Count - 1);
        RestoreSelection(before);
        SetNotice("Undid topology change.");
    }

    public void Redo()
    {
        if (!CanEdit)
            return;
        if (!redo.TryPop(out var project))
            return;
        ReturnLive();
        var before = Project;
        undo.Add(Project);
        Project = project;
        RestoreSelection(before);
        SetNotice("Redid topology change.");
    }

    public void NewProject() => ReplaceProject(Topology.Empty(), null, "New project");
    public void OpenDemo() => ReplaceProject(DemoTopology.Create(), null, "Demo project loaded");

    public async Task OpenAsync(string filePath)
    {
        if (!CanEdit)
            return;
        var topology = await store.OpenAsync(filePath);
        ReplaceProject(topology, filePath, "Project opened");
    }

    public async Task SaveAsync(string? filePath = null)
    {
        var destination = filePath ?? path ?? throw new InvalidOperationException("A destination is required.");
        var snapshot = Project;
        await store.SaveAsync(destination, snapshot);
        path = destination;
        saved = snapshot;
        SetNotice($"Saved {Path.GetFileName(destination)}.");
        Notify();
    }

    private void ReplaceProject(Topology project, string? filePath, string action)
    {
        if (!CanEdit)
            return;
        playback = null;
        lastScenarioId = null;
        replayIndex = null;
        liveResult = null;
        Project = saved = project;
        path = filePath;
        undo.Clear();
        redo.Clear();
        SelectedId = action == "Demo project loaded"
            ? project.Components.First(node => node.Type == ComponentType.DatabaseServer).Id : null;
        selection = SelectedId is Guid selected ? [selected] : [];
        SelectedEdge = null;
        LinkConsumerId = null;
        graphSearch = "";
        LoadDraft();
        UpdateResult(session.Start(Project, action));
        SetNotice(action == "Demo project loaded"
            ? "Demo ready · Select Fail component to trace the database outage." : action);
    }

    private void Replace(Component updated, bool reloadDraft = false) => Commit(Project with
    {
        Components = Project.Components.Select(node => node.Id == updated.Id ? updated : node).ToArray()
    }, reloadDraft);

    private void Commit(Topology project, bool reloadDraft = false)
    {
        project.Validate();
        ReturnLive();
        var before = Project;
        undo.Add(Project);
        if (undo.Count > 50)
            undo.RemoveAt(0);
        redo.Clear();
        Project = project;
        if (reloadDraft)
            LoadDraft();
        RefreshAfterEdit(before);
    }

    private void RestoreSelection(Topology before)
    {
        selection.IntersectWith(Project.Components.Select(node => node.Id));
        if (Selected is null)
            SelectedId = Project.Components.FirstOrDefault(node => selection.Contains(node.Id))?.Id;
        SelectedEdge = null;
        LinkConsumerId = null;
        LoadDraft();
        RefreshAfterEdit(before);
    }

    private void RefreshAfterEdit(Topology before)
    {
        bool sameModel = ReferenceEquals(before.Dependencies, Project.Dependencies) &&
            ReferenceEquals(before.RedundancyGroups, Project.RedundancyGroups) &&
            before.Components.Count == Project.Components.Count &&
            before.Components.Zip(Project.Components).All(pair => pair.First with { Position = pair.Second.Position } == pair.Second);
        if (sameModel)
            Notify();
        else
        {
            playback = null;
            UpdateResult(session.TopologyChanged(Project, Result));
        }
    }

    private void UpdateResult(SimulationResult result)
    {
        Result = result;
        Analysis = analysisService.Analyze(Project, result);
        Notify();
    }

    private void LoadDraft()
    {
        DraftName = Selected?.Name ?? "";
        DraftDescription = Selected?.Description ?? "";
        DraftType = SelectedCatalog;
        DraftTransit = Selected?.RoutesTraffic ?? false;
        DraftInternalOrigin = Selected?.Origins.HasFlag(NetworkContext.Internal) ?? false;
        DraftExternalOrigin = Selected?.Origins.HasFlag(NetworkContext.External) ?? false;
        DraftInternalTarget = Selected?.ExpectedReach.HasFlag(NetworkContext.Internal) ?? false;
        DraftExternalTarget = Selected?.ExpectedReach.HasFlag(NetworkContext.External) ?? false;
        DraftImportance = Selected?.Importance ?? 1;
        var capacity = Selected?.Capacity;
        DraftCapacityEnabled = capacity is not null;
        DraftResource = capacity?.Resource ?? ResourceKind.Requests;
        DraftLimit = (decimal)(capacity?.Limit ?? 100);
        DraftDemand = (decimal)(capacity?.Demand ?? 0);
        DraftThreshold = (decimal)(capacity?.WarningPercent ?? 85);
        DraftConfiguration = Selected?.Configuration is { } configuration
            ? string.Join(Environment.NewLine, configuration.Select(pair => $"{pair.Key}={pair.Value}")) : "";
    }

    private string NameOf(Guid id) => Project.Components.First(node => node.Id == id).Name;

    private void Notify()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        CanvasChanged?.Invoke();
    }

    private static CanvasPosition Clamp(CanvasPosition position) => new(
        Math.Clamp(position.X, -Topology.MaxCoordinate, Topology.MaxCoordinate),
        Math.Clamp(position.Y, -Topology.MaxCoordinate, Topology.MaxCoordinate));

    private static IReadOnlyDictionary<string, string>? ParseConfiguration(string input)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in input.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = line.IndexOf('=');
            if (equals <= 0 || string.IsNullOrWhiteSpace(line[..equals]) ||
                !entries.TryAdd(line[..equals], line[(equals + 1)..]))
                throw new InvalidDataException("Use one unique key=value pair per configuration line.");
        }
        return entries.Count == 0 ? null : new ReadOnlyDictionary<string, string>(entries);
    }
}

public sealed record SimulationEventRow(SimulationEvent Event)
{
    public string Time => Event.ScenarioTime is TimeSpan time ? "+" + WorkspaceViewModel.TimeLabel(time) : Event.Timestamp.ToString("HH:mm:ss");
    public string Level => Event.Level.ToString().ToUpperInvariant();
    public string Action => Event.Action;
    public string Details => Event.Note.Length == 0 ? Event.Details : $"{Event.Note} · {Event.Details}";
    public IBrush Color => Event.Level switch
    {
        EventLevel.Warning => Visuals.Degraded,
        EventLevel.Recovery => Visuals.Online,
        _ => Visuals.Info
    };
}
