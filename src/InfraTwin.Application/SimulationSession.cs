using InfraTwin.Core;

namespace InfraTwin.Application;

public enum EventLevel { Info, Warning, Recovery }

public sealed record SimulationEvent(DateTimeOffset Timestamp, EventLevel Level, string Action, string Details,
    int Revision, IReadOnlyList<Guid> DirectFailures, TimeSpan? ScenarioTime = null, string Note = "");

public sealed record ScenarioRun(string Name, SimulationMetrics Baseline, SimulationMetrics Final,
    int Steps, int ImpairedSteps, int RemainingFailures);

public sealed class SimulationSession(SimulationEngine engine, TimeProvider clock)
{
    private readonly HashSet<Guid> failed = [];
    private readonly List<SimulationEvent> events = [];
    private int revision;
    private int scenarioActive;

    public bool IsScenarioActive => Volatile.Read(ref scenarioActive) != 0;

    public IReadOnlyList<SimulationEvent> Events => events.AsReadOnly();
    public IReadOnlyList<SimulationEvent> ReplayableEvents => events.Where(item => item.Revision == revision).Reverse().ToArray();
    public ScenarioRun? LastScenario { get; private set; }

    public SimulationResult Start(Topology topology, string action)
    {
        EnsureScenarioIdle();
        events.Clear();
        failed.Clear();
        revision++;
        LastScenario = null;
        return Run(topology, action);
    }

    public SimulationResult Reset(Topology topology, string action = "Simulation reset")
    {
        EnsureScenarioIdle();
        failed.Clear();
        return Run(topology, action, EventLevel.Recovery);
    }

    public ScenarioPlayback BeginScenario(Topology topology, Scenario scenario)
    {
        ReserveScenario();
        try
        {
            if (!topology.SavedScenarios.Contains(scenario))
                throw new InvalidOperationException("Select a saved scenario in this project.");
            var baseline = engine.Evaluate(topology, new HashSet<Guid>());
            failed.Clear();
            LastScenario = null;
            Record(baseline, $"{scenario.Name} · started", EventLevel.Info, TimeSpan.Zero);
            return new ScenarioPlayback(this, topology, scenario, baseline, events[0]);
        }
        catch
        {
            ReleaseScenario();
            throw;
        }
    }

    public SimulationResult RunScenario(Topology topology, Scenario scenario) =>
        CalculateScenario(topology, scenario, CancellationToken.None);

    private SimulationResult CalculateScenario(Topology topology, Scenario scenario, CancellationToken cancellationToken)
    {
        var playback = BeginScenario(topology, scenario);
        try
        {
            while (playback.IsActive)
            {
                cancellationToken.ThrowIfCancellationRequested();
                playback.Next();
            }
            return playback.Result;
        }
        finally
        {
            playback.Stop();
        }
    }

