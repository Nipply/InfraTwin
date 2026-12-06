using System.Collections.ObjectModel;

namespace InfraTwin.Core;

public sealed record ImpactPath(IReadOnlyList<Guid> ComponentIds, Availability Contribution);

public sealed record ComponentResult(
    Guid ComponentId, OperationalStatus Status, Availability Service, bool IsDirectFailure,
    Reachability Internal, Reachability External, NetworkContext ExpectedReach,
    IReadOnlyList<ImpactPath> Paths, IReadOnlyList<string> Reasons, CapacityResult? Capacity,
    IReadOnlyList<ConnectivityImpact> ConnectivityPaths)
{
    public bool HasConnectivityLoss =>
        (ExpectedReach.HasFlag(NetworkContext.Internal) && Internal == Reachability.Unreachable) ||
        (ExpectedReach.HasFlag(NetworkContext.External) && External == Reachability.Unreachable);
    public bool IsAffected => !IsDirectFailure &&
        (Status != OperationalStatus.Online || Service is Availability.Partial or Availability.Unavailable || HasConnectivityLoss);
}

public sealed record ConnectivityImpact(NetworkContext Context, IReadOnlyList<Guid> NominalPath);

public sealed record CapacityResult(ResourceKind Resource, double Demand, double Limit, double WarningPercent, bool IsOperating)
{
    public double? Utilization => IsOperating ? 100 * Demand / Limit : null;
    public bool IsOverloaded => Utilization is double percent && percent >= WarningPercent;
}

public sealed record GroupResult(Guid Id, int Usable, int Required, int Total, Availability Service, IReadOnlyList<Guid> ActiveMembers);

public sealed record SimulationMetrics(double? Operational, double? Services, double? Redundancy,
    double? Internal, double? External, double? ImportantServices)
{
    public static string Show(double? percent) => percent is double value ? $"{value:0}%" : "-";
}

public sealed record SimulationResult(
    IReadOnlyDictionary<Guid, ComponentResult> Components, int Online, int Degraded, int Offline,
    IReadOnlyDictionary<Guid, GroupResult> Groups, SimulationMetrics Metrics)
{
    public int Total => Components.Count;
    public double? HealthPercent => Total == 0 ? null : 100.0 * (Online + 0.5 * Degraded) / Total;
}

