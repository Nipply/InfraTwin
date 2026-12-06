namespace InfraTwin.Core;

internal sealed class NetworkGraph(Topology topology, IReadOnlyDictionary<Guid, OperationalStatus> operation)
{
    private readonly ILookup<Guid, (Guid From, Guid To, NetworkContext Traffic)> neighbors = topology.Dependencies.Where(edge => edge.IsNetwork)
        .SelectMany(edge => edge.OneWay ? [(edge.ProviderId, edge.ConsumerId, edge.Traffic)] :
            new[] { (edge.ProviderId, edge.ConsumerId, edge.Traffic), (edge.ConsumerId, edge.ProviderId, edge.Traffic) })
        .ToLookup(pair => pair.Item1);
    private readonly HashSet<Guid> transit = topology.Components.Where(node => node.RoutesTraffic).Select(node => node.Id).ToHashSet();
    private readonly Dictionary<Guid, Dictionary<Guid, Guid>> routes = [];

    internal NetworkReach FromContext(NetworkContext context)
    {
        var origins = topology.Components.Where(node => node.Origins.HasFlag(context)).Select(node => node.Id).ToArray();
        return new NetworkReach(origins.Length != 0, Traverse(origins, context));
    }

    internal bool CanReach(Guid from, Guid to)
    {
        if (!routes.TryGetValue(from, out var visited))
            routes[from] = visited = Traverse([from], NetworkContext.Internal);
        return visited.ContainsKey(to);
    }

    private Dictionary<Guid, Guid> Traverse(IEnumerable<Guid> origins, NetworkContext context)
    {
        var visited = origins.Where(id => operation[id] != OperationalStatus.Offline).Order().ToDictionary(id => id);
        var work = new Queue<Guid>(visited.Keys);
        while (work.TryDequeue(out var from))
        {
            foreach (var link in neighbors[from])
                if (link.Traffic.HasFlag(context) && operation[link.To] != OperationalStatus.Offline &&
                    visited.TryAdd(link.To, from) && transit.Contains(link.To))
                    work.Enqueue(link.To);
        }
        return visited;
    }
}

internal sealed record NetworkReach(bool Modeled, Dictionary<Guid, Guid> Previous)
{
    internal Reachability Get(Guid id) =>
        !Modeled ? Reachability.Unknown : Previous.ContainsKey(id) ? Reachability.Reachable : Reachability.Unreachable;

    internal IReadOnlyList<Guid> PathTo(Guid id)
    {
        if (!Previous.ContainsKey(id))
            return [];
        var path = new List<Guid> { id };
        while (Previous[id] != id)
        {
            id = Previous[id];
            path.Add(id);
        }
        path.Reverse();
        return path.AsReadOnly();
    }
}
