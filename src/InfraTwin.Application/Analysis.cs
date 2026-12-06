using InfraTwin.Core;

namespace InfraTwin.Application;

public sealed record ImpactExplanation(Guid ComponentId, string Name, string Summary, IReadOnlyList<string> Chains);

public sealed record IncidentAnalysis(
    string Summary, IReadOnlyList<ImpactExplanation> DirectFailures, IReadOnlyList<ImpactExplanation> AffectedComponents);

public interface IInfrastructureAnalysisService
{
    IncidentAnalysis Analyze(Topology topology, SimulationResult result);
}

public sealed class DeterministicAnalysisService : IInfrastructureAnalysisService
{
    public IncidentAnalysis Analyze(Topology topology, SimulationResult result)
    {
        var names = topology.Components.ToDictionary(node => node.Id, node => node.Name);
        var failures = new List<ImpactExplanation>();
        var affected = new List<ImpactExplanation>();
        var chainTexts = new List<string>();
        foreach (var node in topology.Components)
        {
            var state = result.Components[node.Id];
            if (!state.IsDirectFailure && !state.IsAffected)
                continue;

            var summary = $"Operation {state.Status.ToString().ToLowerInvariant()} · Service {SimulationEngine.Describe(state.Service).ToLowerInvariant()}.";
            if (state.Reasons.Count > 0)
                summary += " " + string.Join(" ", state.Reasons);
            chainTexts.Clear();
            chainTexts.AddRange(state.Paths.Select(path =>
                $"{string.Join(" → ", path.ComponentIds.Select(id => names[id]))} ({SimulationEngine.Describe(path.Contribution).ToLowerInvariant()})"));
            chainTexts.AddRange(state.ConnectivityPaths.Select(path => $"{path.Context} nominal route: " +
                string.Join(" → ", path.NominalPath.Select(id => names[id] +
                    (result.Components[id].Status == OperationalStatus.Offline ? " (offline)" : "")))));
            (state.IsDirectFailure ? failures : affected).Add(new(node.Id, node.Name, summary, chainTexts.ToArray()));
        }

        var situation = result.Total == 0 ? "Add components to evaluate modeled infrastructure."
            : failures.Count == 0 && affected.Count == 0 ? "No active modeled impacts."
            : $"{failures.Count} direct · {affected.Count} indirectly affected.";
        return new IncidentAnalysis(situation, failures.AsReadOnly(), affected.AsReadOnly());
    }
}
