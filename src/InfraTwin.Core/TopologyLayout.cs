namespace InfraTwin.Core;

public static class TopologyLayout
{
    private const double HorizontalSpacing = 255;
    private const double VerticalSpacing = 115;

    public static IReadOnlyDictionary<Guid, CanvasPosition> Arrange(Topology topology)
    {
        var ids = topology.Components.Select(node => node.Id).Order().ToArray();
        var links = topology.Dependencies.Select(edge => (From: edge.ProviderId, To: edge.ConsumerId))
            .Concat(topology.Groups.SelectMany(group => group.Members.Select(member => (From: member, To: group.ConsumerId))))
            .Distinct().ToArray();
        var next = links.ToLookup(link => link.From, link => link.To);
        var previous = links.ToLookup(link => link.To, link => link.From);

        // Two DFS passes identify strongly connected components for a cycle-safe hierarchy.
        var visited = new HashSet<Guid>();
        var finishOrder = new List<Guid>();
        void Finish(Guid id)
        {
            if (!visited.Add(id))
                return;
            foreach (var child in next[id])
                Finish(child);
            finishOrder.Add(id);
        }
        foreach (var id in ids)
            Finish(id);

        var clusterOf = new Dictionary<Guid, int>();
        var clusters = new List<List<Guid>>();
        void Assign(Guid id, int cluster)
        {
            if (!clusterOf.TryAdd(id, cluster))
                return;
            clusters[cluster].Add(id);
            foreach (var parent in previous[id])
                Assign(parent, cluster);
        }
        foreach (var id in finishOrder.AsEnumerable().Reverse())
        {
            if (clusterOf.ContainsKey(id))
                continue;
            clusters.Add([]);
            Assign(id, clusters.Count - 1);
        }

        var arcs = links.Select(link => (From: clusterOf[link.From], To: clusterOf[link.To]))
            .Where(arc => arc.From != arc.To).Distinct().ToArray();
        var outgoing = arcs.ToLookup(arc => arc.From, arc => arc.To);
        var incoming = arcs.ToLookup(arc => arc.To, arc => arc.From);
        var rank = new int[clusters.Count];
        // SCC order is topological for the condensed directed graph.
        for (var cluster = 0; cluster < clusters.Count; cluster++)
            foreach (var child in outgoing[cluster])
                rank[child] = Math.Max(rank[child], rank[cluster] + 1);

        var placed = new Dictionary<Guid, CanvasPosition>();
        var assigned = new HashSet<int>();
        var firstRow = 0;
        for (var start = 0; start < clusters.Count; start++)
        {
            if (!assigned.Add(start))
                continue;
            var island = new List<int>();
            var pending = new Queue<int>();
            pending.Enqueue(start);
            while (pending.TryDequeue(out var cluster))
            {
                island.Add(cluster);
                foreach (var neighbor in incoming[cluster].Concat(outgoing[cluster]))
                    if (assigned.Add(neighbor))
                        pending.Enqueue(neighbor);
            }

            var byRank = island.GroupBy(cluster => rank[cluster]).ToArray();
            var rowCount = byRank.Max(column => column.Sum(cluster => clusters[cluster].Count));
            var middle = (island.Max(cluster => rank[cluster]) + island.Min(cluster => rank[cluster])) / 2.0;
            foreach (var column in byRank)
            {
                var ordered = column.OrderBy(cluster => clusters[cluster].Min()).SelectMany(cluster => clusters[cluster].Order()).ToArray();
                for (var index = 0; index < ordered.Length; index++)
                {
                    var row = firstRow + (rowCount - ordered.Length) / 2.0 + index;
                    placed[ordered[index]] = new CanvasPosition((column.Key - middle) * HorizontalSpacing, row * VerticalSpacing);
                }
            }
            firstRow += rowCount + 1;
        }
        for (var index = 0; index < ids.Length; index++)
        {
            var id = ids[index];
            placed[id] = placed[id] with { Y = placed[id].Y - firstRow * VerticalSpacing / 2 };
        }
        return placed;
    }
}

public sealed record DependencyTrace(IReadOnlyDictionary<Guid, int> Upstream, IReadOnlyDictionary<Guid, int> Downstream);

public static class TopologyTrace
{
    public static DependencyTrace Explore(Topology topology, Guid selected)
    {
        var links = topology.Dependencies.Where(edge => !edge.IsNetwork).Select(edge => (From: edge.ProviderId, To: edge.ConsumerId))
            .Concat(topology.Groups.SelectMany(group => group.Members.Select(member => (From: member, To: group.ConsumerId)))).ToArray();
        return new DependencyTrace(Walk(links.ToLookup(edge => edge.To, edge => edge.From), selected),
            Walk(links.ToLookup(edge => edge.From, edge => edge.To), selected));
    }

    private static Dictionary<Guid, int> Walk(ILookup<Guid, Guid> neighbors, Guid root)
    {
        var found = new Dictionary<Guid, int> { [root] = 0 };
        var queue = new Queue<Guid>();
        queue.Enqueue(root);
        while (queue.TryDequeue(out var id))
            foreach (var next in neighbors[id])
                if (found.TryAdd(next, found[id] + 1))
                    queue.Enqueue(next);
        found.Remove(root);
        return found;
    }
}