    public async Task<SimulationResult> RunScenarioAsync(Topology topology, Scenario scenario, CancellationToken cancellationToken = default)
    {
        ReserveScenario();
        try
        {
            // Stage instant runs off the UI thread. Cancellation leaves the live result and history untouched.
            var staged = await Task.Run(() =>
            {
                var scratch = new SimulationSession(engine, clock);
                var result = scratch.CalculateScenario(topology, scenario, cancellationToken);
                return (result, scratch);
            }, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            failed.Clear();
            failed.UnionWith(staged.scratch.failed);
            LastScenario = staged.scratch.LastScenario;
            events.InsertRange(0, staged.scratch.events.Select(item => item with { Revision = revision }));
            if (events.Count > 200)
                events.RemoveRange(200, events.Count - 200);
            return staged.result;
        }
        finally
        {
            ReleaseScenario();
        }
    }

    internal (SimulationResult Result, SimulationEvent Event) ApplyScenarioStep(Topology topology, ScenarioStep step, int number, int total, TimeSpan time)
    {
        var result = ApplyStep(topology, step.ComponentId, step.Action == ScenarioAction.Fail, $"{number}/{total} · ", time, step.Description);
        return (result, events[0]);
    }

    internal void CompleteScenario(ScenarioRun report)
    {
        LastScenario = report;
        ReleaseScenario();
    }

    internal void StopScenario(SimulationResult result, TimeSpan elapsed)
    {
        Record(result, "Scenario stopped · kept current state", EventLevel.Info, elapsed);
        ReleaseScenario();
    }

    private void ReserveScenario()
    {
        if (Interlocked.CompareExchange(ref scenarioActive, 1, 0) != 0)
            throw new InvalidOperationException("A scenario is already running.");
    }

    private void ReleaseScenario() => Volatile.Write(ref scenarioActive, 0);

    private void EnsureScenarioIdle()
    {
        if (IsScenarioActive)
            throw new InvalidOperationException("Stop the active scenario before changing the live simulation.");
    }

    public SimulationResult Replay(Topology topology, SimulationEvent item)
    {
        if (item.Revision != revision)
            throw new InvalidOperationException("This event belongs to an earlier topology revision.");
        return engine.Evaluate(topology, item.DirectFailures.ToHashSet());
    }

    public SimulationResult SetFailed(Topology topology, Guid id, bool isFailed)
    {
        EnsureScenarioIdle();
        return ApplyStep(topology, id, isFailed, "");
    }

    private SimulationResult ApplyStep(Topology topology, Guid id, bool isFailed, string prefix, TimeSpan? time = null, string note = "")
    {
        var node = topology.Components.FirstOrDefault(item => item.Id == id)
            ?? throw new ArgumentException("The component is no longer in this project.", nameof(id));
        if (isFailed)
            failed.Add(id);
        else
            failed.Remove(id);

        var result = engine.Evaluate(topology, failed);
        Record(result, prefix + (isFailed ? $"Failed {node.Name}" : $"Recovered {node.Name}"),
            isFailed ? EventLevel.Warning : EventLevel.Recovery, time, note);
        return result;
    }

    public SimulationResult Refresh(Topology topology)
    {
        EnsureScenarioIdle();
        failed.IntersectWith(topology.Components.Select(node => node.Id));
        return engine.Evaluate(topology, failed);
    }

    public SimulationResult Run(Topology topology, string action = "Simulation evaluated", EventLevel level = EventLevel.Info)
    {
        var result = Refresh(topology);
        Record(result, action, level);
        return result;
    }

    public SimulationResult TopologyChanged(Topology topology, SimulationResult previous)
    {
        EnsureScenarioIdle();
        revision++;
        LastScenario = null;
        var result = Refresh(topology);
        var changed = result.Components.Values.Where(item => previous.Components.TryGetValue(item.ComponentId, out var before) &&
            (before.Status, before.Service, before.Internal, before.External) != (item.Status, item.Service, item.Internal, item.External)).ToArray();
        var removedIncident = previous.Components.Values.Any(item => (item.IsDirectFailure || item.IsAffected) &&
            !result.Components.ContainsKey(item.ComponentId));
        var worsened = changed.Any(item =>
        {
            var prior = previous.Components[item.ComponentId];
            return item.Status > prior.Status || item.Service > prior.Service ||
                item.HasConnectivityLoss && !prior.HasConnectivityLoss;
        });
        var healthChanged = changed.Length > 0 || removedIncident;
        Record(result, healthChanged ? "Health changed after topology edit" : "Topology revised",
            worsened ? EventLevel.Warning : healthChanged ? EventLevel.Recovery : EventLevel.Info);
        return result;
    }

    private void Record(SimulationResult result, string action, EventLevel level, TimeSpan? time = null, string note = "")
    {
        var services = SimulationMetrics.Show(result.Metrics.Services);
        events.Insert(0, new SimulationEvent(clock.GetLocalNow(), level, action,
            $"{result.Online} online · {result.Degraded} degraded · {result.Offline} offline · {services} service score",
            revision, Array.AsReadOnly(failed.Order().ToArray()), time, note));
        if (events.Count > 200)
            events.RemoveAt(events.Count - 1);
    }
}
