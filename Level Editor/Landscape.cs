using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using static Studio.Models;

namespace Studio;

// Cell centres are samples in centimetres. The snow mask preserves the underlying paint.
public record Landscape(int[] origin, int size, int[] heights, string[] paint, bool[] snow)
{
    public const int Side = 25, Mid = Side / 2, Count = Side * Side;
    public static Landscape New(int[] center, int size) =>
        new(center, size, new int[Count], Enumerable.Repeat("Grass", Count).ToArray(), new bool[Count]);
    public static bool Landing(int i) => Math.Abs(i % Side - Mid) <= 1 && Math.Abs(i / Side - Mid) <= 1;
    public void Validate(string anchor)
    {
        if (size is not (200 or 400 or 800) || origin is not { Length: 3 } || origin.Any(n => Math.Abs((long)n) > 1970000)
            || heights is not { Length: Count } || heights.Any(h => h is < -5000 or > 5000)
            || paint is not { Length: Count } || paint.Any(s => s is not ("Dirt" or "Grass" or "Road"))
            || snow is not { Length: Count } || anchor == "Island" && (origin.Any(v => v != 0)
                || Enumerable.Range(0, Count).Any(i => Landing(i) && heights[i] != 0)))
            throw new InvalidDataException("Invalid landscape or obstructed island landing.");
    }
    public int Height(int x, int y) => heights[Math.Clamp(x, 0, Side - 1) + Side * Math.Clamp(y, 0, Side - 1)];
    public Point3D Center(int i) => new(origin[0] + (i % Side - Mid) * size, origin[1] + (i / Side - Mid) * size, origin[2] + heights[i]);

    // Same tangent plane and cube transform as the DLL's plan generator.
    public Transform3D Tile(int i)
    {
        int x = i % Side, y = i / Side;
        double Gradient(int n) => Math.Clamp(n / (2.0 * size), -.65, .65);
        double pitch = Math.Atan(Gradient(Height(x + 1,y) - Height(x - 1,y)));
        double roll = -Math.Atan(Gradient(Height(x,y + 1) - Height(x,y - 1)) * Math.Cos(pitch));
        double cross = Math.Abs(Math.Sin(pitch) * Math.Tan(roll));
        var m = Matrix3D.Identity;
        m.Scale(new(size * (1 + cross) / Math.Cos(pitch), size / Math.Cos(roll), size * .8));
        m.Rotate(new(new Vector3D(1, 0, 0), -roll * 180 / Math.PI));
        m.Rotate(new(new Vector3D(0, 1, 0), -pitch * 180 / Math.PI));
        m.Translate(Center(i) - m.Transform(new Point3D(0, 0, .5)));
        return new MatrixTransform3D(m);
    }
}

public partial class MainWindow
{
    readonly ModelVisual3D landVisual = new(), cursorVisual = new();
    readonly List<GeometryModel3D> tiles = [];
    string operation = "Raise";
    int lastCell = -1, flattenHeight;
    int[]? strokeStart;
    const int N = Landscape.Side;

