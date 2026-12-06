using Avalonia.Media;
using InfraTwin.Core;

namespace InfraTwin.Desktop;

public sealed record CatalogEntry(ComponentType Type, string Name, string Color, string Icon)
{
    private readonly Lazy<Geometry> geometry = new(() => Geometry.Parse(Icon));
    public Geometry Geometry => geometry.Value;
    public IBrush Foreground { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color));
    public IBrush Background { get; } = new SolidColorBrush(Avalonia.Media.Color.Parse(Color), 0.13);
    public string Hint => $"Add {Name}";
    public override string ToString() => Name;
}

public sealed record CatalogGroup(string Name, IReadOnlyList<CatalogEntry> Entries);

public static class ComponentCatalog
{
    public static IReadOnlyList<CatalogGroup> Groups { get; } =
    [
        new("NETWORK", [
            new(ComponentType.Internet, "Internet", "#7BC5FB", "M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 M2,12 H22 M12,2 C5,7 5,17 12,22 C19,17 19,7 12,2"),
            new(ComponentType.Router, "Router", "#7BC5FB", "M3,13 H21 V20 H3 Z M7,17 H8 M11,17 H12 M17,13 V5 M14,8 L17,5 L20,8"),
            new(ComponentType.Firewall, "Firewall", "#F2A780", "M12,2 L20,5 V11 C20,16 17,20 12,22 C7,20 4,16 4,11 V5 Z M8,10 H16 M8,14 H16 M12,7 V10 M10,10 V14 M14,14 V17"),
            new(ComponentType.NetworkSwitch, "Network switch", "#7BC5FB", "M2,6 H22 V18 H2 Z M5,10 H7 V13 H5 Z M11,10 H13 V13 H11 Z M17,10 H19 V13 H17 Z"),
            new(ComponentType.LoadBalancer, "Load balancer", "#75DACA", "M3,12 H9 M9,12 L15,5 H21 M9,12 H21 M9,12 L15,19 H21 M18,2 L21,5 L18,8 M18,9 L21,12 L18,15 M18,16 L21,19 L18,22")
        ]),
        new("COMPUTE", [
            new(ComponentType.WebServer, "Web server", "#A3B8FF", "M3,4 H21 V20 H3 Z M3,8 H21 M6,6 H7 M9,6 H10 M10,11 L7,14 L10,17 M14,11 L17,14 L14,17"),
            new(ComponentType.ApplicationServer, "Application server", "#B3A5FF", "M3,4 H21 V11 H3 Z M3,13 H21 V20 H3 Z M6,7 H8 M6,16 H8 M15,7 H18 M15,16 H18"),
            new(ComponentType.VirtualMachine, "Virtual machine", "#B3A5FF", "M3,6 L12,2 L21,6 V17 L12,22 L3,17 Z M3,6 L12,11 L21,6 M12,11 V22")
        ]),
        new("DATA & SERVICES", [
            new(ComponentType.DatabaseServer, "Database server", "#F1C17A", "M3,6 C3,1 21,1 21,6 C21,11 3,11 3,6 V18 C3,23 21,23 21,18 V6 M3,12 C3,17 21,17 21,12"),
            new(ComponentType.Storage, "Storage", "#F1C17A", "M3,13 L6,5 H18 L21,13 V19 H3 Z M3,13 H21 M6,16 H8 M15,16 H18"),
            new(ComponentType.GenericService, "Generic service", "#75DACA", "M3,5 H21 V19 H3 Z M7,9 L10,12 L7,15 M12,15 H17")
        ])
    ];

    public static IReadOnlyList<CatalogEntry> Entries { get; } = Groups.SelectMany(group => group.Entries).ToArray();

    public static CatalogEntry For(ComponentType type) => Entries.First(entry => entry.Type == type);
}
