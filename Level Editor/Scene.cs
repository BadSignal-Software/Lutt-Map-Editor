using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using static Studio.Models;

namespace Studio;

public partial class MainWindow
{
    readonly Dictionary<string, Model3D> models = [];
    readonly Dictionary<ModelVisual3D, int> visuals = [];

    Model3D? backdrop, terrain;
    ModelVisual3D? groundVisual;
    double yaw = -1.03, pitch = .67, span = 2150;
    Point3D focus = new(0, 0, 50);
    Point start, last;
    MouseButton? drag;
    int[] corner = [0, 0];
    int step => new[] { 25, 50, 100, 200 }[Math.Max(0, Snap.SelectedIndex)];
    bool moved;
    void LoadPreviews() => models.Clear();
    Viewport3D Mini(Entry item)
    {
        var v = new Viewport3D { Width = 79, Height = 65, IsHitTestVisible = false };
        var model = models[item.asset];
        var b = model.Bounds;
        double size = Math.Max(b.SizeX, Math.Max(b.SizeZ, b.SizeY));
        var center = new Point3D(b.X + b.SizeX / 2, b.Y + b.SizeY / 2, b.Z + b.SizeZ / 2);
        var offset = item.kind == "Houses" ? new Vector3D(-size * 2, size, size * .6) : new Vector3D(size * 1.6, -size * 3, size * 1.15);
        v.Camera = new OrthographicCamera(center + offset, -offset, new(0, 0, 1), size * 1.5) { FarPlaneDistance = 100000 };
        v.Children.Add(new ModelVisual3D { Content = Light() });
        v.Children.Add(new ModelVisual3D { Content = model });
        return v;
    }
    void LoadBackdrop()
    {
        var env = map.environment;
        var colors = env.preset switch
        {
            "Twilight" => new[] { "#172843", "#51678F", "#FFAB82" },
            "Mist" => new[] { "#517384", "#A8C6D2", "#D2E5EF" },
            _ => new[] { "#12354C", "#437687", "#90C6C5" }
        };
        var sky = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(0, 1) };
        for (int i = 0; i < 3; i++) sky.GradientStops.Add(new GradientStop(Brush(colors[i]).Color, i * .5));
        Scene.Background = sky;
        SkyView.Children.Clear();
        if (game?.Dome(env) is { } dome) SkyView.Children.Add(new ModelVisual3D { Content = dome });
        if (env.sky is { Length: 11 } rgb)
        {
            Scene.Background = new LinearGradientBrush(Color.FromRgb((byte)rgb[0], (byte)rgb[1], (byte)rgb[2]), Color.FromRgb((byte)rgb[3], (byte)rgb[4], (byte)rgb[5]), 90);
        }
    }
    Vector3D Eye => new(Math.Cos(yaw) * Math.Cos(pitch), Math.Sin(yaw) * Math.Cos(pitch), Math.Sin(pitch));
    void Camera()
    {
        var eye = Eye;
        SkyView.Camera = new PerspectiveCamera(new(0, 0, 0), new(-eye.X, -eye.Y, 0.15), new(0, 0, 1), 78) { FarPlaneDistance = 600000 };
        View.Camera = new OrthographicCamera(focus + eye * Math.Max(span * 2, 10000), -eye, new(0, 0, 1), span) { NearPlaneDistance = 1, FarPlaneDistance = 500000 };
    }
    void Home(object s, RoutedEventArgs e) => Frame();
    void Frame()
    {
        yaw = 2.05; pitch = .72;
        if (map.landscape != null && originals.Count == 0) { FrameGround(this, new()); return; }
        if (originals.Count > 0)
        {
            var center = map.actors.FirstOrDefault(a => entries[a.asset].kind == "NPC");
            int Median(int n) => originals.Values.Select(a => a.pos[n]).Order().ElementAt(originals.Count / 2);
            focus = new(center?.pos[0] ?? Median(0), center?.pos[1] ?? Median(1), (center?.pos[2] ?? Median(2)) + 250);
            span = 7200;
        }
        else if (map.actors.Count == 0) { focus = new(0, 0, 70); span = 2200; }
        else
        {
            double Min(int i) => map.actors.Min(a => a.pos[i]);
            double Max(int i) => map.actors.Max(a => a.pos[i]);
            focus = new((Min(0) + Max(0)) / 2, (Min(1) + Max(1)) / 2, (Min(2) + Max(2)) / 2 + 115);
            span = Math.Clamp((Math.Max(Max(0) - Min(0), Max(1) - Min(1)) + 650) * 1.32, 1330, 80000);
        }
        Camera();
    }
    Vector3D Delta(Vector d)
    {
        var right = new Vector3D(-Math.Sin(yaw), Math.Cos(yaw), 0);
        var up = Vector3D.CrossProduct(Eye, right);
        var v = (right * d.X - up * d.Y) * (span / Math.Max(1, Scene.ActualWidth));
        return v - Eye * (v.Z / Eye.Z);
    }
    int[] Ground(Point p)
    {
        var location = focus - Eye * (focus.Z / Eye.Z) + Delta(p - new Point(Scene.ActualWidth / 2, Scene.ActualHeight / 2));
        int Round(double n) => (int)Math.Clamp(Math.Round(n / step) * step, -2000000, 2000000);
        return [Round(location.X), Round(location.Y), 0];
    }
    int[] Surface(Point p)
    {
        int[]? point = null;
        VisualTreeHelper.HitTest(View, null, result =>
        {
            if (result is RayMeshGeometry3DHitTestResult ray && ray.VisualHit is ModelVisual3D visual && (visuals.ContainsKey(visual) || visual == groundVisual || visual == landVisual))
            {
                var v = ray.PointHit;
                point = [(int)Math.Round(v.X / step) * step, (int)Math.Round(v.Y / step) * step, (int)Math.Round(v.Z)];
                return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        return point ?? Ground(p);
    }
    int Hit(Point p)
    {
        int hit = -1;
        VisualTreeHelper.HitTest(View, null, r =>
        {
            if (r.VisualHit is ModelVisual3D visual && visuals.TryGetValue(visual, out int index))
            {
                hit = index; return HitTestResultBehavior.Stop;
            }
            return HitTestResultBehavior.Continue;
        }, new PointHitTestParameters(p));
        return hit;
    }
    void Render()
    {
        View.Children.Clear(); visuals.Clear();
        var lights = Light();
        if (map.environment.sky is { Length: 11 } sky && lights.Children[0] is AmbientLight fill)
        {
            byte n = (byte)Math.Clamp(80 + sky[10] * .08, 70, 195);
            fill.Color = Color.FromRgb(n, n, (byte)Math.Min(255, n + 26));
        }
        View.Children.Add(new ModelVisual3D { Content = lights });
        if (terrain != null) { groundVisual = new ModelVisual3D { Content = terrain }; View.Children.Add(groundVisual); }
        if (backdrop != null && Foliage.IsChecked == true) View.Children.Add(new ModelVisual3D { Content = backdrop });
        RenderLandscape();
        if (originals.Count == 0 && map.landscape == null || drag == MouseButton.Left && tool == "Chamber")
        {
            double spacing = step;
            while (span / spacing > 100) spacing *= 2;
            double radius = Math.Ceiling(span * .46 / spacing) * spacing;
            var x = Math.Round(focus.X / spacing) * spacing;
            var y = Math.Round(focus.Y / spacing) * spacing;
            var baseGroup = new Model3DGroup();
            if (backdrop == null && map.landscape == null) baseGroup.Children.Add(Box(x, y, -35, radius * 2, radius * 2, 32, map.environment.preset switch { "Twilight" => "#34415C", "Mist" => "#63828F", _ => "#334E60" }));
            for (int i = -(int)(radius / spacing); i <= radius / spacing; i++)
            {
                double n = i * spacing;
                string GridColor(double axis) => axis == 0 ? "#56ACB1" : axis % (spacing * 5) == 0 ? "#56748C" : "#415B72";
                baseGroup.Children.Add(Box(x + n, y, -2, spacing * .016, radius * 2, 1, GridColor(x + n), true));
                baseGroup.Children.Add(Box(x, y + n, -2, radius * 2, spacing * .016, 1, GridColor(y + n), true));
            }
            if (drag == MouseButton.Left && tool == "Chamber")
            {
                int[] end = Ground(last);
                baseGroup.Children.Add(Box((corner[0] + end[0]) / 2, (corner[1] + end[1]) / 2, 0,
                    Math.Abs(end[0] - corner[0]) + step, Math.Abs(end[1] - corner[1]) + step, 1, "#607F82"));
            }
            baseGroup.Freeze(); View.Children.Add(new ModelVisual3D { Content = baseGroup });
        }
        for (int i = 0; i < map.actors.Count; i++)
        {
            var a = map.actors[i]; var b = entries[a.asset].bounds;
            var t = new Transform3DGroup();
            t.Children.Add(new ScaleTransform3D(a.scale[0], a.scale[1], a.scale[2]));
            t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new(1, 0, 0), -a.rot[2])));
            t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new(0, 1, 0), -a.rot[0])));
            t.Children.Add(new RotateTransform3D(new AxisAngleRotation3D(new(0, 0, 1), a.rot[1])));
            t.Children.Add(new TranslateTransform3D(a.pos[0], a.pos[1], a.pos[2]));
            var model = new ModelVisual3D { Content = models[a.asset], Transform = t };
            visuals.Add(model, i);
            View.Children.Add(model);
            if (i != selected) continue;
            var r = Math.Max(span * .015, Math.Max(b[0] * Math.Abs(a.scale[0]), b[1] * Math.Abs(a.scale[1])) * .55);
            var disc = new Model3DGroup();
            if (i == selected) disc.Children.Add(Ring(0, 0, 0, r + 12, r + 12, 1, "#FFB368", 24, true));
            disc.Children.Add(Ring(0, 0, 1, r, r, 1, "#263B4F", 24));
            View.Children.Add(new ModelVisual3D { Content = disc, Transform = new TranslateTransform3D(a.pos[0], a.pos[1], a.pos[2]) });
        }
        DrawSpawn();
        Count.Text = $"{map.environment.level}   /   {map.actors.Count} actors{(map.landscape == null ? "" : " + ground")}   /   {map.actors.Count(a => entries[a.asset].kind == "NPC")} NPCs";
        Camera();
    }
    void Start(object s, MouseButtonEventArgs e)
    {
        if (drag != null || busy || game == null) return;
        Keyboard.ClearFocus();
        drag = e.ChangedButton; start = last = e.GetPosition(Scene); moved = false;
        Scene.CaptureMouse();
        if (drag != MouseButton.Left) return;
        if (tool == "Landscape") { Sculpt(start, true); return; }
        if (tool == "Spawn") { PlaceSpawn(start); return; }
        corner = Ground(start);
        int hit = Hit(start);
        if (tool == "Erase") { Remove(hit); return; }
        if (tool == "Select") { selected = hit; if (hit >= 0) corner = [.. map.actors[hit].pos]; ShowInspector(); Render(); }
        if (tool == "Place") Add([Surface(start)]);
    }
    void MovePointer(object s, MouseEventArgs e)
    {
        if (tool == "Landscape" && (drag == null || drag == MouseButton.Left))
        {
            Sculpt(e.GetPosition(Scene), false); return;
        }
        if (drag == null) return;
        var p = e.GetPosition(Scene); var delta = p - last; last = p;
        if (drag == MouseButton.Right)
        {
            yaw -= delta.X / 130; pitch = Math.Clamp(pitch + delta.Y / 150, .15, 1.55); Camera(); return;
        }
        if (drag == MouseButton.Middle)
        {
            focus -= Delta(delta); Camera(); return;
        }
        if (tool == "Chamber") { Render(); return; }
        if (tool != "Select" || selected < 0 || (p - start).Length < 4) return;
        if (!moved) { Remember(); moved = true; }
        var a = map.actors[selected];
        var shift = Delta(p - start);
        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) a.pos[2] = corner[2] - (int)Math.Round((p.Y - start.Y) * span / Scene.ActualWidth / step) * step;
        else { a.pos[0] = corner[0] + (int)Math.Round(shift.X / step) * step; a.pos[1] = corner[1] + (int)Math.Round(shift.Y / step) * step; }
        foreach (var (model, index) in visuals) if (index == selected && model.Transform is Transform3DGroup t && t.Children[^1] is TranslateTransform3D move)
        {
            move.OffsetX = a.pos[0]; move.OffsetY = a.pos[1]; move.OffsetZ = a.pos[2]; break;
        }
    }
    void Finish(object s, MouseButtonEventArgs e)
    {
        if (drag != e.ChangedButton) return;
        if (drag != MouseButton.Left) { drag = null; Scene.ReleaseMouseCapture(); return; }
        drag = null; Scene.ReleaseMouseCapture();
        if (tool == "Landscape") { lastCell = -1; if (map.spawn != null) Render(); return; }
        if (e.ChangedButton == MouseButton.Left && tool == "Chamber")
        {
            var end = Ground(e.GetPosition(Scene));
            int l = Math.Min(end[0], corner[0]), r = Math.Max(end[0], corner[0]), b = Math.Min(end[1], corner[1]), t = Math.Max(end[1], corner[1]);
            var points = new List<int[]>();
            for (int x = l; x <= r && points.Count <= 512; x += step)
            {
                points.Add([x, b, 0]); if (t > b) points.Add([x, t, 0]);
            }
            for (int y = b + step; y < t && points.Count <= 512; y += step)
            {
                points.Add([l, y, 0]); if (r > l) points.Add([r, y, 0]);
            }
            Add(points);
        }
        Render(); ShowInspector();
    }
    void Add(List<int[]> points)
    {
        if (points.Count > 512 || points.Count + map.actors.Count > 8192) { Status.Text = "Limit reached (512 per stroke, 8192 total)."; return; }
        Remember();
        foreach (var pos in points)
        {
            if (brush.kind is "Houses" or "Trees" or "Fences" or "Snow" or "Roads")
            {
                var b = models[brush.asset].Bounds;
                pos[0] -= (int)Math.Round(b.X + b.SizeX / 2);
                pos[1] -= (int)Math.Round(b.Y + b.SizeY / 2);
                pos[2] -= (int)Math.Round(b.Z);
            }
            map.actors.Add(new(brush.asset, pos, [0, 0, 0], [1, 1, 1], new(brush.properties)));
        }
        selected = map.actors.Count - 1; Render(); ShowInspector();
    }
    void Remove(int index)
    {
        if (index < 0 || index >= map.actors.Count) return;
        Remember(); map.actors.RemoveAt(index); selected = -1; Render(); ShowInspector();
    }
    void ShowInspector()
    {
        Inspector.Children.Clear();
        if (selected < 0)
        {
            Heading.Text = "Inspector"; Detail.Text = "Use Select to edit an actor’s transform and properties."; return;
        }
        var a = map.actors[selected]; var entry = entries[a.asset];
        Heading.Text = entry.name; Detail.Text = entry.kind + "   /   " + (a.target ?? "Added") + "   /   " + string.Join(" × ", entry.bounds) + " cm";
        Detail.ToolTip = a.asset;
        void Row(string label, double[] numbers, double min, double max, Action<int, double> apply)
        {
            Inspector.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Label") });
            var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3 };
            for (int j = 0; j < 3; j++)
            {
                int i = j; var field = new TextBox { Text = numbers[i].ToString("0.##"), Padding = new Thickness(4, 6, 4, 6) };
                void Commit()
                {
                    if (double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && double.IsFinite(n) && n >= min && n <= max)
                    {
                        n = Math.Round(n, min == -2000 ? 5 : 0);
                        if (numbers[i] != n && (min != -2000 || n != 0)) { Remember(); numbers[i] = n; apply(i, n); Render(); }
                    }
                    field.Text = numbers[i].ToString("0.##");
                }
                field.LostKeyboardFocus += (_, _) => Commit();
                field.KeyDown += (_, e) => { if (e.Key == Key.Enter) Commit(); };
                row.Children.Add(field);
            }
            Inspector.Children.Add(row);
        }
        Row("POSITION   /   X   Y   Z   (cm)", a.pos.Select(n => (double)n).ToArray(), -2000000, 2000000, (i, n) => a.pos[i] = (int)n);
        Row("ROTATION   /   PITCH   YAW   ROLL", a.rot.Select(n => (double)n).ToArray(), -360, 360, (i, n) => a.rot[i] = (int)n);
        Row("SCALE   /   X   Y   Z", a.scale, -2000, 2000, (i, n) => a.scale[i] = n);
        var flags = new WrapPanel();
        foreach (var (k, v) in a.properties)
        {
            var flag = new CheckBox { Content = k == "hidden" ? "Hidden" : "Collision", IsChecked = v };
            flag.Click += (_, _) => { Remember(); a.properties[k] = flag.IsChecked == true; };
            flags.Children.Add(flag);
        }
        Inspector.Children.Add(flags);
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        actions.Children.Add(Btn("Rotate 90°", () => { Remember(); a.rot[1] = (a.rot[1] + 90) % 360; Render(); ShowInspector(); }));
        actions.Children.Add(Btn("Delete", () => Remove(selected)));
        Inspector.Children.Add(actions);
    }
    int Smoke(string[] args)
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(Dispatcher));
        var size = new Size(1440, 900);
        var grid = (FrameworkElement)Content;
        grid.Measure(size); grid.Arrange(new Rect(size)); grid.UpdateLayout();
        var task = Connect();
        while (!task.IsCompleted) { Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); Thread.Sleep(10); }
        task.GetAwaiter().GetResult();
        if (SkyView.Children.Count == 0) throw new Exception("No sky dome " + game?.LastError);
        if (originals.Count < 100) throw new Exception("No editable level");
        Console.WriteLine($"{map.actors.Count} actors {game!.Instances} instances {game.Textures} textures");
        if (Changes().actors.Count != 0) throw new Exception("Untouched level generated changes");
        selected = map.actors.FindIndex(a => entries[a.asset].kind == "NPC");
        ShowInspector(); Render(); grid.UpdateLayout();
        var image = new RenderTargetBitmap(1440, 900, 96, 96, PixelFormats.Pbgra32);
        image.Render(grid); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(args[1])) png.Save(stream);
        int count = map.actors.Count;
        if (!Enumerable.Range(1, 9).Any(i => Hit(new Point(Scene.ActualWidth * i / 10, Scene.ActualHeight / 2)) >= 0)) throw new Exception("Cannot pick geometry");
        var actor = map.actors.First(a => a.target!.StartsWith("StaticMeshActor_"));
        actor.pos[0] += 100;
        Remove(selected);
        brush = entries.Values.First(e => e.kind == "NPC");
        models[brush.asset] = game.Model(brush.asset)!;
        Add([[300, 350, 3100]]);
        var p = Changes(); if (p.actors.Count != 3 || p.actors.Count(a => a.remove) != 1) throw new Exception("Delta failed");
        string outDir = Path.GetDirectoryName(Path.GetFullPath(args[1]))!;
        var bytes = ExportCatalog.Pack(p);
        string file = Path.Combine(outDir, "test.luttmap");
        File.WriteAllBytes(file, bytes);
        var testFolder = Directory.CreateDirectory(Path.Combine(outDir, "Win64"));
        WinPath.Text = testFolder.FullName; AcceptDrop(new DataObject(DataFormats.FileDrop, new[] { file })); StageMap(this, new());
        if (!File.ReadAllBytes(Path.Combine(testFolder.FullName, "maps", Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))+".luttmap")).SequenceEqual(bytes)) throw new Exception("Stage failed");
        var reload = LoadProject(ExportCatalog.Unpack(bytes), null);
        while (!reload.IsCompleted) { Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background); Thread.Sleep(10); }
        reload.GetAwaiter().GetResult();
        if (!ExportCatalog.Pack(Changes()).SequenceEqual(bytes) || map.actors.Count != count) throw new Exception("Reopen failed");
        Scratch(); File.WriteAllBytes(Path.Combine(outDir, "island.luttmap"), ExportCatalog.Pack(Changes()));
        CheckLandscape(grid, outDir);
        Console.WriteLine("PASS import, selection, move, remove, add, export, stage, reopen and new island"); return 0;
    }
    void CheckLandscape(FrameworkElement grid, string folder)
    {
        foreach (string section in new[] { "Houses", "Trees", "Fences", "Roads", "Snow" })
        {
            var choices = entries.Values.Where(e => e.kind == section).ToArray();
            foreach (var entry in choices)
            {
                if (game!.Model(entry.asset) is not { } model) throw new Exception("Missing " + entry.asset + " " + game.LastError);
                models[entry.asset] = model;
            }
            if (choices.Length == 0) throw new Exception("Empty " + section);
            Console.WriteLine($"{section} {choices.Length}");
        }
        SetMode("Landscape"); CreateGround(this, new()); grid.UpdateLayout();
        if (map.landscape == null || map.actors.Count != 0) throw new Exception("Ground creation failed");
        var center = new Point(Scene.ActualWidth / 2, Scene.ActualHeight / 2);
        Sculpt(center, false);
        if (cursorVisual.Content == null) throw new Exception("Ground picking failed");
        PickSpawn(this,new()); PlaceSpawn(new Point(center.X + 105, center.Y));
        if (map.spawn == null || map.spawn.All(n => n == 0) || !ExportCatalog.Supported(map,map.spawn)) throw new Exception("Spawn picking failed");
        var chosen = ExportCatalog.Unpack(ExportCatalog.Pack(Changes()));
        if (chosen.spawn == null || !chosen.spawn.SequenceEqual(map.spawn)) throw new Exception("Spawn lost");
        int cell = Enumerable.Range(0, Landscape.Count).First(i => map.landscape.Center(i) == new Point3D(map.spawn[0],map.spawn[1],map.spawn[2]));
        operation = "Raise"; Radius.Value = 0; Stamp(map.landscape,cell,false);
        if (map.spawn[2] != 100) throw new Exception("Spawn lost height");
        ResetSpawn(this,new()); Undo(this, new());
        if (map.spawn == null) throw new Exception("Spawn undo failed");
        Undo(this,new()); SetMode("Landscape");
        var house = entries.Values.First(a => a.kind == "Houses" && !a.asset.EndsWith("_C"));
        AcceptDrop(new DataObject("LUTT.Asset", house.asset), center);
        if (map.actors.Count != 1 || map.actors[0].asset != house.asset ||
            Math.Abs(map.actors[0].pos[2] + models[house.asset].Bounds.Z) > 1) throw new Exception("House drop failed");
        Undo(this, new()); SetMode("Landscape");
        drag = MouseButton.Left; operation = "Road"; Radius.Value = 0;
        Sculpt(center, true); drag = null; strokeStart = null;
        if (map.landscape.paint[Landscape.Count / 2] != "Road") throw new Exception("Paint failed");
        SetCover(true); SetCover(false);
        if (map.landscape.snow.Any(v => v) || map.landscape.paint[Landscape.Count / 2] != "Road") throw new Exception("Snow failed");
        Undo(this, new()); var l = map.landscape!;
        if (!l.snow.All(v => v)) throw new Exception("Landscape undo failed");
        operation = "Raise"; Radius.Value = 5;
        for (int j = 0; j < 8; j++) Stamp(l, 4 * N + 18, false);
        Stamp(l, Landscape.Count / 2, false);
        if (l.heights.Max() != 800 || l.heights[Landscape.Count / 2] != 0) throw new Exception("Height or landing failed");
        Radius.Value = 0; operation = "Lower"; Stamp(l, 3, false);
        if (l.heights[3] != -100) throw new Exception("Lower failed");
        operation = "Smooth"; Stamp(l, 3, false);
        if (l.heights[3] <= -100 || l.heights[3] >= 0) throw new Exception("Smooth failed");
        operation = "Flatten"; flattenHeight = 0; Stamp(l, 3, false);
        if (l.heights[3] != 0) throw new Exception("Flatten failed");
        operation = "Road"; Radius.Value = 0;
        for (int j = 0; j < N; j++) Stamp(l, j * N + 12, false);
        operation = "Dirt"; Radius.Value = 2; Stamp(l, 14 * N + 16, false);
        operation = "Grass"; Stamp(l, 14 * N + 8, false);
        foreach (string type in new[] { "Houses", "Fences", "Trees", "Snow" })
        {
            brush = entries.Values.First(a => a.kind == type && !a.asset.EndsWith("_C"));
            Add([[type == "Houses" ? -1870 : 1600, type switch { "Fences" => 1400, "Snow" => 1800, _ => 800 }, 0]]);
        }
        var bytes = ExportCatalog.Pack(Changes());
        if (!ExportCatalog.Pack(ExportCatalog.Unpack(bytes)).SequenceEqual(bytes)) throw new Exception("Landscape round trip failed");
        File.WriteAllBytes(Path.Combine(folder, "land.luttmap"), bytes);
        if (new[] { "Grass", "Road", "Snow", "Dirt" }.Any(k => ((DiffuseMaterial)game!.SurfaceMaterial(k)).Brush is not ImageBrush)) throw new Exception("Missing ground textures " + game!.LastError);
        category = "Houses"; operation = "Raise"; SetMode("Landscape");
        yaw = 2.1; pitch = .63; span = 8000; Camera(); grid.UpdateLayout();
        var image = new RenderTargetBitmap(1440, 900, 96, 96, PixelFormats.Pbgra32);
        image.Render(grid); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
        using (var f = File.Create(Path.Combine(folder,"land.png"))) png.Save(f);
        Console.WriteLine("PASS assets, picking, sculpt, paint, snow, undo, island landing and landscape export");
    }
}
