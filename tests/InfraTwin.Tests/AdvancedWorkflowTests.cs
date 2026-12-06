using InfraTwin.Application;
using InfraTwin.Core;
using InfraTwin.Desktop;
using InfraTwin.Infrastructure;
using static InfraTwin.Tests.ModelSemanticsTests;

namespace InfraTwin.Tests;

public sealed class AdvancedWorkflowTests
{
    [Fact]
    public void ScenarioReplayRebuildsExactStatesAndNeverMutatesLiveFaults()
    {
        var graph = DemoTopology.Create();
        var session = new SimulationSession(new SimulationEngine(), TimeProvider.System);
        session.Start(graph, "Start");
        var scenario = graph.SavedScenarios.Single(item => item.Name == "Web pool failover");

        var live = session.RunScenario(graph, scenario);
        var trace = session.ReplayableEvents;
        var first = session.Replay(graph, trace[^4]);
        Assert.Equal(Availability.Partial, first.Components[Id(5)].Service);
        Assert.Equal(90, first.Components[Id(7)].Capacity!.Utilization);
        var second = session.Replay(graph, trace[^3]);
        Assert.Equal(Availability.Unavailable, second.Components[Id(5)].Service);
        var repeated = session.Replay(graph, trace[^4]);
        Assert.Equal(first.Components[Id(5)].Service, repeated.Components[Id(5)].Service);
        Assert.Equal(first.Metrics, repeated.Metrics);
        Assert.Equal(first.Components.Values.Select(item => (item.ComponentId, item.Status, item.Service, item.Internal, item.External)),
            repeated.Components.Values.Select(item => (item.ComponentId, item.Status, item.Service, item.Internal, item.External)));
        Assert.Equal(12, live.Online);
        Assert.Equal(12, session.Refresh(graph).Online);
        Assert.Equal(3, session.LastScenario!.ImpairedSteps);
        Assert.Equal(0, session.LastScenario.RemainingFailures);
        var revised = graph.RemoveComponent(Id(6));
        session.TopologyChanged(revised, live);
        Assert.Throws<InvalidOperationException>(() => session.Replay(revised, trace[^4]));
    }

    [Fact]
    public async Task StagedScenarioCommitsTheSameHistoryAsSynchronousExecution()
    {
        var graph = DemoTopology.Create();
        var engine = new SimulationEngine();
        var expected = new SimulationSession(engine, TimeProvider.System);
        var staged = new SimulationSession(engine, TimeProvider.System);
        expected.Start(graph, "Opened");
        staged.Start(graph, "Opened");
        var scenario = graph.SavedScenarios[1];
        var standard = expected.RunScenario(graph, scenario);
        var parallel = await staged.RunScenarioAsync(graph, scenario);
        Assert.Equal(standard.Metrics, parallel.Metrics);
        Assert.Equal(expected.Events.Select(item => item.Action), staged.Events.Select(item => item.Action));
        Assert.Equal(staged.ReplayableEvents.Count, staged.Events.Count);
        Assert.Equal(Availability.Unavailable, staged.Replay(graph, staged.ReplayableEvents[^2]).Components[Id(8)].Service);
    }

    [Fact]
    public void CapacityDegradesOperationAtThresholdAndRedistributionRespectsQuorum()
    {
        var engine = new SimulationEngine();
        var members = new[] { Id(2), Id(3) };
        var group = new RedundancyGroup(Id(50), "Pool", Id(1), members, GroupPolicy.All, 2, GroupMode.ActiveActive, Demand: 80);
        var graph = GroupGraph(group);
        graph = graph with { Components = graph.Components.Select(node => members.Contains(node.Id)
            ? node with { Capacity = new(ResourceKind.Requests, 50, 10, 100) } : node).ToArray() };
        var nominal = engine.Evaluate(graph, new HashSet<Guid>());
        Assert.Equal(100, nominal.Components[Id(2)].Capacity!.Utilization);
        Assert.Equal(OperationalStatus.Degraded, nominal.Components[Id(2)].Status);

        var lost = engine.Evaluate(graph, new HashSet<Guid> { Id(2) });
        Assert.Equal(Availability.Unavailable, lost.Groups[group.Id].Service);
        Assert.Empty(lost.Groups[group.Id].ActiveMembers);
        Assert.Equal(20, lost.Components[Id(3)].Capacity!.Utilization);
        Assert.Null(lost.Components[Id(2)].Capacity!.Utilization);
        Assert.Throws<InvalidDataException>(() => (graph with { Components = [Node(1), Node(2), Node(3), Node(4)] }).Validate());
    }

