using InfraTwin.Application;
using InfraTwin.Core;
using InfraTwin.Infrastructure;

namespace InfraTwin.Tests;

public sealed class ModelSemanticsTests
{
    private static readonly SimulationEngine Engine = new();

    [Fact]
    public void UplinkFailureChangesAccessWithoutPoweringOffLocalEquipment()
    {
        var demo = DemoTopology.Create();
        var result = Engine.Evaluate(demo, new HashSet<Guid> { Id(1) });

        Assert.Equal(1, result.Offline);
        Assert.All(new[] { 2, 3, 4, 5, 8, 12 }, number =>
        {
            Assert.Equal(OperationalStatus.Online, result.Components[Id(number)].Status);
            Assert.Equal(Availability.Available, result.Components[Id(number)].Service);
        });
        var storefront = result.Components[Id(5)];
        Assert.Equal(Reachability.Unreachable, storefront.External);
        Assert.Equal(Reachability.Reachable, storefront.Internal);
        Assert.True(storefront.IsAffected);
        Assert.Equal(0, result.Metrics.External);
        Assert.Equal(100, result.Metrics.Internal);
        Assert.Equal(100, Engine.Evaluate(demo, new HashSet<Guid>()).Metrics.External);
    }

    [Fact]
    public void NetworkDirectionContextAndTransitAreApplied()
    {
        var nodes = new[] { Node(1) with { Origins = NetworkContext.Internal }, Node(2), Node(3), Node(4) };
        var graph = Topology.Empty() with
        {
            Components = nodes,
            Dependencies = [new(Id(2), Id(1), DependencyKind.Network, true), new(Id(3), Id(2), DependencyKind.Network)]
        };
        var result = Engine.Evaluate(graph, new HashSet<Guid>());
        Assert.Equal(Reachability.Reachable, result.Components[Id(2)].Internal);
        Assert.Equal(Reachability.Unreachable, result.Components[Id(3)].Internal);
        Assert.Equal(Reachability.Unreachable, result.Components[Id(4)].Internal);
        Assert.Equal(Reachability.Unknown, result.Components[Id(2)].External);

        nodes[1] = nodes[1] with { RoutesTraffic = true };
        result = Engine.Evaluate(graph, new HashSet<Guid>());
        Assert.Equal(Reachability.Reachable, result.Components[Id(3)].Internal);
        nodes[0] = nodes[0] with { Origins = NetworkContext.None };
        nodes[2] = nodes[2] with { Origins = NetworkContext.Internal };
        Assert.Equal(Reachability.Unreachable, Engine.Evaluate(graph, new HashSet<Guid>()).Components[Id(1)].Internal);
    }

    [Fact]
    public void HostingAffectsOperationAndExternalServiceRequiresRoute()
    {
        var graph = Topology.Empty() with
        {
            Components = [Node(1), Node(2), Node(3), Node(4) with { RoutesTraffic = true }],
            Dependencies =
            [
                new(Id(2), Id(1), DependencyKind.Hosting), new(Id(2), Id(3), DependencyKind.ExternalService),
                new(Id(4), Id(2), DependencyKind.Network), new(Id(3), Id(4), DependencyKind.Network)
            ]
        };
        var state = Engine.Evaluate(graph, new HashSet<Guid> { Id(4) }).Components[Id(2)];
        Assert.Equal(OperationalStatus.Online, state.Status);
        Assert.Equal(Availability.Unavailable, state.Service);
        Assert.Contains(state.Reasons, reason => reason.Contains("external provider"));
        Assert.Equal(Availability.Available, Engine.Evaluate(graph, new HashSet<Guid>()).Components[Id(2)].Service);
        Assert.Equal(OperationalStatus.Offline, Engine.Evaluate(graph, new HashSet<Guid> { Id(1) }).Components[Id(2)].Status);
    }

    [Fact]
    public void WebPoolDistinguishesReducedCoverageTotalLossAndRecovery()
    {
        var demo = DemoTopology.Create();
        var reduced = Engine.Evaluate(demo, new HashSet<Guid> { Id(6) });
        Assert.Equal(OperationalStatus.Online, reduced.Components[Id(5)].Status);
        Assert.Equal(Availability.Partial, reduced.Components[Id(5)].Service);
        Assert.Equal(0, reduced.Metrics.Redundancy);
        Assert.Equal(Id(7), Assert.Single(reduced.Groups.Values.Single().ActiveMembers));

        var lost = Engine.Evaluate(demo, new HashSet<Guid> { Id(6), Id(7) });
        Assert.Equal(Availability.Unavailable, lost.Components[Id(5)].Service);
        Assert.Equal(2, lost.Components[Id(5)].Paths.Count);
        Assert.Contains(lost.Components[Id(5)].Reasons, reason => reason.Contains("0/2 usable"));
        var restored = Engine.Evaluate(demo, new HashSet<Guid>());
        Assert.Equal(Availability.Available, restored.Components[Id(5)].Service);
        Assert.Equal(100, restored.Metrics.Redundancy);
    }

