using Avalonia.Media;
using InfraTwin.Core;

namespace InfraTwin.Desktop;

internal static class Visuals
{
    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));

    public static readonly IBrush Online = Brush("#57DBA8");
    public static readonly IBrush Degraded = Brush("#F3BD70");
    public static readonly IBrush Offline = Brush("#FF8797");
    public static readonly IBrush Info = Brush("#9CBDFF");
    public static readonly IBrush Muted = Brush("#A1B1C6");
    public static readonly IBrush Text = Brush("#E0E8F4");
    public static readonly IBrush Accent = Brush("#70DCCD");

    public static IBrush StatusBrush(OperationalStatus status) => status switch
    {
        OperationalStatus.Degraded => Degraded,
        OperationalStatus.Offline => Offline,
        _ => Online
    };
}