    [Fact]
    public async Task ScenariosGroupsCapacityAndContextsRoundTrip()
    {
        var original = DemoTopology.Create();
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonProjectStore();
            await store.SaveAsync(file, original);
            var loaded = await store.OpenAsync(file);
            Assert.Equal(original.Components[5].Capacity, loaded.Components[5].Capacity);
            Assert.Equal(original.Groups[0].Members, loaded.Groups[0].Members);
            Assert.Equal(original.Groups[0].Demand, loaded.Groups[0].Demand);
            Assert.Equal(original.SavedScenarios.SelectMany(item => item.Steps), loaded.SavedScenarios.SelectMany(item => item.Steps));
            Assert.Equal(original.Dependencies, loaded.Dependencies);
            Assert.Equal(NetworkContext.Both, loaded.Components.Single(item => item.Id == Id(5)).ExpectedReach);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void LayoutAndTraceHandleCyclesAndDisconnectedNodes()
    {
        var graph = Topology.Empty() with
        {
            Components = Enumerable.Range(1, 6).Select(Node).ToArray(),
            Dependencies = [new(Id(2), Id(1), DependencyKind.Required), new(Id(3), Id(2), DependencyKind.Required),
                new(Id(2), Id(3), DependencyKind.Required), new(Id(4), Id(3), DependencyKind.Required)]
        };
        var layout = TopologyLayout.Arrange(graph);
        Assert.Equal(6, layout.Values.Distinct().Count());
        Assert.True(layout[Id(1)].X < layout[Id(2)].X);
        Assert.Equal(layout[Id(2)].X, layout[Id(3)].X);
        Assert.True(layout[Id(4)].X > layout[Id(3)].X);
        var trace = TopologyTrace.Explore(graph, Id(2));
        Assert.Equal(1, trace.Upstream[Id(1)]);
        Assert.Equal(2, trace.Downstream[Id(4)]);
        Assert.DoesNotContain(Id(5), trace.Downstream.Keys);
        Assert.DoesNotContain(Id(2), trace.Downstream.Keys);
    }

    [Fact]
    public void MovingLayoutAndDeletingReferencesAreReversibleWorkspaceEdits()
    {
        var model = new WorkspaceViewModel(new SimulationSession(new SimulationEngine(), TimeProvider.System),
            new DeterministicAnalysisService(), new JsonProjectStore());
        var original = model.Project;
        var result = model.Result;
        model.Layout();
        Assert.Same(result, model.Result);
        Assert.NotEqual(original.Components[0].Position, model.Project.Components[0].Position);
        model.Undo();
        Assert.Same(original, model.Project);
        Assert.False(model.IsDirty);
        model.Redo();
        Assert.True(model.IsDirty);

        model.Select(Id(6));
        model.DeleteSelection();
        Assert.DoesNotContain(model.Project.Groups[0].Members, id => id == Id(6));
        model.Undo();
        Assert.Contains(Id(6), model.Project.Groups[0].Members);
        Assert.Contains(model.Project.SavedScenarios.SelectMany(item => item.Steps), step => step.ComponentId == Id(6));
        model.Redo();
        Assert.DoesNotContain(model.Project.Components, item => item.Id == Id(6));
    }

    [Fact]
    public void ReportUsesActualScenarioStatesAndEscapesNames()
    {
        var engine = new SimulationEngine();
        var graph = DemoTopology.Create() with { Name = "Demo | <script>" };
        var session = new SimulationSession(engine, TimeProvider.System);
        session.Start(graph, "Start");
        session.RunScenario(graph, graph.SavedScenarios[0]);
        var result = session.Replay(graph, session.ReplayableEvents[^2]);
        var report = SimulationReport.Markdown(graph, result, session.Events, session.LastScenario, "Historical");
        Assert.Contains("Demo \\| &lt;script&gt;", report);
        Assert.Contains("| Storefront LB | LoadBalancer | Online | Available | Reachable | Unreachable |", report);
        Assert.Contains("Internet continuity", report);
        Assert.Contains("nominal route", report, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MaximumSizeCyclicTopologyProducesBoundedConsistentResults()
    {
        var nodes = Enumerable.Range(1, Topology.MaxComponents).Select(Node).ToArray();
        var arcs = new List<Dependency>();
        for (var index = 0; index < nodes.Length; index++)
        {
            for (var jump = 1; jump <= 8; jump++)
                arcs.Add(new(nodes[(index + jump) % nodes.Length].Id, nodes[index].Id, DependencyKind.Required));
        }
        var graph = Topology.Empty() with { Components = nodes, Dependencies = arcs };
        var engine = new SimulationEngine();
        var result = engine.Evaluate(graph, new HashSet<Guid> { Id(1), Id(11), Id(201) });
        Assert.Equal(Topology.MaxComponents - 3, result.Online);
        Assert.All(result.Components.Values, item => Assert.Equal(Availability.Unavailable, item.Service));
        Assert.Equal(Topology.MaxComponents, TopologyLayout.Arrange(graph).Values.Distinct().Count());
        Assert.All(engine.Evaluate(graph, new HashSet<Guid>()).Components.Values, item => Assert.Equal(Availability.Available, item.Service));
    }
}
