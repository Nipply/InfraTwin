using System.Text;
using InfraTwin.Core;

namespace InfraTwin.Application;

public static class SimulationReport
{
    public static string Markdown(Topology project, SimulationResult result, IReadOnlyList<SimulationEvent> history,
        ScenarioRun? run, string view)
    {
        var names = project.Components.ToDictionary(node => node.Id, node => node.Name);
        var report = new StringBuilder();
        report.AppendLine($"# {Cell(project.Name)}").AppendLine();
        report.AppendLine($"**Results** · {Cell(view)}").AppendLine();
        report.AppendLine($"{project.Components.Count} components · {project.Dependencies.Count} relationships · {project.Groups.Count} redundancy groups").AppendLine();
        report.AppendLine("## Modeled metrics").AppendLine();
        report.AppendLine("| Metric | Result |").AppendLine("| --- | ---: |");
        Metric("Operational components", result.Metrics.Operational);
        Metric("Service score", result.Metrics.Services);
        Metric("Redundancy coverage", result.Metrics.Redundancy);
        Metric("Internal access", result.Metrics.Internal);
        Metric("External access", result.Metrics.External);
        Metric("Weighted important services", result.Metrics.ImportantServices);
        report.AppendLine().AppendLine("## Scenario and recovery").AppendLine();
        if (run is not null)
        {
            report.AppendLine($"**{Cell(run.Name)}** · {run.ImpairedSteps}/{run.Steps} impaired steps · {run.RemainingFailures} faults at scenario end.");
            report.AppendLine().AppendLine($"Baseline → scenario end service score: {Format(run.Baseline.Services)} → {Format(run.Final.Services)}.");
            report.AppendLine($"Baseline → scenario end external access: {Format(run.Baseline.External)} → {Format(run.Final.External)}.");
        }
        else
            report.AppendLine("No scenario run recorded for this model revision.");

        report.AppendLine().AppendLine($"Viewed state: {result.Components.Values.Count(item => item.IsDirectFailure)} manual faults, " +
            $"{result.Components.Values.Count(item => item.IsAffected)} indirectly affected.");
        report.AppendLine().AppendLine("## Component inventory").AppendLine();
        report.AppendLine("| Component | Type | Operation | Service | Internal | External | Capacity |");
        report.AppendLine("| --- | --- | --- | --- | --- | --- | --- |");
        foreach (var node in project.Components)
        {
            var item = result.Components[node.Id];
            var capacity = item.Capacity?.Utilization is double value ? $"{item.Capacity.Resource} {value:0}%" : "—";
            report.AppendLine($"| {Cell(node.Name)} | {node.Type} | {item.Status} | {SimulationEngine.Describe(item.Service)} | {item.Internal} | {item.External} | {capacity} |");
        }

        report.AppendLine().AppendLine("## Relationships").AppendLine();
        foreach (var group in project.Dependencies.GroupBy(edge => edge.Kind).OrderBy(group => group.Key))
            report.AppendLine($"- {group.Key} · {group.Count()}");
        report.AppendLine().AppendLine("## Redundancy").AppendLine();
        foreach (var group in project.Groups)
        {
            var item = result.Groups[group.Id];
            report.AppendLine($"- **{Cell(group.Name)}** · {Cell(names[group.ConsumerId])} · {item.Usable}/{item.Total} usable · " +
                $"requires {item.Required} · {group.Mode} · {SimulationEngine.Describe(item.Service)} · " +
                $"active: {Cell(string.Join(", ", item.ActiveMembers.Select(id => names[id])))}");
        }
        if (project.Groups.Count == 0)
            report.AppendLine("No redundancy groups configured.");

        report.AppendLine().AppendLine("## Impact explanations").AppendLine();
        var incidents = new DeterministicAnalysisService().Analyze(project, result);
        foreach (var item in incidents.DirectFailures.Concat(incidents.AffectedComponents))
        {
            report.AppendLine($"- **{Cell(item.Name)}** · {Cell(item.Summary)}");
            foreach (var chain in item.Chains)
                report.AppendLine($"  - {Cell(chain)}");
        }

        report.AppendLine().AppendLine("## Event history (latest first)").AppendLine();
        report.AppendLine("| Timestamp | Scenario offset | Level | Event | Note | State |");
        report.AppendLine("| --- | ---: | --- | --- | --- | --- |");
        foreach (var item in history)
        {
            var offset = item.ScenarioTime is TimeSpan time ? $"{time.TotalSeconds:0.###} s" : "—";
            report.AppendLine($"| {item.Timestamp:yyyy-MM-dd HH:mm:ss zzz} | {offset} | {item.Level} | {Cell(item.Action)} | {Cell(item.Note)} | {Cell(item.Details)} |");
        }
        report.AppendLine().AppendLine("## Modeling assumptions").AppendLine();
        report.AppendLine("Operations, service availability and modeled access are evaluated separately. Service scores use 1 for available, 0.5 for partial and 0 for unavailable. Access coverage uses explicitly expected targets with a configured origin. Active/passive failover and recovery are instantaneous. Capacity compares declared demand to a threshold using model units. These metrics describe this simulation and do not estimate real uptime.");
        return report.ToString();

        void Metric(string caption, double? value) => report.AppendLine($"| {caption} | {Format(value)} |");
        static string Format(double? value) => SimulationMetrics.Show(value);
    }

    private static string Cell(string text) => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
        .Replace("\\", "\\\\").Replace("|", "\\|").Replace("'", "&#39;").Replace("`", "&#96;").Replace("*", "\\*")
        .Replace("[", "\\[").Replace("]", "\\]").Replace("\r", " ").Replace("\n", " ");
}