    void RefreshLandscape()
    {
        var l = map.landscape;
        NewGround.Visibility = l == null ? Visibility.Visible : Visibility.Collapsed;
        EditGround.Visibility = l == null ? Visibility.Collapsed : Visibility.Visible;
        LandInfo.Text = l != null ? $"{N * l.size / 100} m square   •   {l.size / 100} m tiles" :
            map.environment.anchor == "Island" ? "Replace the starter block with walkable ground. The landing stays flat at the centre." :
            "Centre the view where you want new ground. The original level stays underneath.";
        if (l == null || game == null) return;
        SculptTools.Children.Clear(); PaintTools.Children.Clear(); SnowTools.Children.Clear();
        void Option(Panel panel, string name, object? label = null)
        {
            var b = Btn(label ?? name, () => { operation = name; RefreshLandscape(); }, operation == name);
            b.Padding = new Thickness(3, 8, 3, 8); panel.Children.Add(b);
        }
        foreach (var name in new[] { "Raise", "Lower", "Smooth", "Flatten" }) Option(SculptTools, name);
        foreach (var name in new[] { "Grass", "Dirt", "Road" })
        {
            var label = new StackPanel();
            label.Children.Add(new Border { CornerRadius = new CornerRadius(4), Width = 54, Height = 28,
                Background = ((DiffuseMaterial)game.SurfaceMaterial(name)).Brush is ImageBrush image ?
                    new ImageBrush(image.ImageSource) { Stretch = Stretch.UniformToFill } : ((DiffuseMaterial)game.SurfaceMaterial(name)).Brush });
            label.Children.Add(new TextBlock { Text = name, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
            Option(PaintTools, name, label);
        }
        Option(SnowTools, "Add snow"); Option(SnowTools, "Clear snow");
        BrushLabels();
        LandHelp.Text = (operation switch
        {
            "Flatten" => "Drag from a tile to copy its height.",
            "Smooth" => "Drag over ridges to soften the slopes.",
            "Raise" or "Lower" => "Drag to sculpt. Repeat a stroke to build higher hills or deeper valleys.",
            "Add snow" or "Clear snow" => "Clear snow to uncover the original surface.",
            _ => "Drag to paint. Set the radius to 0 for a single tile."
        }) + (map.environment.anchor == "Island" ? "\n\nThe central landing stays flat." : "");
    }
    void BrushLabels()
    {
        if (map.landscape is not { } l) return;
        RadiusText.Text = $"RADIUS    /    {Radius.Value * l.size / 100} m";
        StrengthText.Text = $"HEIGHT PER STROKE    /    {Strength.Value} cm";
        Strength.IsEnabled = operation is "Raise" or "Lower";
    }
    void ExitLandscape(object s, RoutedEventArgs e) { SetMode("Select"); ShowInspector(); }
    void FrameGround(object s, RoutedEventArgs e)
    {
        if (map.landscape is not { } l) return;
        focus = l.Center(Landscape.Count / 2); pitch = 1.04; yaw = -1.35;
        span = N * l.size * Math.Max(1.32, 1.43 * Scene.ActualWidth / Math.Max(1, Scene.ActualHeight)); Camera();
    }
    static bool Starter(Actor a) => a.asset == ExportCatalog.Floor && a.target == null &&
        a.pos.SequenceEqual([0, 0, -50]) && a.rot.All(n => n == 0) && a.scale.SequenceEqual([20d, 20d, 1d]);
    void CreateGround(object s, RoutedEventArgs e)
    {
        if (map.landscape != null) return;
        var center = map.environment.level == "Current" ? new int[3] : Surface(new Point(Scene.ActualWidth / 2, Scene.ActualHeight / 2));
        if (map.environment.level != "Current") center[2] += 5;
        var l = Landscape.New(center, 200 << GroundSize.SelectedIndex);
        Remember(); selected = -1;
        if (map.environment.level == "Current")
        {
            var index = map.actors.FindIndex(Starter);
            if (index >= 0) map.actors.RemoveAt(index);
        }
        map = map with { landscape = l }; FrameGround(s, e); Render(); RefreshLandscape();
    }
    void RemoveGround(object s, RoutedEventArgs e)
    {
        if (map.landscape == null) return;
        Remember(); map = map with { landscape = null, spawn = null };
        if (map.environment.anchor == "Island" && !map.actors.Any(Starter))
        {
            var entry = entries[ExportCatalog.Floor]; models[entry.asset] = game!.Model(entry.asset)!;
            map.actors.Insert(0, new(entry.asset, [0,0,-50], [0,0,0], [20,20,1], new(entry.properties)));
        }
        Frame(); Render(); RefreshLandscape();
    }
    void CoverGround(object s, RoutedEventArgs e) => SetCover(true);
    void ClearGround(object s, RoutedEventArgs e) => SetCover(false);
    void SetCover(bool cover)
    {
        if (map.landscape is not { } l || l.snow.All(v => v == cover)) return;
        Remember(); Array.Fill(l.snow, cover); Render();
    }

    static MeshGeometry3D GroundMesh()
    {
        var mesh = (MeshGeometry3D)Box(0,0,-.5,1,1,1,"#FFFFFF").Geometry;
        for (int face = 0; face < 6; face++)
        {
            mesh.TextureCoordinates.Add(new(0,1)); mesh.TextureCoordinates.Add(new(1,1));
            mesh.TextureCoordinates.Add(new(1,0)); mesh.TextureCoordinates.Add(new(0,0));
        }
        mesh.Freeze(); return mesh;
    }
    static readonly MeshGeometry3D groundMesh = GroundMesh();
    void RefreshTile(Landscape l, int i)
    {
        var tile = tiles[i];
        tile.Transform = l.Tile(i);
        tile.Material = tile.BackMaterial = game!.SurfaceMaterial(l.snow[i] ? "Snow" : l.paint[i]);
    }
    void RenderLandscape()
    {
        tiles.Clear(); landVisual.Content = cursorVisual.Content = null;
        if (map.landscape is not { } l) return;
        var group = new Model3DGroup();
        for (int i = 0; i < Landscape.Count; i++)
        {
            var tile = new GeometryModel3D { Geometry = groundMesh };
            tiles.Add(tile); RefreshTile(l, i); group.Children.Add(tile);
        }
        landVisual.Content = group; View.Children.Add(landVisual); View.Children.Add(cursorVisual);
    }
    void HideCursor() => cursorVisual.Content = null;
    void Sculpt(Point p, bool first)
    {
        if (map.landscape is not { } l) return;
        int hit = -1;
        VisualTreeHelper.HitTest(View, v => v is ModelVisual3D child && child != landVisual ?
            HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue, r =>
        {
            if (r is RayMeshGeometry3DHitTestResult ray && ray.VisualHit == landVisual && ray.ModelHit is GeometryModel3D model)
            {
                hit = tiles.IndexOf(model); return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        if (first) { lastCell = -1; moved = false; }
        if (hit < 0) { HideCursor(); lastCell = -1; return; }
        if (drag == MouseButton.Left && hit != lastCell)
        {
            if (!moved) { Remember(); strokeStart = [.. l.heights]; flattenHeight = l.heights[hit]; moved = true; }
            int from = lastCell < 0 ? hit : lastCell;
            int dx = hit % N - from % N, dy = hit / N - from / N;
            int steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)));
            for (int j = 1; j <= steps; j++)
                Stamp(l, from + (int)Math.Round(dx * j / (double)steps) + N * (int)Math.Round(dy * j / (double)steps), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            lastCell = hit;
        }
        var outline = new Model3DGroup();
        var mat = new EmissiveMaterial(Brush("#5571E4FF"));
        foreach (var (i, _) in Footprint(hit))
        {
            outline.Children.Add(new GeometryModel3D(groundMesh, mat) { Transform = new Transform3DGroup
                { Children = { new ScaleTransform3D(.96,.96,1.015), tiles[i].Transform } } });
        }
        outline.Freeze(); cursorVisual.Content = outline;
    }
    IEnumerable<(int index, double weight)> Footprint(int center)
    {
        int radius = (int)Radius.Value;
        for (int i = 0; i < Landscape.Count; i++)
        {
            int x = i % N - center % N, y = i / N - center / N;
            double d = Math.Sqrt(x*x + y*y);
            if (d <= radius) yield return (i, .5 + .5 * Math.Cos(Math.PI * d / (radius + 1)));
        }
    }
    void Stamp(Landscape l, int center, bool reverse)
    {
        var edits = new Dictionary<int, int>();
        foreach (var (i, weight) in Footprint(center))
        {
            int x = i % N, y = i / N, old = l.heights[i];
            switch (operation)
            {
                case "Grass": case "Dirt": case "Road": l.paint[i] = operation; l.snow[i] = false; break;
                case "Add snow": case "Clear snow": l.snow[i] = (operation == "Add snow") != reverse; break;
                default:
                    if (map.environment.anchor == "Island" && Landscape.Landing(i)) continue;
                    double next = operation switch
                    {
                        "Flatten" => flattenHeight,
                        "Smooth" => (l.Height(x+1,y) + l.Height(x-1,y) + l.Height(x,y+1) + l.Height(x,y-1) + 4 * old) / 8.0,
                        _ => old + ((operation == "Raise") != reverse ? 1 : -1) * Strength.Value * weight
                    };
                    // Crossing neighbouring cells in a drag must not stack the same
                    // increment repeatedly. Use the strongest falloff in this stroke.
                    if (strokeStart != null && operation is "Raise" or "Lower")
                    {
                        double delta = next - old;
                        if (Math.Abs(old - strokeStart[i]) >= Math.Abs(delta)) continue;
                        next = strokeStart[i] + delta;
                    }
                    edits[i] = Math.Clamp((int)Math.Round(next), -5000, 5000);
                    break;
            }
            if (!edits.ContainsKey(i)) RefreshTile(l, i);
        }
        foreach (var (i, value) in edits)
        {
            if (map.spawn is { } start && l.Center(i) == new Point3D(start[0],start[1],start[2]))
                start[2] = l.origin[2] + value;
            l.heights[i] = value;
        }
        foreach (int i in edits.Keys.SelectMany(i => new[] {i,i-1,i+1,i-N,i+N}).Distinct())
            if (i >= 0 && i < Landscape.Count) RefreshTile(l, i);
    }
}
