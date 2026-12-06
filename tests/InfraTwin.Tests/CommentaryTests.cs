using InfraTwin.Application;
using InfraTwin.Core;

namespace InfraTwin.Tests;

public sealed class CommentaryTests
{
    [Fact]
    public async Task OptionalProviderRequiresAuthorizationAndCannotModifySimulation()
    {
        var project = DemoTopology.Create();
        var result = new SimulationEngine().Evaluate(project, new HashSet<Guid> { ModelSemanticsTests.Id(1) });
        CommentaryContext? received = null;
        var provider = new Stub((payload, _) =>
        {
            received = payload;
            return Task.FromResult<string?>("Review public access and failover assumptions.");
        });
        var commentary = new IncidentCommentaryService(provider, TimeSpan.FromSeconds(1));

        Assert.Equal(CommentaryOutcome.ConsentRequired, (await commentary.RequestAsync(project, result, false)).Outcome);
        Assert.Null(received);
        var response = await commentary.RequestAsync(project, result, true);
        Assert.Equal(CommentaryOutcome.Ready, response.Outcome);
        Assert.Equal("AI-generated commentary", response.Label);
        Assert.NotNull(received);
        Assert.Contains(received.Affected, node => node.External == Reachability.Unreachable);
        Assert.StartsWith("C", received.Affected[0].Reference);
        Assert.Equal(1, result.Offline);
    }

    [Fact]
    public async Task MissingTimedOutAndInvalidProvidersReturnStructuredErrors()
    {
        var project = Topology.Empty();
        var result = new SimulationEngine().Evaluate(project, new HashSet<Guid>());
        var timeout = TimeSpan.FromMilliseconds(25);
        var missing = new IncidentCommentaryService(null, timeout);
        var invalid = new IncidentCommentaryService(new Stub((_, _) => Task.FromResult<string?>(" ")), timeout);
        var unresponsive = new IncidentCommentaryService(new Stub((_, _) => new TaskCompletionSource<string?>().Task), timeout);
        Assert.Equal(CommentaryOutcome.NotConfigured, (await missing.RequestAsync(project, result, true)).Outcome);
        Assert.Equal(CommentaryOutcome.InvalidResponse, (await invalid.RequestAsync(project, result, true)).Outcome);
        Assert.Equal(CommentaryOutcome.TimedOut, (await unresponsive.RequestAsync(project, result, true)).Outcome);
    }

    private sealed class Stub(Func<CommentaryContext, CancellationToken, Task<string?>> explain) : IIncidentCommentaryProvider
    {
        public Task<string?> ExplainAsync(CommentaryContext context, CancellationToken cancellationToken) =>
            explain(context, cancellationToken);
    }
}
