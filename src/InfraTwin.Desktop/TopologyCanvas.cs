using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using InfraTwin.Core;

namespace InfraTwin.Desktop;

public sealed class TopologyCanvas : Control
{
    private static readonly Cursor Crosshair = new(StandardCursorType.Cross);
    private const double CardWidth = 205;
    private const double CardHeight = 74;
    private static readonly IBrush Background = Visuals.Brush("#0C121A");
    private static readonly IBrush GridDot = Visuals.Brush("#293747");
    private static readonly IBrush Card = Visuals.Brush("#141E2A");
    private static readonly IBrush SelectedCard = Visuals.Brush("#192936");
    private static readonly IBrush CardBorder = Visuals.Brush("#344455");
    private static readonly IBrush EdgeBrush = Visuals.Brush("#59738F");
    private static readonly IBrush OptionalBrush = Visuals.Brush("#669994");
    private static readonly IBrush NetworkBrush = Visuals.Brush("#78A9DC");
    private static readonly IBrush GroupBrush = Visuals.Brush("#B39CEE");
    private static readonly IBrush HostBrush = Visuals.Brush("#DBA679");
    private static readonly IBrush ExternalBrush = Visuals.Brush("#DDB66A");
    private static readonly IBrush UpstreamBrush = Visuals.Brush("#83B9FF");
    private static readonly IBrush DownstreamBrush = Visuals.Brush("#76DCBB");
    private static readonly IBrush Dim = Visuals.Brush("#8197B0");
    private static readonly Typeface Regular = new("Inter, Open Sans, Segoe UI, sans-serif");
    private static readonly Typeface Semibold = new("Inter, Open Sans, Segoe UI, sans-serif", weight: FontWeight.SemiBold);
    private static readonly Typeface Mono = new("Cascadia Mono, DejaVu Sans Mono, monospace");

    private WorkspaceViewModel? viewModel;
    private Topology? traceProject;
    private Guid? traceSelection;
    private DependencyTrace? trace;
    private HashSet<(Guid Provider, Guid Consumer)> impact = [];
    private bool mapVisible = true;
    private readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private Point hoverPoint;
    private Rect mapBounds;
    private Rect mapArea;
    private Rect mapWorld;
    private double mapScale;
    private Vector offset = new(40, 40);
    private double zoom = 1;
    private bool fitPending = true;
    private bool autoFit = true;
    private IPointer? activePointer;
    private bool panning;
    private bool clearSelection;
    private bool moved;
    private Guid? dragId;
    private Point pointerOrigin;
    private Vector initialOffset;
    private CanvasPosition initialPosition;
    private CanvasPosition preview;

    public event Action<string>? ZoomChanged;