    [Theory]
    [InlineData(GroupPolicy.Any, Availability.Partial)]
    [InlineData(GroupPolicy.All, Availability.Unavailable)]
    [InlineData(GroupPolicy.Minimum, Availability.Partial)]
    public void ConfigurableThresholdsUseTheNumberOfUsableMembers(GroupPolicy policy, Availability expected)
    {
        var graph = GroupGraph(new(Id(50), "Pool", Id(1), [Id(2), Id(3), Id(4)], policy, 2, GroupMode.ActiveActive));
        Assert.Equal(expected, Engine.Evaluate(graph, new HashSet<Guid> { Id(2) }).Components[Id(1)].Service);
        if (policy == GroupPolicy.Minimum)
            Assert.Equal(Availability.Unavailable, Engine.Evaluate(graph, new HashSet<Guid> { Id(2), Id(3) }).Components[Id(1)].Service);
    }

    [Fact]
    public void PassiveStandbyPromotesInConfiguredOrderAndFailsBack()
    {
        var group = new RedundancyGroup(Id(50), "Pool", Id(1), [Id(3), Id(4), Id(2)],
            GroupPolicy.Any, 1, GroupMode.ActivePassive, Id(2));
        var graph = GroupGraph(group);
        Assert.Equal(Id(2), Assert.Single(Engine.Evaluate(graph, new HashSet<Guid>()).Groups[group.Id].ActiveMembers));
        Assert.Equal(Id(3), Assert.Single(Engine.Evaluate(graph, new HashSet<Guid> { Id(2) }).Groups[group.Id].ActiveMembers));
        Assert.Equal(Id(4), Assert.Single(Engine.Evaluate(graph, new HashSet<Guid> { Id(2), Id(3) }).Groups[group.Id].ActiveMembers));
        Assert.Equal(Id(2), Assert.Single(Engine.Evaluate(graph, new HashSet<Guid> { Id(3) }).Groups[group.Id].ActiveMembers));
        Assert.Throws<InvalidDataException>(() => GroupGraph(group with { PrimaryId = Id(1) }).Validate());
    }

    [Fact]
    public async Task VersionOneMigrationPreservesLegacyOperationalCascadeAndMetadata()
    {
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var json = $$$"""
            {"schemaVersion":1,"name":"Legacy",
              "components":[
                {"id":"{{{Id(1)}}}","name":"A","type":"internet","description":"","position":{"x":5,"y":6}},
                {"id":"{{{Id(2)}}}","name":"B","type":"router","description":"","position":{"x":7,"y":8},"configuration":{"role":"edge"}}],
              "dependencies":[{"providerId":"{{{Id(1)}}}","consumerId":"{{{Id(2)}}}","kind":"required"}]}
            """;
            await File.WriteAllTextAsync(file, json);
            var store = new JsonProjectStore();
            var project = await store.OpenAsync(file);
            Assert.Equal(2, project.SchemaVersion);
            Assert.Equal("edge", project.Components[1].Configuration!["role"]);
            Assert.Equal(new CanvasPosition(7, 8), project.Components[1].Position);
            Assert.Equal(DependencyKind.LegacyRequired, Assert.Single(project.Dependencies).Kind);
            Assert.Equal(OperationalStatus.Offline, Engine.Evaluate(project, new HashSet<Guid> { Id(1) }).Components[Id(2)].Status);
            await store.SaveAsync(file, project);
            Assert.Equal(project.Dependencies, (await store.OpenAsync(file)).Dependencies);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void RemovingReferencedComponentKeepsTheGraphAndScriptsValid()
    {
        var demo = DemoTopology.Create();
        var changed = demo.RemoveComponent(Id(6));
        changed.Validate();
        Assert.Single(Assert.Single(changed.Groups).Members);
        Assert.DoesNotContain(changed.SavedScenarios.SelectMany(scenario => scenario.Steps), step => step.ComponentId == Id(6));
        Assert.DoesNotContain(changed.Dependencies, edge => edge.ConsumerId == Id(6) || edge.ProviderId == Id(6));
        Assert.Empty(changed.RemoveComponent(Id(7)).Groups);
        Assert.Equal(12, demo.Components.Count);
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("dangling")]
    [InlineData("enum")]
    public void ValidationRejectsInvalidTopologyInputs(string defect)
    {
        var graph = Topology.Empty() with { Components = [Node(1), Node(2)] };
        graph = defect switch
        {
            "duplicate" => graph with { Components = [Node(1), Node(1)] },
            "dangling" => graph with { Dependencies = [new(Id(3), Id(1), DependencyKind.Required)] },
            _ => graph with { Dependencies = [new(Id(2), Id(1), (DependencyKind)999)] }
        };
        Assert.Throws<InvalidDataException>(graph.Validate);
    }

    internal static Topology GroupGraph(RedundancyGroup group) => Topology.Empty() with
    {
        Components = [Node(1), Node(2), Node(3), Node(4)],
        RedundancyGroups = [group]
    };
    internal static Component Node(int number) => new(Id(number), $"Node {number}", ComponentType.GenericService, "", new(0, 0));
    internal static Guid Id(int number) => new(number, 0, 0, new byte[8]);
}