public sealed class SimulationEngine
{
    public SimulationResult Evaluate(Topology topology, IReadOnlySet<Guid> failedComponents)
    {
        topology.Validate();
        var nodes = topology.Components.ToDictionary(node => node.Id);
        var failed = failedComponents.Where(nodes.ContainsKey).ToHashSet();
        var operation = nodes.Keys.ToDictionary(id => id, id => failed.Contains(id) ? OperationalStatus.Offline : OperationalStatus.Online);
        var operationalEdges = topology.Dependencies.Where(edge => edge.ChangesOperation).ToLookup(edge => edge.ProviderId);
        void PropagateOperation(IEnumerable<Guid> roots)
        {
            var pending = new Queue<Guid>(roots);
            while (pending.TryDequeue(out var provider))
            {
                foreach (var edge in operationalEdges[provider])
                {
                    var next = edge.IsOptional && operation[provider] == OperationalStatus.Offline
                        ? OperationalStatus.Degraded : operation[provider];
                    if (next <= operation[edge.ConsumerId])
                        continue;
                    operation[edge.ConsumerId] = next;
                    pending.Enqueue(edge.ConsumerId);
                }
            }
        }
        PropagateOperation(failed.Order());

        var network = new NetworkGraph(topology, operation);
        var internalReach = network.FromContext(NetworkContext.Internal);
        var externalReach = network.FromContext(NetworkContext.External);
        var dependencies = topology.Dependencies.Where(edge => !edge.IsNetwork && !edge.ChangesOperation).ToArray();
        var closedExternal = dependencies.Where(edge => edge.Kind == DependencyKind.ExternalService &&
            !network.CanReach(edge.ConsumerId, edge.ProviderId)).ToHashSet();
        var downstream = dependencies.ToLookup(edge => edge.ProviderId);
        var groupsByMember = topology.Groups.SelectMany(group => group.Members.Select(member => (member, group)))
            .ToLookup(item => item.member, item => item.group);

        Dictionary<Guid, Availability> EvaluateService()
        {
            var service = operation.ToDictionary(pair => pair.Key, pair => pair.Value switch
            {
                OperationalStatus.Offline => Availability.Unavailable,
                OperationalStatus.Degraded => Availability.Partial,
                _ => Availability.Available
            });
            var pending = new Queue<Guid>(service.Where(pair => pair.Value != Availability.Available).Select(pair => pair.Key));
            void Worsen(Guid consumer, Availability status)
            {
                if (status <= service[consumer])
                    return;
                service[consumer] = status;
                pending.Enqueue(consumer);
            }

            foreach (var edge in closedExternal)
                Worsen(edge.ConsumerId, Availability.Unavailable);
            while (pending.TryDequeue(out var provider))
            {
                foreach (var edge in downstream[provider])
                    Worsen(edge.ConsumerId, Through(service[provider], edge.IsOptional));
                foreach (var group in groupsByMember[provider])
                    Worsen(group.ConsumerId, EvaluateGroup(group, service).Service);
            }
            return service;
        }

        var services = EvaluateService();
        var capacities = nodes.Values.Where(node => node.Capacity is not null).ToDictionary(node => node.Id, node => new CapacityResult(
            node.Capacity!.Resource, node.Capacity.Demand, node.Capacity.Limit, node.Capacity.WarningPercent,
            operation[node.Id] != OperationalStatus.Offline));
        foreach (var group in topology.Groups.Where(group => group.Demand > 0 && services[group.ConsumerId] is Availability.Available or Availability.Partial))
        {
            var active = EvaluateGroup(group, services).ActiveMembers;
            foreach (var member in active)
                capacities[member] = capacities[member] with { Demand = capacities[member].Demand + group.Demand / active.Count };
        }
        var overloaded = capacities.Where(pair => pair.Value.IsOverloaded && operation[pair.Key] == OperationalStatus.Online)
            .Select(pair => pair.Key).ToArray();
        if (overloaded.Length > 0)
        {
            foreach (var id in overloaded)
                operation[id] = OperationalStatus.Degraded;
            PropagateOperation(overloaded);
            // Capacity only degrades operation. It cannot change route eligibility or which members are usable.
            services = EvaluateService();
        }
        var service = services;
        var groups = topology.Groups.ToDictionary(group => group.Id, group => EvaluateGroup(group, service));
        var incoming = dependencies.ToLookup(edge => edge.ConsumerId);
        var hosting = topology.Dependencies.Where(edge => edge.ChangesOperation).ToLookup(edge => edge.ConsumerId);
        var ownedGroups = topology.Groups.ToLookup(group => group.ConsumerId);
        var routeEdges = topology.Dependencies.Where(edge => !edge.IsNetwork &&
                (!edge.ChangesOperation || operation[edge.ProviderId] != OperationalStatus.Online) &&
                (!closedExternal.Contains(edge) || operation[edge.ProviderId] == OperationalStatus.Offline))
            .Select(edge => new Route(edge.ProviderId, edge.ConsumerId, edge.IsOptional ||
                (edge.ChangesOperation && operation[edge.ProviderId] == OperationalStatus.Degraded)))
            .Concat(topology.Groups.SelectMany(group => group.Members.Where(member => groups[group.Id].Service switch
                {
                    Availability.Unavailable => service[member] == Availability.Unavailable,
                    Availability.Partial => service[member] != Availability.Available,
                    _ => false
                })
                .Select(member => new Route(member, group.ConsumerId, groups[group.Id].Service == Availability.Partial))))
            .Where(edge => service[edge.Provider] != Availability.Available && service[edge.Consumer] != Availability.Available)
            .OrderBy(edge => edge.Consumer).ToLookup(edge => edge.Provider);
        var paths = new Dictionary<Guid, List<ImpactPath>>();
        foreach (var root in failed.Concat(overloaded).Order())
            CollectPaths(root, routeEdges, failed, paths, failed.Contains(root) ? Availability.Unavailable : Availability.Partial);

        NetworkGraph? nominalNetwork = null;
        var nominalRoutes = new Dictionary<NetworkContext, NetworkReach>();
        IReadOnlyList<Guid> NominalPath(Guid id, NetworkContext context)
        {
            nominalNetwork ??= new NetworkGraph(topology, nodes.Keys.ToDictionary(key => key, _ => OperationalStatus.Online));
            if (!nominalRoutes.TryGetValue(context, out var reach))
                nominalRoutes[context] = reach = nominalNetwork.FromContext(context);
            return reach.PathTo(id);
        }

        var results = new Dictionary<Guid, ComponentResult>();
        foreach (var node in topology.Components)
        {
            var id = node.Id;
            var inside = internalReach.Get(id);
            var outside = externalReach.Get(id);
            var reasons = new List<string>();
            if (failed.Contains(id))
                reasons.Add("This component was manually failed.");
            var capacity = capacities.GetValueOrDefault(id);
            if (capacity?.IsOverloaded == true)
                reasons.Add($"Modeled {capacity.Resource.ToString().ToLowerInvariant()} utilization is {capacity.Utilization:0}% of capacity ({capacity.WarningPercent:0}% threshold).");
            foreach (var edge in hosting[id].Where(edge => operation[edge.ProviderId] != OperationalStatus.Online))
                reasons.Add($"{nodes[edge.ProviderId].Name} affects operation through a {edge.Kind} relationship.");
            foreach (var edge in incoming[id])
            {
                if (closedExternal.Contains(edge))
                    reasons.Add($"No modeled network route to external provider {nodes[edge.ProviderId].Name}.");
                else if (service[edge.ProviderId] != Availability.Available)
                    reasons.Add($"{nodes[edge.ProviderId].Name} has {Describe(service[edge.ProviderId]).ToLowerInvariant()} service ({edge.Kind}).");
            }
            foreach (var group in ownedGroups[id].Where(group => groups[group.Id].Service != Availability.Available))
            {
                var state = groups[group.Id];
                reasons.Add($"{group.Name} has {state.Usable}/{state.Total} usable members and requires {state.Required}.");
            }
            var connectivity = new List<ConnectivityImpact>();
            void ExplainAccess(NetworkContext context, Reachability reach)
            {
                if (!node.ExpectedReach.HasFlag(context) || reach != Reachability.Unreachable)
                    return;
                var path = NominalPath(id, context);
                var scope = context.ToString().ToLowerInvariant();
                reasons.Add(path.Count == 0
                    ? $"The model has no configured path from any {scope} origin."
                    : $"No live path is available from an {scope} origin. The nominal path crosses an offline component.");
                if (path.Count > 0)
                    connectivity.Add(new ConnectivityImpact(context, path));
            }
            ExplainAccess(NetworkContext.Internal, inside);
            ExplainAccess(NetworkContext.External, outside);
            results[id] = new ComponentResult(id, operation[id], service[id], failed.Contains(id), inside, outside,
                node.ExpectedReach, paths.TryGetValue(id, out var causes) ? causes.AsReadOnly() : [], reasons.AsReadOnly(),
                capacity, connectivity.AsReadOnly());
        }

        return new SimulationResult(new ReadOnlyDictionary<Guid, ComponentResult>(results),
            operation.Values.Count(status => status == OperationalStatus.Online),
            operation.Values.Count(status => status == OperationalStatus.Degraded),
            operation.Values.Count(status => status == OperationalStatus.Offline),
            new ReadOnlyDictionary<Guid, GroupResult>(groups), Measure(topology, results, groups));
    }

