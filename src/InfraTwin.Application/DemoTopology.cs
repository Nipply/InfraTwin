using InfraTwin.Core;

namespace InfraTwin.Application;

public static class DemoTopology
{
    public static Topology Create()
    {
        var internet = Node(1, "Internet uplink", ComponentType.Internet, 744, 0,
            "Fictional ISP uplink for InfraTwin Test Lab.") with { Origins = NetworkContext.External };
        var router = Node(2, "Edge router", ComponentType.Router, 496, 0,
            "Routes traffic between the ISP and lab edge.") with { RoutesTraffic = true };
        var firewall = Node(3, "Edge firewall", ComponentType.Firewall, 248, 0,
            "Policy boundary for the public storefront.") with { RoutesTraffic = true };
        var network = Node(4, "Core switch", ComponentType.NetworkSwitch, 0, 0,
            "Distributes traffic to the storefront and lab network.") with
            { Origins = NetworkContext.Internal, RoutesTraffic = true };
        var ingress = Node(5, "Storefront LB", ComponentType.LoadBalancer, 0, 124,
            "Distributes requests across the redundant storefront web tier.") with
            { ExpectedReach = NetworkContext.Both, Importance = 10 };
        var web1 = Node(6, "Web frontend 01", ComponentType.WebServer, 248, 124,
            "First storefront HTTPS frontend.") with { Capacity = new(ResourceKind.Requests, 100, 0, 85) };
        var web2 = Node(7, "Web frontend 02", ComponentType.WebServer, 248, 248,
            "Second storefront HTTPS frontend.") with { Capacity = new(ResourceKind.Requests, 100, 0, 85) };
        var application = Node(8, "Commerce API", ComponentType.ApplicationServer, 496, 124,
            "Business logic for orders, catalog and inventory.");
        var database = Node(9, "Orders database", ComponentType.DatabaseServer, 744, 124,
            "Primary database for the storefront and internal order desk.", new Dictionary<string, string>
            {
                ["engine"] = "PostgreSQL", ["role"] = "primary"
            });
        var storage = Node(10, "Shared storage", ComponentType.Storage, 744, 248,
            "Provides persistent data volumes and backup retention.");
        var backup = Node(11, "Backup worker", ComponentType.VirtualMachine, 744, 372,
            "Handles retention jobs on shared storage independently of the live database.");
        var internalService = Node(12, "Order desk", ComponentType.GenericService, 496, 248,
            "Internal test order service powered by the Commerce API.") with
            { ExpectedReach = NetworkContext.Internal, Importance = 5 };

        return new Topology(Topology.CurrentSchema, "InfraTwin Test Lab",
            [internet, router, firewall, network, ingress, web1, web2, application, database, storage, backup, internalService],
            [
                Connect(internet, router), Connect(router, firewall), Connect(firewall, network), Connect(network, ingress),
                Connect(network, internalService, NetworkContext.Internal),
                Connect(network, application, NetworkContext.Internal),
                Connect(network, database, NetworkContext.Internal),
                Needs(web1, application), Needs(web2, application), Needs(application, database),
                Needs(database, storage), Needs(backup, storage), Needs(internalService, application)
            ],
            [new(Id(101), "Storefront web pool", ingress.Id, [web1.Id, web2.Id],
                GroupPolicy.Any, 1, GroupMode.ActiveActive, Demand: 90)],
            [
                Exercise(201, "Internet continuity", "Lose public access while internal operations continue, then restore the uplink.",
                    Fail(internet, 3, "Interrupt the external path. Check that the lab devices and internal storefront stay available."),
                    Recover(internet, 8, "Restore outside access to the storefront.")),
                Exercise(202, "Database incident", "Trace storefront and order desk service loss, then recover.",
                    Fail(database, 3, "Trace service loss through Commerce API to the storefront and order desk."),
                    Recover(database, 8, "Restore the database and check downstream service recovery.")),
                Exercise(203, "Web pool failover", "Observe reduced redundancy, full loss, and staged recovery.",
                    Fail(web1, 3, "One frontend remains. Inspect its utilization and reduced redundancy."),
                    Fail(web2, 6, "The web pool is below quorum and storefront service is unavailable."),
                    Recover(web1, 7, "One frontend returns and restores partial service."),
                    Recover(web2, 6, "Both frontends are available and the load is balanced again."))
            ]);
    }

    private static Guid Id(int id) => new(id, 0, 0, new byte[8]);
    private static Scenario Exercise(int id, string name, string description, params ScenarioStep[] steps) =>
        new(Id(id), name, description, steps);
    private static ScenarioStep Fail(Component node, int seconds, string note) => new(node.Id, ScenarioAction.Fail, seconds * 1000, note);
    private static ScenarioStep Recover(Component node, int seconds, string note) => new(node.Id, ScenarioAction.Recover, seconds * 1000, note);

    private static Dependency Connect(Component source, Component destination, NetworkContext traffic = NetworkContext.Both) =>
        new(destination.Id, source.Id, DependencyKind.Network, Traffic: traffic);

    private static Component Node(int id, string name, ComponentType type, double x, double y,
        string description, IReadOnlyDictionary<string, string>? configuration = null) =>
        new(Id(id), name, type, description, new CanvasPosition(x, y), configuration);

    private static Dependency Needs(Component consumer, Component provider, DependencyKind kind = DependencyKind.Required) =>
        new(consumer.Id, provider.Id, kind);
}
