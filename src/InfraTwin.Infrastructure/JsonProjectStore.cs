using System.Text.Json;
using System.Text.Json.Serialization;
using InfraTwin.Application;
using InfraTwin.Core;

namespace InfraTwin.Infrastructure;

public sealed class JsonProjectStore : IProjectStore
{
    private const int MaxBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        IgnoreReadOnlyProperties = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectRequiredConstructorParameters = true,
        Converters =
        {
            new JsonStringEnumConverter<ComponentType>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<DependencyKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<NetworkContext>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<GroupPolicy>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<GroupMode>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<ResourceKind>(JsonNamingPolicy.CamelCase, allowIntegerValues: false),
            new JsonStringEnumConverter<ScenarioAction>(JsonNamingPolicy.CamelCase, allowIntegerValues: false)
        }
    };

    public async Task<Topology> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous);
        if (input.Length > MaxBytes)
            throw new InvalidDataException("The project file exceeds 16 MB.");
        var bytes = new byte[(int)input.Length];
        await input.ReadExactlyAsync(bytes, cancellationToken);
        if (input.ReadByte() != -1)
            throw new InvalidDataException("The project file changed while it was being read.");

        try
        {
            var project = JsonSerializer.Deserialize<Topology>(bytes, Options)
                ?? throw new InvalidDataException("The project file is empty.");
            if (project.SchemaVersion == 1)
                project = MigrateVersionOne(project);
            project.Validate();
            return project;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"Invalid project JSON near {error.Path ?? "$"}. Check the schema and component fields.", error);
        }
    }

    private static Topology MigrateVersionOne(Topology project)
    {
        if (project.Dependencies is null || project.Dependencies.Any(edge =>
                edge is null || edge.Kind is not (DependencyKind.Required or DependencyKind.Optional)))
            throw new InvalidDataException("Schema 1 supports only required and optional dependencies.");

        // Older files had no network semantics. Preserve their behavior until an author reclassifies the edges.
        return project with
        {
            SchemaVersion = Topology.CurrentSchema,
            Dependencies = project.Dependencies.Select(edge => edge with
            {
                Kind = edge.Kind == DependencyKind.Required ? DependencyKind.LegacyRequired : DependencyKind.LegacyOptional
            }).ToArray()
        };
    }

    public async Task SaveAsync(string path, Topology topology, CancellationToken cancellationToken = default)
    {
        topology.Validate();
        var destination = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".infratwin-{Guid.NewGuid():N}.tmp");
        var ownsTemporaryFile = false;
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                ownsTemporaryFile = true;
                await JsonSerializer.SerializeAsync(output, topology, Options, cancellationToken);
                if (output.Length > MaxBytes)
                    throw new InvalidDataException("This project exceeds the 16 MB file limit.");
                output.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: true);
            ownsTemporaryFile = false;
        }
        finally
        {
            if (ownsTemporaryFile)
                TryDeleteTemporaryFile(temporary);
        }
    }

    private static void TryDeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
