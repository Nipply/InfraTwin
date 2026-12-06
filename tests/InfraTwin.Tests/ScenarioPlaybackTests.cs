using System.Text.Json.Nodes;
using InfraTwin.Application;
using InfraTwin.Core;
using InfraTwin.Desktop;
using InfraTwin.Infrastructure;

namespace InfraTwin.Tests;

public sealed class ScenarioPlaybackTests
{
    private readonly Topology project = DemoTopology.Create();
    private readonly SimulationSession session = new(new SimulationEngine(), TimeProvider.System);
    private static Guid Id(int number) => ModelSemanticsTests.Id(number);

    [Fact]
    public void DatabaseScenarioPublishesFailureAndRecoveryAtConfiguredTimes()
    {
        Assert.Equal("InfraTwin Test Lab", project.Name);
        var scenario = project.SavedScenarios.Single(item => item.Name == "Database incident");
        var run = session.BeginScenario(project, scenario);
        Assert.Equal(TimeSpan.Zero, run.Elapsed);
        Assert.All(run.Result.Components.Values, item => Assert.Equal(OperationalStatus.Online, item.Status));
        Assert.False(run.Advance(TimeSpan.FromMilliseconds(2999)));
        Assert.Single(session.Events);

        Assert.True(run.Advance(TimeSpan.FromMilliseconds(1)));
        Assert.Equal(OperationalStatus.Offline, run.Result.Components[Id(9)].Status);
        Assert.Equal(OperationalStatus.Online, run.Result.Components[Id(8)].Status);
        Assert.Equal(Availability.Unavailable, run.Result.Components[Id(8)].Service);
        Assert.Equal(Availability.Available, run.Result.Components[Id(11)].Service);
        Assert.Equal(TimeSpan.FromSeconds(3), session.Events[0].ScenarioTime);
        Assert.Equal(scenario.Steps[0].Description, session.Events[0].Note);

        Assert.False(run.Advance(TimeSpan.FromSeconds(7)));
        Assert.Equal(OperationalStatus.Offline, run.Result.Components[Id(9)].Status);
        Assert.True(run.Advance(TimeSpan.FromSeconds(1)));
        Assert.Equal(ScenarioPlaybackState.Completed, run.State);
        Assert.False(session.IsScenarioActive);
        Assert.Equal(scenario.Duration, run.Elapsed);
        Assert.Equal(new[] { TimeSpan.Zero, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(11) },
            run.History.Select(item => item.ScenarioTime!.Value));
        Assert.All(run.Result.Components.Values, item => Assert.Equal(Availability.Available, item.Service));
        Assert.Equal(1, session.LastScenario!.ImpairedSteps);
        Assert.Equal(0, session.LastScenario.RemainingFailures);
        Assert.False(run.Next());
    }

    [Fact]
    public void PauseFreezesElapsedTimeAndResumePreservesRemainingDelay()
    {
        var run = session.BeginScenario(project, project.SavedScenarios[0]);
        run.Advance(TimeSpan.FromSeconds(2));
        run.Pause();
        Assert.Equal(ScenarioPlaybackState.Paused, run.State);
        Assert.False(run.Advance(TimeSpan.FromHours(1)));
        Assert.Equal(TimeSpan.FromSeconds(2), run.Elapsed);
        Assert.Equal(0, run.Applied);

        run.Resume();
        Assert.False(run.Advance(TimeSpan.FromMilliseconds(999)));
        Assert.True(run.Advance(TimeSpan.FromMilliseconds(1)));
        Assert.Equal(Reachability.Unreachable, run.Result.Components[Id(5)].External);
        Assert.Equal(Reachability.Reachable, run.Result.Components[Id(5)].Internal);
        run.Pause();
        Assert.True(run.Next());
        Assert.Equal(Reachability.Reachable, run.Result.Components[Id(5)].External);
    }

