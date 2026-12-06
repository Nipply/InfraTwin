using InfraTwin.Application;
using InfraTwin.Core;
using InfraTwin.Infrastructure;

namespace InfraTwin.Tests;

public sealed class ProjectTests
{
    [Fact]
    public async Task RoundTripPreservesTopologyPositionsAndConfiguration()
    {
        var path = Path.Combine(Path.GetTempPath(), $"infratwin-{Guid.NewGuid():N}.json");
        var store = new JsonProjectStore();
        var project = DemoTopology.Create();
        try
        {
            await store.SaveAsync(path, project);
            var loaded = await store.OpenAsync(path);
            Assert.Equal(project.Name, loaded.Name);
            Assert.Equal(project.SchemaVersion, loaded.SchemaVersion);
            Assert.Equal(project.Dependencies.ToArray(), loaded.Dependencies.ToArray());
            Assert.Equal(project.Components.Select(item => item with { Configuration = null }),
                loaded.Components.Select(item => item with { Configuration = null }));
            Assert.Equal("PostgreSQL", loaded.Components.Single(node => node.Type == ComponentType.DatabaseServer).Configuration!["engine"]);

            await store.SaveAsync(path, loaded with { Name = "Renamed" });
            Assert.Equal("Renamed", (await store.OpenAsync(path)).Name);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("""{"schemaVersion":1,"name":"Empty","components":[]}""")]
    [InlineData("""{"schemaVersion":99,"name":"Unknown","components":[],"dependencies":[]}""")]
    [InlineData("""{"schemaVersion":1,"name":"Empty","components":[],"dependencies":[null]}""")]
    public async Task LoadRejectsMalformedOrUnsupportedFiles(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"infratwin-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(path, json);
            await Assert.ThrowsAsync<InvalidDataException>(() => new JsonProjectStore().OpenAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void DemoDatabaseFailureImpactsStorefrontButLeavesBackupOnline()
    {
        var demo = DemoTopology.Create();
        var database = demo.Components.Single(node => node.Type == ComponentType.DatabaseServer);
        var session = new SimulationSession(new SimulationEngine(), TimeProvider.System);
        var result = session.SetFailed(demo, database.Id, true);
        var analysis = new DeterministicAnalysisService().Analyze(demo, result);

        Assert.Equal(12, result.Total);
        Assert.Equal(11, result.Online);
        Assert.Equal(1, result.Offline);
        Assert.Equal(6, result.Components.Values.Count(item => item.Service == Availability.Unavailable));
        Assert.Equal(database.Id, Assert.Single(analysis.DirectFailures).ComponentId);
        Assert.Contains("Orders database → Commerce API", analysis.AffectedComponents.SelectMany(item => item.Chains)
            .Select(chain => chain.Split(" (", StringSplitOptions.None)[0]));
        Assert.Equal(12, session.SetFailed(demo, database.Id, false).Online);
    }
}