    public static string Describe(Availability status) => status == Availability.Partial ? "Partially available" : status.ToString();

    private static Availability Through(Availability status, bool optional) =>
        optional && status == Availability.Unavailable ? Availability.Partial : status;

    private static GroupResult EvaluateGroup(RedundancyGroup group, Dictionary<Guid, Availability> service)
    {
        var usable = group.Members.Where(id => service[id] is Availability.Available or Availability.Partial).ToArray();
        var state = usable.Length < group.Required ? Availability.Unavailable :
            group.Members.All(id => service[id] == Availability.Available) ? Availability.Available : Availability.Partial;
        IReadOnlyList<Guid> active = state == Availability.Unavailable ? [] : usable;
        if (group.Mode == GroupMode.ActivePassive && active.Count > 0)
        {
            var primary = group.PrimaryId!.Value;
            active = [service[primary] != Availability.Unavailable ? primary : usable[0]];
        }
        return new GroupResult(group.Id, usable.Length, group.Required, group.Members.Count, state, Array.AsReadOnly(active.ToArray()));
    }

    private static SimulationMetrics Measure(Topology topology, Dictionary<Guid, ComponentResult> results, Dictionary<Guid, GroupResult> groups)
    {
        static double? Percentage(IEnumerable<double> values)
        {
            var points = values.ToArray();
            return points.Length == 0 ? null : 100 * points.Sum() / points.Length;
        }

        static double Service(Availability state) => state switch { Availability.Available => 1, Availability.Partial => 0.5, _ => 0 };
        var important = topology.Components.Where(node => node.Importance > 1).ToArray();
        return new SimulationMetrics(
            Percentage(results.Values.Select(item => item.Status == OperationalStatus.Offline ? 0d : 1d)),
            Percentage(results.Values.Select(item => Service(item.Service))),
            Percentage(groups.Values.Select(group => group.Service == Availability.Available ? 1d : 0d)),
            Percentage(results.Values.Where(item => item.ExpectedReach.HasFlag(NetworkContext.Internal) && item.Internal != Reachability.Unknown)
                .Select(item => item.Internal == Reachability.Reachable ? 1d : 0d)),
            Percentage(results.Values.Where(item => item.ExpectedReach.HasFlag(NetworkContext.External) && item.External != Reachability.Unknown)
                .Select(item => item.External == Reachability.Reachable ? 1d : 0d)),
            important.Length == 0 ? null : 100 * important.Sum(node => node.Importance * Service(results[node.Id].Service)) /
                important.Sum(node => node.Importance));
    }

