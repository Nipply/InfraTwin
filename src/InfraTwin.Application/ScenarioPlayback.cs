using InfraTwin.Core;

namespace InfraTwin.Application;

public enum ScenarioPlaybackState { Playing, Paused, Completed, Stopped }

public sealed class ScenarioPlayback
{
    private readonly SimulationSession session;
    private readonly Topology topology;
    private readonly SimulationResult baseline;
    private readonly List<SimulationEvent> history;
    private TimeSpan nextEvent;
    private int impairedSteps;

    internal ScenarioPlayback(SimulationSession session, Topology topology, Scenario scenario,
        SimulationResult baseline, SimulationEvent start)
    {
        this.session = session;
        this.topology = topology;
        this.baseline = baseline;
        Scenario = scenario;
        Result = baseline;
        history = [start];
        History = history.AsReadOnly();
        nextEvent = Delay(scenario.Steps[0]);
    }

    public Scenario Scenario { get; }
    public SimulationResult Result { get; private set; }
    public IReadOnlyList<SimulationEvent> History { get; }
    public ScenarioPlaybackState State { get; private set; } = ScenarioPlaybackState.Playing;
    public bool IsActive => State is ScenarioPlaybackState.Playing or ScenarioPlaybackState.Paused;
    public int Applied { get; private set; }
    public TimeSpan Elapsed { get; private set; }

    public bool Advance(TimeSpan simulationTime)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(simulationTime, TimeSpan.Zero);
        if (State != ScenarioPlaybackState.Playing)
            return false;

        // Apply at most one event per tick so even consecutive zero-delay events are visible.
        if (simulationTime < nextEvent - Elapsed)
        {
            Elapsed += simulationTime;
            return false;
        }
        return Next();
    }

    public bool Next()
    {
        if (!IsActive)
            return false;
        Elapsed = nextEvent;
        var step = Scenario.Steps[Applied];
        var transition = session.ApplyScenarioStep(topology, step, Applied + 1, Scenario.Steps.Count, Elapsed);
        Result = transition.Result;
        history.Add(transition.Event);
        Applied++;
        if (Result.Components.Any(pair =>
            pair.Value.Status > baseline.Components[pair.Key].Status ||
            pair.Value.Service > baseline.Components[pair.Key].Service ||
            !baseline.Components[pair.Key].HasConnectivityLoss && pair.Value.HasConnectivityLoss))
            impairedSteps++;

        if (Applied == Scenario.Steps.Count)
        {
            State = ScenarioPlaybackState.Completed;
            session.CompleteScenario(new ScenarioRun(Scenario.Name, baseline.Metrics, Result.Metrics,
                Applied, impairedSteps, transition.Event.DirectFailures.Count));
        }
        else
            nextEvent += Delay(Scenario.Steps[Applied]);
        return true;
    }

    public void Pause()
    {
        if (State == ScenarioPlaybackState.Playing)
            State = ScenarioPlaybackState.Paused;
    }

    public void Resume()
    {
        if (State == ScenarioPlaybackState.Paused)
            State = ScenarioPlaybackState.Playing;
    }

    public void Stop()
    {
        if (!IsActive)
            return;
        State = ScenarioPlaybackState.Stopped;
        session.StopScenario(Result, Elapsed);
    }

    private static TimeSpan Delay(ScenarioStep step) => TimeSpan.FromMilliseconds(step.DelayMilliseconds);
}
