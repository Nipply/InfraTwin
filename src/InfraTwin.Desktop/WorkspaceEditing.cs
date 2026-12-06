using InfraTwin.Core;

namespace InfraTwin.Desktop;

public enum TraceMode { Off, Upstream, Downstream, Both }

public sealed partial class WorkspaceViewModel
{
    private HashSet<Guid> selection = [];
    private string graphSearch = "";
    private TraceMode exploreMode;

    public IReadOnlySet<Guid> Selection => selection;
    public bool CanDuplicate => CanEdit && selection.Count > 0 && Project.Components.Count + selection.Count <= Topology.MaxComponents;
    public bool SnapToGrid { get; set; }
    public IReadOnlyList<TraceMode> TraceModes { get; } = Enum.GetValues<TraceMode>();
    public TraceMode ExploreMode
    {
        get => exploreMode;
        set
        {
            if (exploreMode == value)
                return;
            exploreMode = value;
            Notify();
        }
    }

    public string GraphSearch
    {
        get => graphSearch;
        set
        {
            graphSearch = value ?? "";
            Notify();
        }
    }
    public IReadOnlyList<GraphSearchHit> SearchHits => graphSearch.Trim() is { Length: > 0 } query
        ? Project.Components.Where(node => node.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                ComponentCatalog.For(node.Type).Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(node => new GraphSearchHit(node.Id, node.Name)).Take(20).ToArray() : [];
    public bool ShowSearchHits => SearchHits.Count > 0;
    public bool ShowNoSearchHits => !string.IsNullOrWhiteSpace(GraphSearch) && SearchHits.Count == 0;

    public void ToggleSelection(Guid id)
    {
        var newSelection = selection.ToHashSet();
        if (!newSelection.Add(id))
            newSelection.Remove(id);
        SelectedId = newSelection.Contains(id) ? id : Project.Components.FirstOrDefault(node => newSelection.Contains(node.Id))?.Id;
        selection = newSelection;
        SelectedEdge = null;
        LoadDraft();
        Notify();
    }

    public void MoveSelection(Guid anchor, CanvasPosition destination)
    {
        if (!CanEdit || !selection.Contains(anchor) || Project.Components.FirstOrDefault(node => node.Id == anchor) is not { } selected)
            return;
        if (SnapToGrid)
            destination = new(CanvasGridValue(destination.X), CanvasGridValue(destination.Y));
        double dx = destination.X - selected.Position.X, dy = destination.Y - selected.Position.Y;
        if (dx == 0 && dy == 0)
            return;
        Commit(Project with
        {
            Components = Project.Components.Select(node => selection.Contains(node.Id) ? node with
            { Position = Clamp(new(node.Position.X + dx, node.Position.Y + dy)) } : node).ToArray()
        });
    }

    public static double CanvasGridValue(double coordinate) => Math.Round(coordinate / 24) * 24;

    public void Layout()
    {
        if (!CanEdit || Project.Components.Count == 0)
            return;
        var layout = TopologyLayout.Arrange(Project);
        Commit(Project with { Components = Project.Components.Select(node => node with { Position = layout[node.Id] }).ToArray() });
        SetNotice("Applied hierarchical layout. Undo restores the previous positions.");
    }

    public void Duplicate()
    {
        if (!CanDuplicate)
            return;
        ReturnLive();
        var ids = selection.ToDictionary(id => id, _ => Guid.NewGuid());
        var added = Project.Components.Where(node => ids.ContainsKey(node.Id)).Select(node => node with
        {
            Id = ids[node.Id], Name = node.Name.Length <= 75 ? $"{node.Name} copy" : $"{node.Name[..75]} copy",
            Position = Clamp(new(node.Position.X + 32, node.Position.Y + 34)), Origins = NetworkContext.None
        }).ToArray();
        var edges = Project.Dependencies.Where(edge => ids.ContainsKey(edge.ProviderId) && ids.ContainsKey(edge.ConsumerId))
            .Select(edge => edge with { ProviderId = ids[edge.ProviderId], ConsumerId = ids[edge.ConsumerId] }).ToArray();
        var candidate = Project with { Components = [.. Project.Components, .. added], Dependencies = [.. Project.Dependencies, .. edges] };
        if (!TryEdit(candidate))
            return;
        selection = added.Select(node => node.Id).ToHashSet();
        SelectedId = added[^1].Id;
        SelectedEdge = null;
        LoadDraft();
        Notify();
        SetNotice($"Duplicated {added.Length} component(s) and {edges.Length} internal link(s).");
    }

    public string DeletePrompt => selection.Count > 1
        ? $"Delete {selection.Count} selected components and update their references?"
        : $"Delete “{Selected?.Name}” and update its relationships, groups and scenario steps?";
}

public sealed record GraphSearchHit(Guid Id, string Name);
