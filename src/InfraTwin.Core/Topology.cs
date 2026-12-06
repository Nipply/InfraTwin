using System.Text.Json.Serialization;

namespace InfraTwin.Core;

public enum ComponentType
{
    Internet, Router, Firewall, NetworkSwitch, WebServer, ApplicationServer,
    DatabaseServer, Storage, VirtualMachine, LoadBalancer, GenericService
}

public enum OperationalStatus { Online, Degraded, Offline }

public enum DependencyKind { Required, Optional, Network, ExternalService, Hosting, LegacyRequired, LegacyOptional }

[Flags]
public enum NetworkContext { None = 0, Internal = 1, External = 2, Both = Internal | External }

public enum Availability { Available, Partial, Unavailable, Unknown }

public enum Reachability { Unknown, Reachable, Unreachable }

public enum ResourceKind { Processing, Requests, Storage, Bandwidth }

public sealed record CapacityProfile(ResourceKind Resource, double Limit, double Demand, double WarningPercent);

public enum GroupMode { ActiveActive, ActivePassive }

public enum GroupPolicy { Any, All, Minimum }

public sealed record RedundancyGroup(Guid Id, string Name, Guid ConsumerId, IReadOnlyList<Guid> Members,
    GroupPolicy Policy, int Minimum, GroupMode Mode, Guid? PrimaryId = null, double Demand = 0)
{
    public int Required => Policy switch { GroupPolicy.Any => 1, GroupPolicy.All => Members.Count, _ => Minimum };
}

public enum ScenarioAction { Fail, Recover }

public sealed record ScenarioStep(Guid ComponentId, ScenarioAction Action,
    int DelayMilliseconds = ScenarioStep.DefaultDelayMilliseconds, string Description = "")
{
    public const int DefaultDelayMilliseconds = 3000;
    public const int MaxDelayMilliseconds = 600000;
}

public sealed record Scenario(Guid Id, string Name, string Description, IReadOnlyList<ScenarioStep> Steps)
{
    [JsonIgnore]
    public TimeSpan Duration => TimeSpan.FromMilliseconds(Steps.Sum(step => (long)step.DelayMilliseconds));
}

public readonly record struct CanvasPosition(double X, double Y);

public sealed record Component(
    Guid Id, string Name, ComponentType Type, string Description,
    CanvasPosition Position, IReadOnlyDictionary<string, string>? Configuration = null,
    NetworkContext Origins = NetworkContext.None, bool RoutesTraffic = false,
    NetworkContext ExpectedReach = NetworkContext.None, int Importance = 1, CapacityProfile? Capacity = null);

public sealed record Dependency(Guid ConsumerId, Guid ProviderId, DependencyKind Kind, bool OneWay = false, NetworkContext Traffic = NetworkContext.Both)
{
    public bool IsNetwork => Kind == DependencyKind.Network;
    public bool ChangesOperation => Kind is DependencyKind.Hosting or DependencyKind.LegacyRequired or DependencyKind.LegacyOptional;
    public bool IsOptional => Kind is DependencyKind.Optional or DependencyKind.LegacyOptional;
}