    [Fact]
    public void EqualTimestampsRemainOrderedAndEachAdvanceShowsAtMostOneEvent()
    {
        var scenario = project.SavedScenarios[2];
        scenario = scenario with { Steps = scenario.Steps.Select(step => step with { DelayMilliseconds = 0 }).ToArray() };
        var graph = project with { Scenarios = [scenario] };
        var run = session.BeginScenario(graph, scenario);
        Assert.True(run.Advance(TimeSpan.FromMinutes(2)));
        Assert.Equal(1, run.Applied);
        Assert.Equal(Availability.Partial, run.Result.Components[Id(5)].Service);
        Assert.True(run.Advance(TimeSpan.Zero));
        Assert.Equal(2, run.Applied);
        Assert.Equal(Availability.Unavailable, run.Result.Components[Id(5)].Service);
        Assert.True(run.Next());
        Assert.Equal(Availability.Partial, run.Result.Components[Id(5)].Service);
        Assert.True(run.Next());
        Assert.Equal(Availability.Available, run.Result.Components[Id(5)].Service);
        Assert.All(run.History, item => Assert.Equal(TimeSpan.Zero, item.ScenarioTime));
    }

    [Fact]
    public async Task StopRetainsLastLiveStateAndPreventsOverlapUntilReleased()
    {
        var scenario = project.SavedScenarios[0];
        var run = session.BeginScenario(project, scenario);
        Assert.Throws<InvalidOperationException>(() => session.BeginScenario(project, scenario));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.RunScenarioAsync(project, scenario));
        Assert.Throws<InvalidOperationException>(() => session.Reset(project));
        Assert.Throws<InvalidOperationException>(() => session.SetFailed(project, Id(4), true));
        Assert.True(run.Next());
        run.Stop();
        Assert.Equal(ScenarioPlaybackState.Stopped, run.State);
        Assert.False(run.Advance(TimeSpan.FromMinutes(1)));
        Assert.Equal(OperationalStatus.Offline, session.Refresh(project).Components[Id(1)].Status);
        Assert.Contains("Scenario stopped", session.Events[0].Action);
        var restarted = session.BeginScenario(project, scenario);
        Assert.Equal(OperationalStatus.Online, restarted.Result.Components[Id(1)].Status);
        restarted.Stop();
    }

    [Fact]
    public async Task InstantCancellationDuringStagingKeepsExistingLiveStateAndHistory()
    {
        using var cancellation = new CancellationTokenSource();
        var clock = new CancellingClock(cancellation);
        var controlled = new SimulationSession(new SimulationEngine(), clock);
        controlled.Start(project, "Opened");
        controlled.SetFailed(project, Id(9), true);
        var oldHistory = controlled.Events.ToArray();
        clock.CancelAfter = 2; // Cancel when staging records its first event after the baseline.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            controlled.RunScenarioAsync(project, project.SavedScenarios[0], cancellation.Token));
        Assert.Equal(oldHistory, controlled.Events);
        Assert.Equal(OperationalStatus.Offline, controlled.Refresh(project).Components[Id(9)].Status);
        Assert.False(controlled.IsScenarioActive);
    }

    [Fact]
    public async Task InteractiveAndInstantPlaybackHaveIdenticalFinalResultsAndPlannedHistory()
    {
        var scenario = project.SavedScenarios[2];
        var run = session.BeginScenario(project, scenario);
        foreach (var step in scenario.Steps)
            Assert.True(run.Advance(TimeSpan.FromMilliseconds(step.DelayMilliseconds)));
        var other = new SimulationSession(new SimulationEngine(), TimeProvider.System);
        var instant = await other.RunScenarioAsync(project, scenario);
        Assert.Equal(run.Result.Metrics, instant.Metrics);
        Assert.Equal(run.Result.Components.Values.Select(item => (item.Status, item.Service, item.Internal, item.External)),
            instant.Components.Values.Select(item => (item.Status, item.Service, item.Internal, item.External)));
        Assert.Equal(session.LastScenario, other.LastScenario);
        Assert.Equal(run.History.Select(item => (item.Action, item.ScenarioTime, item.Note)),
            other.ReplayableEvents.Select(item => (item.Action, item.ScenarioTime, item.Note)));
    }

    [Fact]
    public void HistoricalNavigationDuringPausedPlaybackDoesNotRewindTheLiveRun()
    {
        var workspace = new WorkspaceViewModel(session, new DeterministicAnalysisService(), new JsonProjectStore());
        var scenario = workspace.Project.SavedScenarios[0];
        workspace.StartScenario(scenario);
        var original = workspace.Project;
        workspace.AdvanceScenario(TimeSpan.FromSeconds(3));
        Assert.Equal(1, workspace.Result.Offline);
        workspace.Layout();
        workspace.NewProject();
        Assert.Same(original, workspace.Project);
        workspace.PauseScenario();
        workspace.StepReplay(-1);
        Assert.True(workspace.IsReplay);
        Assert.Equal(0, workspace.Result.Offline);
        workspace.ResumeScenario();
        Assert.False(workspace.IsReplay);
        Assert.Equal(1, workspace.Result.Offline);
        workspace.AdvanceScenario(TimeSpan.FromSeconds(8));
        Assert.False(workspace.IsScenarioActive);
        Assert.Equal(0, workspace.Result.Offline);
    }

    [Fact]
    public async Task TimingAndNotesRoundTripAndOlderScenarioDataGetsDefaultTiming()
    {
        var file = Path.Combine(Path.GetTempPath(), $"scenario-{Guid.NewGuid():N}.json");
        var store = new JsonProjectStore();
        try
        {
            var named = project with { Name = "User's Scenario Project" };
            await store.SaveAsync(file, named);
            var timed = await store.OpenAsync(file);
            Assert.Equal(named.SavedScenarios[1].Steps, timed.SavedScenarios[1].Steps);
            var json = JsonNode.Parse(await File.ReadAllTextAsync(file))!;
            foreach (var step in json["scenarios"]![0]!["steps"]!.AsArray())
            {
                step!.AsObject().Remove("delayMilliseconds");
                step.AsObject().Remove("description");
            }
            await File.WriteAllTextAsync(file, json.ToJsonString());
            var older = await store.OpenAsync(file);
            Assert.Equal(named.Name, older.Name);
            Assert.Equal(new[] { ScenarioAction.Fail, ScenarioAction.Recover },
                older.SavedScenarios[0].Steps.Select(step => step.Action));
            Assert.All(older.SavedScenarios[0].Steps, step =>
            {
                Assert.Equal(ScenarioStep.DefaultDelayMilliseconds, step.DelayMilliseconds);
                Assert.Empty(step.Description);
            });
            Assert.Equal(TimeSpan.FromSeconds(6), older.SavedScenarios[0].Duration);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(600001)]
    public void ScenarioValidationRejectsOutOfRangeDelays(int delay)
    {
        var scenario = project.SavedScenarios[0] with { Steps = [new(Id(1), ScenarioAction.Fail, delay)] };
        Assert.Throws<InvalidDataException>(() => (project with { Scenarios = [scenario] }).Validate());
    }

    [Fact]
    public void ScenarioValidationRejectsMissingTarget()
    {
        var scenario = project.SavedScenarios[0] with { Steps = [new(Guid.Empty, ScenarioAction.Fail)] };
        Assert.Throws<InvalidDataException>(() => (project with { Scenarios = [scenario] }).Validate());
    }

    private sealed class CancellingClock(CancellationTokenSource cancellation) : TimeProvider
    {
        internal int CancelAfter { get; set; } = int.MaxValue;

        public override DateTimeOffset GetUtcNow()
        {
            if (--CancelAfter == 0)
                cancellation.Cancel();
            return DateTimeOffset.UnixEpoch;
        }
    }
}