    private sealed record Route(Guid Provider, Guid Consumer, bool Optional);

    private static void CollectPaths(Guid root, ILookup<Guid, Route> downstream,
        IReadOnlySet<Guid> failed, Dictionary<Guid, List<ImpactPath>> paths, Availability severity)
    {
        var reported = new HashSet<Guid>();
        var passes = severity == Availability.Unavailable ? new[] { true, false } : [false];
        foreach (var requiredOnly in passes)
        {
            var previous = new Dictionary<Guid, Guid> { [root] = root };
            var queue = new Queue<Guid>();
            queue.Enqueue(root);
            while (queue.TryDequeue(out var provider))
            {
                foreach (var edge in downstream[provider])
                {
                    if ((requiredOnly && edge.Optional) || failed.Contains(edge.Consumer) ||
                        !previous.TryAdd(edge.Consumer, provider))
                        continue;
                    queue.Enqueue(edge.Consumer);
                    if (!reported.Add(edge.Consumer))
                        continue;
                    var route = new List<Guid> { edge.Consumer };
                    for (var current = provider; current != root; current = previous[current])
                        route.Add(current);
                    route.Add(root);
                    route.Reverse();
                    if (!paths.TryGetValue(edge.Consumer, out var causes))
                        paths[edge.Consumer] = causes = [];
                    causes.Add(new ImpactPath(route.AsReadOnly(), requiredOnly ? Availability.Unavailable : Availability.Partial));
                }
            }
        }
    }
}