public sealed record Topology(
    int SchemaVersion, string Name, IReadOnlyList<Component> Components,
    IReadOnlyList<Dependency> Dependencies,
    IReadOnlyList<RedundancyGroup>? RedundancyGroups = null, IReadOnlyList<Scenario>? Scenarios = null)
{
    public const int CurrentSchema = 2;
    public const int MaxComponents = 500;
    public const int MaxDependencies = 4000;
    public const double MaxResource = 1e15;
    public const double MaxCoordinate = 100000;

    [JsonIgnore]
    public IReadOnlyList<RedundancyGroup> Groups => RedundancyGroups ?? [];
    [JsonIgnore]
    public IReadOnlyList<Scenario> SavedScenarios => Scenarios ?? [];

    public static Topology Empty() => new(CurrentSchema, "Untitled project", [], []);

    public void Validate()
    {
        if (SchemaVersion != CurrentSchema)
            throw new InvalidDataException($"Unsupported project schema {SchemaVersion}. Expected {CurrentSchema}.");
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 100 || Components is null || Dependencies is null)
            throw new InvalidDataException("A project needs a name, components array and dependencies array.");
        if (Components.Count > MaxComponents || Dependencies.Count > MaxDependencies)
            throw new InvalidDataException($"A project can hold up to {MaxComponents} components and {MaxDependencies} dependencies.");

        var ids = new HashSet<Guid>();
        foreach (var component in Components)
        {
            if (component is null || component.Id == Guid.Empty || !ids.Add(component.Id))
                throw new InvalidDataException("Component IDs must be present and unique.");
            if (string.IsNullOrWhiteSpace(component.Name) || component.Name.Length > 80 ||
                component.Description is null || component.Description.Length > 2000 || !Enum.IsDefined(component.Type))
                throw new InvalidDataException("Each component needs a valid name, type and description (which may be empty).");
            if (!double.IsFinite(component.Position.X) || !double.IsFinite(component.Position.Y) ||
                Math.Abs(component.Position.X) > MaxCoordinate || Math.Abs(component.Position.Y) > MaxCoordinate)
                throw new InvalidDataException("Component coordinates are outside the supported canvas range.");
            if (((component.Origins | component.ExpectedReach) & ~(NetworkContext.Internal | NetworkContext.External)) != 0 ||
                component.Importance is < 1 or > 100)
                throw new InvalidDataException("Network contexts or component importance are invalid. Importance must be 1–100.");
            if (component.Capacity is { } capacity &&
                (!Enum.IsDefined(capacity.Resource) || !double.IsFinite(capacity.Limit) ||
                    capacity.Limit is < 0.000001 or > MaxResource || !double.IsFinite(capacity.Demand) ||
                    capacity.Demand is < 0 or > MaxResource || !double.IsFinite(capacity.WarningPercent) ||
                    capacity.WarningPercent is < 1 or > 100))
                throw new InvalidDataException("Capacity needs a positive limit, nonnegative demand and a warning threshold of 1–100%.");
            if (component.Configuration is { } configuration &&
                (configuration.Count > 40 || configuration.Any(pair => string.IsNullOrWhiteSpace(pair.Key) ||
                    pair.Key.Contains('=') || pair.Key.Contains('\n') || pair.Key.Contains('\r') ||
                    pair.Key.Length > 80 || pair.Value is null || pair.Value.Length > 500 ||
                    pair.Value.Contains('\n') || pair.Value.Contains('\r'))))
                throw new InvalidDataException("Configuration supports up to 40 single-line key/value pairs.");
        }

        var pairs = new HashSet<(Guid, Guid, DependencyKind)>();
        foreach (var edge in Dependencies)
        {
            if (edge is null || edge.ConsumerId == edge.ProviderId || !ids.Contains(edge.ConsumerId) ||
                !ids.Contains(edge.ProviderId) || !Enum.IsDefined(edge.Kind) || (edge.IsNetwork ? edge.Traffic is < NetworkContext.Internal or > NetworkContext.Both :
                    edge.OneWay || edge.Traffic != NetworkContext.Both) ||
                !pairs.Add((edge.ConsumerId, edge.ProviderId, edge.Kind)) ||
                (edge.IsNetwork && !edge.OneWay && !pairs.Add((edge.ProviderId, edge.ConsumerId, edge.Kind))))
                throw new InvalidDataException("Relationships must be unique and connect two different existing components.");
        }

        if (Groups.Count > 100 || SavedScenarios.Count > 100)
            throw new InvalidDataException("Projects support up to 100 redundancy groups and 100 scenarios.");
        var nodes = Components.ToDictionary(node => node.Id);
        var groupIds = new HashSet<Guid>();
        foreach (var group in Groups)
        {
            if (group is null || group.Id == Guid.Empty || !groupIds.Add(group.Id) ||
                string.IsNullOrWhiteSpace(group.Name) || group.Name.Length > 80 || !ids.Contains(group.ConsumerId) ||
                group.Members is null || group.Members.Count == 0 || group.Members.Distinct().Count() != group.Members.Count ||
                group.Members.Any(id => id == group.ConsumerId || !ids.Contains(id)) ||
                !Enum.IsDefined(group.Mode) || !Enum.IsDefined(group.Policy) ||
                group.Required < 1 || group.Required > group.Members.Count ||
                (group.Mode == GroupMode.ActivePassive && (group.Required != 1 ||
                    group.PrimaryId is not Guid primary || !group.Members.Contains(primary))) ||
                (group.Mode == GroupMode.ActiveActive && group.PrimaryId is not null))
                throw new InvalidDataException("Invalid redundancy group. Active/passive requires one primary and a threshold of one.");
            if (!double.IsFinite(group.Demand) || group.Demand is < 0 or > MaxResource ||
                group.Demand > 0 && (group.Members.Any(id => nodes[id].Capacity is null) ||
                    group.Members.Select(id => nodes[id].Capacity!.Resource).Distinct().Count() != 1))
                throw new InvalidDataException("Group demand requires a capacity profile with the same resource on every member.");
        }

        var scenarioIds = new HashSet<Guid>();
        foreach (var scenario in SavedScenarios)
        {
            if (scenario is null || scenario.Id == Guid.Empty || !scenarioIds.Add(scenario.Id) ||
                string.IsNullOrWhiteSpace(scenario.Name) || scenario.Name.Length > 80 || scenario.Description is null ||
                scenario.Description.Length > 2000 || scenario.Steps is null || scenario.Steps.Count is < 1 or > 100 ||
                scenario.Steps.Any(step => step is null || !ids.Contains(step.ComponentId) || !Enum.IsDefined(step.Action)))
                throw new InvalidDataException("Each scenario needs a unique ID, a name and 1–100 valid steps.");
            if (scenario.Steps.Any(step => step.DelayMilliseconds is < 0 or > ScenarioStep.MaxDelayMilliseconds ||
                step.Description is null || step.Description.Length > 240))
                throw new InvalidDataException("Scenario events need a delay from 0 to 600 seconds and a note of at most 240 characters.");
        }
    }

    public Topology RemoveComponent(Guid id) => this with
    {
        Components = Components.Where(item => item.Id != id).ToArray(),
        Dependencies = Dependencies.Where(item => item.ProviderId != id && item.ConsumerId != id).ToArray(),
        // A threshold or primary must be an explicit decision. Drop groups that cannot remain valid.
        RedundancyGroups = Groups.Where(group => group.ConsumerId != id && group.PrimaryId != id)
            .Select(group => group with { Members = group.Members.Where(member => member != id).ToArray() })
            .Where(group => group.Members.Count >= Math.Max(1, group.Required)).ToArray(),
        Scenarios = SavedScenarios.Select(scenario => scenario with
        {
            Steps = scenario.Steps.Where(step => step.ComponentId != id).ToArray()
        }).Where(scenario => scenario.Steps.Count > 0).ToArray()
    };
}