    public TopologyCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        hover.Tick += (_, _) => ShowRelationshipTip();
        SizeChanged += (_, _) =>
        {
            if (fitPending || autoFit)
                Fit();
        };
    }

    public void Attach(WorkspaceViewModel model)
    {
        if (viewModel is not null)
            viewModel.CanvasChanged -= ModelChanged;
        viewModel = model;
        model.CanvasChanged += ModelChanged;
        ModelChanged();
        Fit();
    }

    public void Detach()
    {
        hover.Stop();
        if (viewModel is not null)
            viewModel.CanvasChanged -= ModelChanged;
        viewModel = null;
    }

    public void Fit()
    {
        if (Bounds.Width < 1 || Bounds.Height < 1 || viewModel is null)
        {
            fitPending = true;
            return;
        }

        fitPending = false;
        autoFit = true;
        if (viewModel.Project.Components.Count == 0)
        {
            zoom = 1;
            offset = new Vector(40, 40);
        }
        else
        {
            var nodes = viewModel.Project.Components;
            var left = nodes.Min(node => node.Position.X);
            var top = nodes.Min(node => node.Position.Y);
            var width = nodes.Max(node => node.Position.X) + CardWidth - left;
            var height = nodes.Max(node => node.Position.Y) + CardHeight - top;
            zoom = Math.Clamp(Math.Min(Math.Max(1, Bounds.Width - 64) / width,
                Math.Max(1, Bounds.Height - 54) / height), 0.000001, 1.12);
            offset = new Vector((Bounds.Width - width * zoom) / 2 - left * zoom,
                (Bounds.Height - height * zoom) / 2 - top * zoom);
        }
        ViewChanged();
    }

    public void ToggleMinimap()
    {
        mapVisible = !mapVisible;
        mapBounds = default;
        InvalidateVisual();
    }

    public void FitSelection()
    {
        if (viewModel is not { } model || model.Selection.Count == 0)
            return;
        var cards = model.Project.Components.Where(node => model.Selection.Contains(node.Id)).Select(CardBounds).ToArray();
        var left = cards.Min(rect => rect.Left);
        var top = cards.Min(rect => rect.Top);
        var width = cards.Max(rect => rect.Right) - left;
        var height = cards.Max(rect => rect.Bottom) - top;
        autoFit = false;
        zoom = Math.Clamp(Math.Min(Math.Max(1, Bounds.Width - 72) / width, Math.Max(1, Bounds.Height - 72) / height), 0.000001, 1.35);
        offset = new Vector((Bounds.Width - width * zoom) / 2 - left * zoom, (Bounds.Height - height * zoom) / 2 - top * zoom);
        ViewChanged();
    }

    public void ZoomBy(double factor) => ZoomAt(new Point(Bounds.Width / 2, Bounds.Height / 2), factor);

    public CanvasPosition Placement()
    {
        var center = World(new Point(Bounds.Width * 0.5, Bounds.Height * 0.5));
        var components = viewModel?.Project.Components ?? [];
        var anchor = new CanvasPosition(Math.Clamp(center.X - CardWidth / 2, -Topology.MaxCoordinate, Topology.MaxCoordinate),
            Math.Clamp(center.Y - CardHeight / 2, -Topology.MaxCoordinate, Topology.MaxCoordinate));
        for (var ring = 0; ring <= 12; ring++)
        {
            for (var y = -ring; y <= ring; y++)
            {
                for (var x = -ring; x <= ring; x++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring)
                        continue;
                    var candidate = new CanvasPosition(anchor.X + x * (CardWidth + 22), anchor.Y + y * (CardHeight + 22));
                    if (Math.Abs(candidate.X) <= Topology.MaxCoordinate && Math.Abs(candidate.Y) <= Topology.MaxCoordinate &&
                        components.All(node => Math.Abs(candidate.X - node.Position.X) >= CardWidth + 8 ||
                                               Math.Abs(candidate.Y - node.Position.Y) >= CardHeight + 8))
                        return candidate;
                }
            }
        }
        return anchor;
    }

    public void RevealSelection()
    {
        if (viewModel?.Selected is not { } node)
            return;
        var rect = CardBounds(node);
        var topLeft = Screen(rect.TopLeft);
        var bottomRight = Screen(rect.BottomRight);
        if (topLeft.X < 10 || topLeft.Y < 10 || bottomRight.X > Bounds.Width - 10 || bottomRight.Y > Bounds.Height - 10)
        {
            autoFit = false;
            offset = new Vector(Bounds.Width / 2 - rect.Center.X * zoom, Bounds.Height / 2 - rect.Center.Y * zoom);
            ViewChanged();
        }
    }

    public override void Render(DrawingContext context)
    {
        var viewport = new Rect(Bounds.Size);
        context.FillRectangle(Background, viewport);
        DrawGrid(context);
        if (viewModel is not { } model)
            return;
        if (model.Project.Components.Count == 0)
        {
            DrawEmpty(context);
            return;
        }

        var visible = new Rect(World(viewport.TopLeft), World(viewport.BottomRight));
        using (context.PushTransform(new Matrix(zoom, 0, 0, zoom, offset.X, offset.Y)))
        {
            var nodes = model.Project.Components.ToDictionary(node => node.Id);
            var groupEdges = model.Project.Groups.SelectMany(group => group.Members.Select(member =>
                new Dependency(group.ConsumerId, member, DependencyKind.Optional))).Distinct();
            foreach (var edge in model.Project.Dependencies)
                DrawVisibleEdge(context, model, edge, nodes, visible, false);
            foreach (var edge in groupEdges)
                DrawVisibleEdge(context, model, edge, nodes, visible, true);

            foreach (var node in InPaintOrder(model).Where(node => CardBounds(node).Intersects(visible)))
            {
                using var opacity = context.PushOpacity(TraceVisible && !model.Selection.Contains(node.Id) &&
                    DirectionOf(node.Id) is null ? .30 : 1);
                DrawNode(context, model, node);
            }
        }

        if (mapVisible)
            DrawMinimap(context, model, visible);
    }

    private void DrawVisibleEdge(DrawingContext context, WorkspaceViewModel model, Dependency edge,
        Dictionary<Guid, Component> nodes, Rect visible, bool group)
    {
        var curve = CurveFor(edge, nodes, group);
        if (!curve.Bounds.Intersects(visible))
            return;
        var isImpact = !edge.IsNetwork && impact.Contains((edge.ProviderId, edge.ConsumerId));
        var direction = edge.IsNetwork ? null : EdgeDirection(edge, model.SelectedId);
        using var opacity = context.PushOpacity(TraceVisible && direction is null && !isImpact && edge != model.SelectedEdge ? .22 : 1);
        DrawEdge(context, model, edge, curve, isImpact, group, direction);
    }

    private bool TraceVisible => viewModel?.ExploreMode != TraceMode.Off && trace is not null;

    private IBrush? DirectionOf(Guid id)
    {
        var mode = viewModel?.ExploreMode;
        if (mode is TraceMode.Upstream or TraceMode.Both && trace?.Upstream.ContainsKey(id) == true)
            return UpstreamBrush;
        if (mode is TraceMode.Downstream or TraceMode.Both && trace?.Downstream.ContainsKey(id) == true)
            return DownstreamBrush;
        return null;
    }

    private IBrush? EdgeDirection(Dependency edge, Guid? root)
    {
        if (!TraceVisible)
            return null;
        var mode = viewModel?.ExploreMode;
        if (mode is TraceMode.Upstream or TraceMode.Both && trace!.Upstream.ContainsKey(edge.ProviderId) &&
            (edge.ConsumerId == root || trace.Upstream.ContainsKey(edge.ConsumerId)))
            return UpstreamBrush;
        if (mode is TraceMode.Downstream or TraceMode.Both && trace!.Downstream.ContainsKey(edge.ConsumerId) &&
            (edge.ProviderId == root || trace.Downstream.ContainsKey(edge.ProviderId)))
            return DownstreamBrush;
        return null;
    }

    private void DrawMinimap(DrawingContext context, WorkspaceViewModel model, Rect viewport)
    {
        var width = Math.Min(145, Bounds.Width * .36);
        if (width < 70 || Bounds.Height < 175)
        {
            mapBounds = default;
            return;
        }
        var height = 82d;
        mapBounds = new Rect(12, Bounds.Height - height - 12, width, height);
        var cards = model.Project.Components.Select(CardBounds).ToArray();
        mapWorld = new Rect(new Point(cards.Min(card => card.Left), cards.Min(card => card.Top)),
            new Point(cards.Max(card => card.Right), cards.Max(card => card.Bottom)));
        mapScale = Math.Min((width - 14) / mapWorld.Width, (height - 20) / mapWorld.Height);
        var mappedSize = new Size(mapWorld.Width * mapScale, mapWorld.Height * mapScale);
        mapArea = new Rect(new Point(mapBounds.Center.X - mappedSize.Width / 2, mapBounds.Top + 7 + (height - 20 - mappedSize.Height) / 2), mappedSize);
        context.DrawRectangle(Background, new Pen(CardBorder, 1), mapBounds, 5, 5);
        using (context.PushClip(mapBounds.Deflate(3)))
        {
            for (var index = 0; index < cards.Length; index++)
            {
                var rect = MapRect(cards[index]);
                context.FillRectangle(Visuals.StatusBrush(model.Result.Components[model.Project.Components[index].Id].Status),
                    new Rect(rect.Position, new Size(Math.Max(1, rect.Width), Math.Max(1, rect.Height))));
            }
            var indicator = MapRect(viewport).Intersect(mapArea.Inflate(2));
            if (indicator.Width > 0 && indicator.Height > 0)
                context.DrawRectangle(null, new Pen(Visuals.Text, 1.1), indicator);
        }
        TextAt(context, "OVERVIEW", new Point(mapBounds.X + 6, mapBounds.Bottom - 12), Dim, 8, Mono);
    }

    private Rect MapRect(Rect world) => new(mapArea.X + (world.X - mapWorld.X) * mapScale,
        mapArea.Y + (world.Y - mapWorld.Y) * mapScale, world.Width * mapScale, world.Height * mapScale);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (viewModel is not { } model || activePointer is not null)
            return;
        var screen = e.GetPosition(this);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (!buttons.IsLeftButtonPressed && !buttons.IsMiddleButtonPressed && !buttons.IsRightButtonPressed)
            return;

        hover.Stop();
        ToolTip.SetTip(this, null);
        Focus();
        if (buttons.IsLeftButtonPressed && mapBounds.Width > 0 && mapBounds.Contains(screen) && !model.IsLinking)
        {
            autoFit = false;
            var target = new Point(mapWorld.X + (screen.X - mapArea.X) / mapScale, mapWorld.Y + (screen.Y - mapArea.Y) / mapScale);
            offset = new Vector(Bounds.Width / 2 - target.X * zoom, Bounds.Height / 2 - target.Y * zoom);
            ViewChanged();
            e.Handled = true;
            return;
        }
        var world = World(screen);
        var hit = (buttons.IsLeftButtonPressed || buttons.IsRightButtonPressed) ? InPaintOrder(model).Reverse().FirstOrDefault(node =>
            CardBounds(node).Contains(world)) : null;

        if (buttons.IsRightButtonPressed)
        {
            if (hit is not null && !model.Selection.Contains(hit.Id))
                model.Select(hit.Id);
            else if (hit is null)
                model.Select(null, HitEdge(model, world));
            return;
        }

        if (model.IsLinking && buttons.IsLeftButtonPressed)
        {
            if (hit is not null)
                model.EndLink(hit.Id);
            e.Handled = true;
            return;
        }

        if (hit is not null)
        {
            if ((e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0)
            {
                model.ToggleSelection(hit.Id);
                e.Handled = true;
                return;
            }
            if (!model.Selection.Contains(hit.Id))
                model.Select(hit.Id);
            if (!model.CanEdit)
            {
                e.Handled = true;
                return;
            }
            dragId = hit.Id;
            preview = initialPosition = hit.Position;
        }
        else if (buttons.IsLeftButtonPressed && HitEdge(model, world) is { } edge)
        {
            model.Select(null, edge);
            e.Handled = true;
            return;
        }
        else
        {
            panning = true;
            clearSelection = buttons.IsLeftButtonPressed;
        }

        activePointer = e.Pointer;
        pointerOrigin = screen;
        initialOffset = offset;
        moved = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer != activePointer)
        {
            if (activePointer is null)
            {
                hoverPoint = e.GetPosition(this);
                hover.Stop();
                hover.Start();
            }
            return;
        }
        var delta = (Vector)(e.GetPosition(this) - pointerOrigin);
        if (!moved && delta.SquaredLength < 9)
            return;

        moved = true;
        if (panning)
        {
            autoFit = false;
            offset = initialOffset + delta;
        }
        else if (dragId is not null)
        {
            preview = new CanvasPosition(
                Math.Clamp(initialPosition.X + delta.X / zoom, -Topology.MaxCoordinate, Topology.MaxCoordinate),
                Math.Clamp(initialPosition.Y + delta.Y / zoom, -Topology.MaxCoordinate, Topology.MaxCoordinate));
        }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        hover.Stop();
        ToolTip.SetTip(this, null);
    }

    private void ShowRelationshipTip()
    {
        hover.Stop();
        if (viewModel is not { } model || model.IsLinking)
            return;
        var world = World(hoverPoint);
        if (mapBounds.Width > 0 && mapBounds.Contains(hoverPoint))
        {
            ToolTip.SetTip(this, "Click to center the workspace here.");
            return;
        }
        if (!model.Project.Components.Any(node => CardBounds(node).Contains(world)) && HitEdge(model, world) is { } edge)
        {
            var from = model.Project.Components.First(node => node.Id == edge.ProviderId).Name;
            var to = model.Project.Components.First(node => node.Id == edge.ConsumerId).Name;
            var arrow = edge.IsNetwork && !edge.OneWay ? "↔" : "→";
            var access = edge.IsNetwork ? $" · {edge.Traffic} traffic" : "";
            ToolTip.SetTip(this, $"{WorkspaceViewModel.RelationshipLabel(edge.Kind)} · {from} {arrow} {to}{access}");
        }
        else
            ToolTip.SetTip(this, null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer != activePointer)
            return;

        if (dragId is Guid id && moved)
        {
            autoFit = false;
            viewModel?.MoveSelection(id, preview);
        }
        else if (clearSelection && !moved)
            viewModel?.Select(null);
        StopGesture();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        StopGesture();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (activePointer is null && e.Delta.Y != 0)
            ZoomAt(e.GetPosition(this), Math.Pow(1.14, e.Delta.Y));
        e.Handled = true;
    }

    private void StopGesture()
    {
        activePointer = null;
        panning = clearSelection = moved = false;
        dragId = null;
        InvalidateVisual();
    }

    private void ModelChanged()
    {
        Cursor = viewModel?.IsLinking == true ? Crosshair : Cursor.Default;
        if (viewModel is { } model)
        {
            if (!ReferenceEquals(traceProject, model.Project) || traceSelection != model.SelectedId ||
                trace is null && model.ExploreMode != TraceMode.Off)
            {
                traceProject = model.Project;
                traceSelection = model.SelectedId;
                trace = model.SelectedId is Guid id && model.ExploreMode != TraceMode.Off
                    ? TopologyTrace.Explore(model.Project, id) : null;
            }
            impact = HighlightedEdges(model);
            if (model.Project.Components.Count == 0)
                mapBounds = default;
        }
        InvalidateVisual();
    }

    private void ZoomAt(Point anchor, double factor)
    {
        if (activePointer is not null)
            return;
        autoFit = false;
        var world = World(anchor);
        zoom = Math.Clamp(zoom * factor, Math.Min(0.08, zoom), 2.75);
        offset = new Vector(anchor.X - world.X * zoom, anchor.Y - world.Y * zoom);
        ViewChanged();
    }

    private void ViewChanged()
    {
        ZoomChanged?.Invoke($"{zoom * 100:0.#}%");
        InvalidateVisual();
    }

    private Point World(Point screen) => new((screen.X - offset.X) / zoom, (screen.Y - offset.Y) / zoom);
    private Point Screen(Point world) => new(world.X * zoom + offset.X, world.Y * zoom + offset.Y);

    private void DrawGrid(DrawingContext context)
    {
        var spacing = 24 * zoom;
        while (spacing < 17)
            spacing *= 2;
        var startX = (offset.X % spacing + spacing) % spacing;
        var startY = (offset.Y % spacing + spacing) % spacing;
        for (var y = startY; y < Bounds.Height; y += spacing)
            for (var x = startX; x < Bounds.Width; x += spacing)
                context.DrawEllipse(GridDot, null, new Point(x, y), 0.8, 0.8);
    }

    private void DrawEmpty(DrawingContext context)
    {
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        TextAt(context, "Build a topology", center + new Vector(0, -24), Visuals.Text, 21, Semibold, centered: true);
        TextAt(context, "Choose a component from the library to get started.",
            center + new Vector(0, 11), Visuals.Muted, 12, Regular, centered: true);
    }

    private Rect CardBounds(Component node)
    {
        var position = node.Position;
        if (dragId is not null && moved && viewModel?.Selection.Contains(node.Id) == true)
        {
            var x = viewModel.SnapToGrid ? WorkspaceViewModel.CanvasGridValue(preview.X) : preview.X;
            var y = viewModel.SnapToGrid ? WorkspaceViewModel.CanvasGridValue(preview.Y) : preview.Y;
            position = new CanvasPosition(position.X + x - initialPosition.X, position.Y + y - initialPosition.Y);
        }
        return new Rect(position.X, position.Y, CardWidth, CardHeight);
    }

    private static IEnumerable<Component> InPaintOrder(WorkspaceViewModel model) => model.Project.Components
        .OrderBy(node => model.Selection.Contains(node.Id));

    private void DrawNode(DrawingContext context, WorkspaceViewModel model, Component node)
    {
        var rect = CardBounds(node);
        var catalog = ComponentCatalog.For(node.Type);
        var result = model.Result.Components[node.Id];
        var status = Visuals.StatusBrush(result.Status);
        var selected = model.Selection.Contains(node.Id) || model.LinkConsumerId == node.Id;
        var border = selected ? Visuals.Accent : result.Status == OperationalStatus.Online ? CardBorder : status;

        context.DrawRectangle(selected ? SelectedCard : Card, new Pen(border, selected ? 2 : 1.2), rect, 8, 8);
        if (zoom < .25)
            return;
        context.DrawRectangle(catalog.Background, null, new Rect(rect.X + 12, rect.Y + 12, 31, 31), 6, 6);
        using (context.PushTransform(new Matrix(.76, 0, 0, .76, rect.X + 18.3, rect.Y + 18.3)))
            context.DrawGeometry(null, new Pen(catalog.Foreground, 1.7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), catalog.Geometry);

        TextAt(context, node.Name, new Point(rect.X + 53, rect.Y + 11), Visuals.Text, 14, Semibold, 143);
        TextAt(context, catalog.Name, new Point(rect.X + 53, rect.Y + 32), Dim, 10.6, Regular, 143);
        context.DrawLine(new Pen(CardBorder, .65), new Point(rect.X + 12, rect.Y + 51), new Point(rect.Right - 12, rect.Y + 51));
        context.DrawEllipse(status, null, new Point(rect.X + 16, rect.Y + 62), 3, 3);
        TextAt(context, result.Status.ToString().ToUpperInvariant(), new Point(rect.X + 24, rect.Y + 55), status, 9.5, Mono);
        if (result.IsDirectFailure)
            TextAt(context, "MANUAL", new Point(rect.Right - 57, rect.Y + 55), status, 9.5, Mono);
        else if (result.IsAffected)
        {
            var label = result.Service == Availability.Unavailable ? "SERVICE DOWN" :
                result.HasConnectivityLoss ? "ACCESS LOSS" : "PARTIAL";
            TextAt(context, label, new Point(rect.Right - 85, rect.Y + 55),
                result.Service == Availability.Unavailable ? Visuals.Offline : Visuals.Degraded, 9.5, Mono);
        }
        else if (TraceVisible && DirectionOf(node.Id) is { } direction)
        {
            var distance = direction == UpstreamBrush ? trace!.Upstream[node.Id] : trace!.Downstream[node.Id];
            TextAt(context, $"{(direction == UpstreamBrush ? "UP" : "DOWN")} {distance}", new Point(rect.Right - 56, rect.Y + 55),
                direction, 9.5, Mono);
        }
    }

    private static void TextAt(DrawingContext context, string text, Point point, IBrush brush,
        double size, Typeface typeface, double width = 0, bool centered = false)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush);
        if (width > 0)
        {
            formatted.MaxTextWidth = width;
            formatted.MaxLineCount = 1;
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }
        if (centered)
            point -= new Vector(formatted.Width / 2, 0);
        context.DrawText(formatted, point);
    }

    private static HashSet<(Guid Provider, Guid Consumer)> HighlightedEdges(WorkspaceViewModel model)
    {
        var edges = new HashSet<(Guid, Guid)>();
        if (model.SelectedId is not Guid selected)
            return edges;

        foreach (var state in model.Result.Components.Values)
        {
            foreach (var path in state.Paths.Where(path => state.ComponentId == selected || path.ComponentIds[0] == selected))
                for (var i = 1; i < path.ComponentIds.Count; i++)
                    edges.Add((path.ComponentIds[i - 1], path.ComponentIds[i]));
        }
        return edges;
    }

    private static void DrawEdge(DrawingContext context, WorkspaceViewModel model, Dependency edge, Curve curve,
        bool isImpact, bool group, IBrush? direction)
    {
        var selected = !group && edge == model.SelectedEdge;
        var provider = model.Result.Components[edge.ProviderId];
        var consumer = model.Result.Components[edge.ConsumerId];
        var normal = group ? GroupBrush : edge.Kind switch
        {
            DependencyKind.Network => provider.Status == OperationalStatus.Offline || consumer.Status == OperationalStatus.Offline
                ? Visuals.Offline : NetworkBrush,
            DependencyKind.Hosting => HostBrush,
            DependencyKind.ExternalService => ExternalBrush,
            _ => edge.IsOptional ? OptionalBrush : EdgeBrush
        };
        var brush = selected ? Visuals.Accent : isImpact ? consumer.Service == Availability.Unavailable ? Visuals.Offline : Visuals.Degraded :
            direction ?? normal;
        var width = selected ? 2.8 : isImpact || direction is not null ? 2.25 : edge.IsNetwork ? 1.7 : 1.35;
        double[]? dash = group ? [1, 3] : edge.Kind switch
        {
            DependencyKind.Network => [8, 2, 1, 2],
            DependencyKind.Hosting => [7, 2],
            DependencyKind.ExternalService => [5, 2, 2, 2],
            _ => edge.IsOptional ? [4, 3] : null
        };
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(curve.Start, false);
            path.CubicBezierTo(curve.First, curve.Second, curve.End);
            path.EndFigure(false);
        }
        context.DrawGeometry(null, new Pen(brush, width, dash is null ? null : new DashStyle(dash, 0)), geometry);
        DrawArrow(context, curve.End, curve.Second, brush, width);
        if (edge.IsNetwork && !edge.OneWay)
            DrawArrow(context, curve.Start, curve.First, brush, width);
    }

    private static void DrawArrow(DrawingContext context, Point endpoint, Point handle, IBrush brush, double width)
    {
        var direction = (Vector)(endpoint - handle);
        direction /= direction.Length;
        var normal = new Vector(-direction.Y, direction.X);
        var tip = endpoint - direction * 2;
        var tail = tip - direction * 7;
        var arrow = new Pen(brush, width, lineCap: PenLineCap.Round);
        context.DrawLine(arrow, tip, tail + normal * 3);
        context.DrawLine(arrow, tip, tail - normal * 3);
    }

    private Curve CurveFor(Dependency edge, Dictionary<Guid, Component> nodes, bool group = false)
    {
        var provider = CardBounds(nodes[edge.ProviderId]);
        var consumer = CardBounds(nodes[edge.ConsumerId]);
        var delta = consumer.Center - provider.Center;
        bool horizontal = Math.Abs(delta.X) >= Math.Abs(delta.Y) * 1.35;
        var direction = horizontal ? new Vector(delta.X >= 0 ? 1 : -1, 0) : new Vector(0, delta.Y >= 0 ? 1 : -1);
        var edgeDist = horizontal ? CardWidth / 2 : CardHeight / 2;
        // A small lane offset keeps opposite-facing dependencies individually selectable.
        var laneOffset = group ? 15 : edge.Kind switch
        {
            DependencyKind.Network => -12,
            DependencyKind.Hosting => 12,
            DependencyKind.ExternalService => 19,
            _ => edge.IsOptional ? 9 : 4
        };
        var lane = new Vector(-direction.Y, direction.X) * laneOffset;
        var start = provider.Center + direction * edgeDist + lane;
        var end = consumer.Center - direction * edgeDist + lane;
        var length = Math.Clamp(((Vector)(end - start)).Length * .48, 18, 115);
        return new Curve(start, start + direction * length, end - direction * length, end);
    }

    private Dependency? HitEdge(WorkspaceViewModel model, Point point)
    {
        var nodes = model.Project.Components.ToDictionary(node => node.Id);
        Dependency? nearest = null;
        var minimum = Math.Pow(8 / zoom, 2);
        foreach (var edge in model.Project.Dependencies)
        {
            var curve = CurveFor(edge, nodes);
            if (!curve.Bounds.Inflate(8 / zoom).Contains(point))
                continue;
            var previous = curve.Start;
            for (var step = 1; step <= 24; step++)
            {
                var current = curve.At(step / 24.0);
                var distance = SegmentDistanceSquared(point, previous, current);
                if (distance < minimum)
                {
                    minimum = distance;
                    nearest = edge;
                }
                previous = current;
            }
        }
        return nearest;
    }

    private static double SegmentDistanceSquared(Point p, Point a, Point b)
    {
        var ab = (Vector)(b - a);
        if (ab.SquaredLength == 0)
            return ((Vector)(p - a)).SquaredLength;
        var ap = p - a;
        var t = Math.Clamp((ap.X * ab.X + ap.Y * ab.Y) / ab.SquaredLength, 0, 1);
        return ((Vector)(p - (a + ab * t))).SquaredLength;
    }

    private readonly record struct Curve(Point Start, Point First, Point Second, Point End)
    {
        public Rect Bounds
        {
            get
            {
                var x = Math.Min(Math.Min(Start.X, End.X), Math.Min(First.X, Second.X));
                var y = Math.Min(Math.Min(Start.Y, End.Y), Math.Min(First.Y, Second.Y));
                var right = Math.Max(Math.Max(Start.X, End.X), Math.Max(First.X, Second.X));
                var bottom = Math.Max(Math.Max(Start.Y, End.Y), Math.Max(First.Y, Second.Y));
                return new Rect(x - 8, y - 8, right - x + 16, bottom - y + 16);
            }
        }

        public Point At(double t)
        {
            var u = 1 - t;
            return Start + (First - Start) * (3 * u * u * t) +
                (Second - Start) * (3 * u * t * t) + (End - Start) * (t * t * t);
        }
    }
}
