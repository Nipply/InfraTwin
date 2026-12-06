using InfraTwin.Application;
using InfraTwin.Core;

namespace InfraTwin.Tests;

public sealed class SimulationTests
{
    private readonly SimulationEngine engine = new();

    [Fact]
    public void SingleFailureLeavesIndependentComponentsOnline()
    {
        var graph = Model([], 2);
        var result = engine.Evaluate(graph, new HashSet<Guid> { Id(1) });

        Assert.True(result.Components[Id(1)].IsDirectFailure);
        Assert.Equal(OperationalStatus.Offline, result.Components[Id(1)].Status);
        Assert.Equal(OperationalStatus.Online, result.Components[Id(2)].Status);
        Assert.Equal(50, result.HealthPercent);
    }

    [Fact]
    public void RequiredDependenciesCascadeAndReportProviderFirstPaths()
    {
        var graph = Model([Requires(2, 1), Requires(3, 2)]);
        var result = engine.Evaluate(graph, new HashSet<Guid> { Id(1) });

        Assert.True(result.Components[Id(3)].IsAffected);
        Assert.Equal(OperationalStatus.Online, result.Components[Id(3)].Status);
        Assert.Equal(Availability.Unavailable, result.Components[Id(3)].Service);
        Assert.Equal(new[] { Id(1), Id(2), Id(3) }, Assert.Single(result.Components[Id(3)].Paths).ComponentIds);
    }

    [Fact]
    public void OptionalDependencyCapsImpactAtDegraded()
    {
        var graph = Model([new(Id(2), Id(1), DependencyKind.Optional), Requires(3, 2)]);
        var result = engine.Evaluate(graph, new HashSet<Guid> { Id(1) });

        Assert.Equal(2, result.Components.Values.Count(item => item.Service == Availability.Partial));
        Assert.Equal(100.0 / 3, result.Metrics.Services);
        Assert.Equal(Availability.Partial, Assert.Single(result.Components[Id(3)].Paths).Contribution);
    }

    [Fact]
    public void ConcurrentFailuresReportEachCauseAndPreferTheWorstContribution()
    {
        var graph = Model([Requires(3, 1), new(Id(3), Id(2), DependencyKind.Optional)]);
        var result = engine.Evaluate(graph, new HashSet<Guid> { Id(2), Id(1) });

        Assert.Equal(2, result.Offline);
        Assert.Equal(new[] { Availability.Unavailable, Availability.Partial },
            result.Components[Id(3)].Paths.Select(path => path.Contribution));
    }

    [Fact]
    public void RequiredRouteTakesPrecedenceOverShorterOptionalRoute()
    {
        var graph = Model([Requires(2, 1), Requires(3, 2), new(Id(3), Id(1), DependencyKind.Optional)]);
        var result = engine.Evaluate(graph, new HashSet<Guid> { Id(1) });

        Assert.Equal(new[] { Id(1), Id(2), Id(3) }, Assert.Single(result.Components[Id(3)].Paths).ComponentIds);
    }

    [Fact]
    public void RecoveryPreservesFailuresThatAreStillActive()
    {
        var graph = Model([Requires(3, 1), Requires(3, 2)]);
        var session = new SimulationSession(engine, TimeProvider.System);
        session.SetFailed(graph, Id(1), true);
        session.SetFailed(graph, Id(2), true);
        var partial = session.SetFailed(graph, Id(1), false);
        var recovered = session.SetFailed(graph, Id(2), false);

        Assert.Equal(2, partial.Components.Values.Count(item => item.Service == Availability.Unavailable));
        Assert.Equal(Id(2), Assert.Single(partial.Components[Id(3)].Paths).ComponentIds[0]);
        Assert.Equal(3, recovered.Online);
        Assert.Equal(EventLevel.Recovery, session.Events[0].Level);
    }

    [Fact]
    public void CyclesStayOnlineUntilSeededAndRecoverCleanly()
    {
        var graph = Model([Requires(2, 1), Requires(3, 2), Requires(1, 3)]);
        var session = new SimulationSession(engine, TimeProvider.System);

        Assert.Equal(3, session.Start(graph, "Start").Online);
        Assert.All(session.SetFailed(graph, Id(1), true).Components.Values, item => Assert.Equal(Availability.Unavailable, item.Service));
        Assert.Equal(3, session.SetFailed(graph, Id(1), false).Online);
    }

    [Fact]
    public void ResetClearsAllDirectFailuresAndRetainsHistory()
    {
        var graph = Model([Requires(3, 1)]);
        var session = new SimulationSession(engine, TimeProvider.System);
        session.SetFailed(graph, Id(1), true);
        session.SetFailed(graph, Id(2), true);
        var reset = session.Reset(graph);

        Assert.Equal(100, reset.HealthPercent);
        Assert.All(reset.Components.Values, state => Assert.False(state.IsDirectFailure));
        Assert.Equal(3, session.Events.Count);
    }

    [Fact]
    public void TopologyEditRecalculatesAnActiveIncidentAndRecordsTheChange()
    {
        var graph = Model([Requires(3, 1)]);
        var session = new SimulationSession(engine, TimeProvider.System);
        var initial = session.SetFailed(graph, Id(1), true);

        var degradedGraph = graph with { Dependencies = [new(Id(3), Id(1), DependencyKind.Optional)] };
        var updated = session.TopologyChanged(degradedGraph, initial);

        Assert.True(updated.Components[Id(1)].IsDirectFailure);
        Assert.Equal(Availability.Partial, updated.Components[Id(3)].Service);
        Assert.Equal(EventLevel.Recovery, session.Events[0].Level);
        Assert.Equal("Health changed after topology edit", session.Events[0].Action);
    }

    [Fact]
    public void EmptyProjectHasNoHealthPercentage()
    {
        Assert.Null(engine.Evaluate(Topology.Empty(), new HashSet<Guid>()).HealthPercent);
    }

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);

    private static Dependency Requires(int consumer, int provider) => new(Id(consumer), Id(provider), DependencyKind.Required);

    private static Topology Model(Dependency[] edges, int count = 3) =>
        new(Topology.CurrentSchema, "Test project", Enumerable.Range(1, count).Select(i =>
            new Component(Id(i), $"Component {i}", ComponentType.GenericService, "", new CanvasPosition(0, 0))).ToArray(), edges);
}
