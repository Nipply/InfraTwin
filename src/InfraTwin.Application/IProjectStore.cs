using InfraTwin.Core;

namespace InfraTwin.Application;

public interface IProjectStore
{
    Task<Topology> OpenAsync(string path, CancellationToken cancellationToken = default);
    Task SaveAsync(string path, Topology topology, CancellationToken cancellationToken = default);
}
