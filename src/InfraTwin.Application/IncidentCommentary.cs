using InfraTwin.Core;

namespace InfraTwin.Application;

public enum CommentaryOutcome { Ready, ConsentRequired, NotConfigured, TimedOut, Unavailable, InvalidResponse }

public sealed record CommentaryComponent(string Reference, ComponentType Type, OperationalStatus Operation,
    Availability Service, Reachability Internal, Reachability External, bool ManuallyFailed);
public sealed record CommentaryGroup(int Total, int Usable, int Required, Availability Service);
public sealed record CommentaryContext(SimulationMetrics Metrics, IReadOnlyList<CommentaryComponent> Affected,
    IReadOnlyList<CommentaryGroup> Groups, int DirectFailures, int TotalComponents);
public sealed record CommentaryResponse(CommentaryOutcome Outcome, string? Text = null)
{
    public string Label => "AI-generated commentary";
}

public interface IIncidentCommentaryProvider
{
    Task<string?> ExplainAsync(CommentaryContext context, CancellationToken cancellationToken);
}

public sealed class IncidentCommentaryService(IIncidentCommentaryProvider? provider, TimeSpan timeout)
{
    public async Task<CommentaryResponse> RequestAsync(Topology project, SimulationResult result,
        bool explicitlyAuthorized, CancellationToken cancellationToken = default)
    {
        if (!explicitlyAuthorized)
            return new(CommentaryOutcome.ConsentRequired);
        if (provider is null)
            return new(CommentaryOutcome.NotConfigured);

        var context = new CommentaryContext(result.Metrics,
            project.Components.Where(node => result.Components[node.Id] is { } state && (state.IsAffected || state.IsDirectFailure))
                .OrderByDescending(node => result.Components[node.Id].IsDirectFailure).ThenBy(node => node.Id).Take(50)
                .Select((node, index) =>
                {
                    var state = result.Components[node.Id];
                    return new CommentaryComponent($"C{index + 1:000}", node.Type, state.Status, state.Service,
                        state.Internal, state.External, state.IsDirectFailure);
                }).ToArray(),
            result.Groups.Values.Where(group => group.Service != Availability.Available).OrderBy(group => group.Id).Take(30)
                .Select(group => new CommentaryGroup(group.Total, group.Usable, group.Required, group.Service)).ToArray(),
            result.Components.Values.Count(item => item.IsDirectFailure), result.Total);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            var reply = await provider.ExplainAsync(context, deadline.Token).WaitAsync(timeout, cancellationToken);
            return string.IsNullOrWhiteSpace(reply) || reply.Length > 5000
                ? new(CommentaryOutcome.InvalidResponse) : new(CommentaryOutcome.Ready, reply.Trim());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (TimeoutException) { return new(CommentaryOutcome.TimedOut); }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { return new(CommentaryOutcome.TimedOut); }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException or OperationCanceledException)
        {
            return new(CommentaryOutcome.Unavailable);
        }
    }
}
