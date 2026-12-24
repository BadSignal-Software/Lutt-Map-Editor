using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace Studio;

public partial class MainWindow
{
    Unreal? game;
    Dictionary<string, Actor> originals = [];
    int page;
    bool busy;
    static Actor Copy(Actor a) => a with { pos = [.. a.pos], rot = [.. a.rot], scale = [.. a.scale], properties = new(a.properties) };
    static bool Same(Actor a, Actor b) => a.asset == b.asset && a.pos.SequenceEqual(b.pos) && a.rot.SequenceEqual(b.rot) && a.scale.SequenceEqual(b.scale) && a.properties.SequenceEqual(b.properties);
    Project Changes()
    {
        var list = new List<Actor>(); var present = new HashSet<string>();
        foreach (var a in map.actors)
        {
            if (a.target == null) { list.Add(a); continue; }
            present.Add(a.target);
            if (!Same(a, originals[a.target])) list.Add(a);
        }
        foreach (var (name, a) in originals) if (!present.Contains(name)) list.Add(a with { remove = true });
        return map with { actors = list };
    }
    void Error(Exception ex)
    {
        Status.Text = ex.Message;
        if (IsVisible) MessageBox.Show(this, ex.Message, "LUTT Studio");
        else throw new InvalidOperationException("Import failed", ex);
    }
    void Lock(bool value, string label = "")
    {
        busy = value; ProgressText.Text = label; ProgressPanel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        ((UIElement)Content).IsEnabled = !value;
    }
    static string? Detect()
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed))
            foreach (var root in new[] { "SteamLibrary", "Program Files (x86)/Steam", "Steam" })
            {
                var p = Path.Combine(drive.RootDirectory.FullName, root, "steamapps/common/Light Up The Town/LightUpTheTown/Binaries/Win64");
                if (File.Exists(Path.Combine(p, "LightUpTheTown-Win64-Shipping.exe"))) return Path.GetFullPath(p);
            }
        return null;
    }
    async void PickInstall(object s, RoutedEventArgs e)
    {
        if (busy || !Discard()) return;
        var d = new OpenFolderDialog { Title = "Choose Light Up The Town or its game Win64 folder" };
        if (d.ShowDialog() != true) return;
        var path = d.FolderName;
        if (Directory.Exists(Path.Combine(path, "LightUpTheTown"))) path = Path.Combine(path, "LightUpTheTown");
        if (Directory.Exists(Path.Combine(path, "Binaries"))) path = Path.Combine(path, "Binaries/Win64");
        win = Path.GetFullPath(path);
        await Connect();
    }
    async Task Connect()
    {
        Lock(true, "Reading installed levels, meshes and NPCs…");
        try
        {
            if (!Directory.Exists(win)) win = Detect() ?? throw new DirectoryNotFoundException("Choose Locate game to select your LUTT install.");
            WinPath.Text = win;
            var source = await Task.Run(() => new Unreal(win, Read<Entry[]>(Path.Combine(Root, "palette.json"))));
            game?.Dispose(); game = source;
            WinPath.Text = win; entries = source.Library; brush = entries[ExportCatalog.Floor]; refreshing = true;
            Level.ItemsSource = source.Levels;
            Preset.ItemsSource = new[] { "Original", "Twilight", "Mist" }.Concat(source.Lighting.Keys).ToArray();
            refreshing = false;
            LoadPreviews(); page = 0;
            string level = source.Levels.Contains("Suburb02") ? "Suburb02" : source.Levels.First();
            await LoadProject(Base(level), null);
        }
        catch (Exception ex) { Error(ex); }
        finally { Lock(false); }
    }
    Project Base(string level)
    {
        var lighting = game!.Lighting.Keys.FirstOrDefault(k => k.Contains(level + "Evening", StringComparison.OrdinalIgnoreCase)) ?? "Original";
        return new(new(level), new(lighting, "World", level, lighting == "Original" ? null : game.Sky(lighting)), []);
    }
    async void ImportGame(object s, RoutedEventArgs e)
    {
        if (game == null || busy || Level.SelectedItem is not string name || !Discard()) return;
        try { await LoadProject(Base(name), null); } catch (Exception ex) { Error(ex); }
    }
    async Task LoadProject(Project changes, string? file)
    {
        var source = game ?? throw new InvalidOperationException("Select your install first.");
        var env = changes.environment;
        Lock(true, "Loading " + env.level + "…");
        try
        {
            var progress = new Progress<string>(text => ProgressText.Text = text);
            var result = await Task.Run(() =>
            {
                var imported = env.level == "Current" ? null : source.ReadLevel(env.level, (i, n) => ((IProgress<string>)progress).Report($"Reading {env.level}  •  {i:N0} / {n:N0} objects"));
                var baseline = imported?.Actors.ToDictionary(a => a.target!) ?? [];
                var current = baseline.ToDictionary(k => k.Key, k => Copy(k.Value));
                var additions = new List<Actor>();
                foreach (var a in changes.actors)
                {
                    if (a.target != null)
                    {
                        if (!baseline.TryGetValue(a.target, out var old) || old.asset != a.asset) throw new InvalidDataException($"Level changed or target missing: {a.target}");
                        if (a.remove) current.Remove(a.target); else current[a.target] = a;
                    }
                    else additions.Add(a);
                }
                var full = changes with { actors = [.. current.Values, .. additions] };
                var meshes = new Dictionary<string, Model3D>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in full.actors.Select(a => a.asset).Distinct())
                {
                    if (!source.Library.ContainsKey(path) || source.Model(path) is not { } model) throw new InvalidDataException("Missing asset " + path);
                    meshes[path] = model;
                }
                return (baseline, full, meshes, imported);
            });
            originals = result.baseline;
            models.Clear(); foreach (var (key, value) in result.meshes) models[key] = value;
            backdrop = result.imported?.Foliage; terrain = result.imported?.Terrain;
            StopView(); DropPanel.Visibility = Visibility.Collapsed;
            Bind(result.full, file);
            category = "All"; page = 0; Search.Text = "";
            SetMode("Select");
            Readout.Text = $"{source.Textures:N0} textures  •  {source.Instances:N0} foliage instances\n{source.Levels.Count} levels  •  {source.Lighting.Count} lighting scenarios";
            Status.Text = $"{env.level}   /   {originals.Count:N0} editable originals   •   {result.imported?.Missing ?? 0} unsupported   •   Select and press F to focus";
        }
        finally { Lock(false); }
    }
    void Scratch()
    {
        originals.Clear(); backdrop = null; terrain = null;
        brush = entries[ExportCatalog.Floor]; models[brush.asset] = game!.Model(brush.asset)!;
        var floor = new Actor(brush.asset, [0, 0, -50], [0, 0, 0], [20, 20, 1], new(brush.properties));
        Bind(new(new("Untitled"), new("Original", "Island", "Current"), [floor]), null);
        SetMode("Select");
        Readout.Text = "Island places the layout above the host world. Keep a solid floor under the start at (0, 0, 0).";
    }
    void SelectObject(object sender, SelectionChangedEventArgs args)
    {
        if (Outliner.SelectedIndex < 0 || busy || Outliner.SelectedIndex >= map.actors.Count) return;
        selected = Outliner.SelectedIndex;
        SetMode("Select"); ShowInspector(); Render(); FocusActor(this, new());
    }
    void ListObjects(object sender, EventArgs args)
    {
        Outliner.ItemsSource = map.actors.Select((a, i) => $"{entries[a.asset].name}  /  {a.target ?? ("New " + (i + 1))}").ToArray();
    }
    void ToggleScene(object s, RoutedEventArgs e) => Render();
    void FocusActor(object s, RoutedEventArgs e)
    {
        if (selected < 0 || selected >= map.actors.Count) return;
        var a = map.actors[selected]; var b = entries[a.asset].bounds;
        focus = new(a.pos[0], a.pos[1], a.pos[2] + b[2] * a.scale[2] * .3);
        span = Math.Clamp(Enumerable.Range(0, 3).Max(i => Math.Abs(b[i] * a.scale[i])) * 3, 350, 80000); Camera();
    }
    void Duplicate(object s, RoutedEventArgs e)
    {
        if (selected < 0 || map.actors.Count >= 8192) return;
        Remember(); var a = Copy(map.actors[selected]) with { target = null }; a.pos[0] += step;
        map.actors.Add(a); selected = map.actors.Count - 1; Render(); ShowInspector();
    }
    void Prev(object s, RoutedEventArgs e) { page = Math.Max(page - 1, 0); Palette(); }
    void Next(object s, RoutedEventArgs e) { page++; Palette(); }
    void SearchChanged(object s, TextChangedEventArgs e) { page = 0; if (Tiles != null && game != null && !busy) Palette(); }
    void Palette()
    {
        if (game == null) return;
        Filters.Children.Clear(); Tiles.Children.Clear();
        foreach (var c in Categories)
        {
            var b = Btn(c, () => { category = c; page = 0; Palette(); }, category == c);
            b.Padding = new Thickness(1, 6, 1, 6); b.FontSize = 11; Filters.Children.Add(b);
        }
        var pool = entries.Values.Where(i => (category == "All" || category == i.kind || category == "Mesh" && ExportCatalog.Mesh(i.asset))
            && (i.name.Contains(Search.Text, StringComparison.OrdinalIgnoreCase) || i.asset.Contains(Search.Text, StringComparison.OrdinalIgnoreCase)
                || i.kind.Contains(Search.Text, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(i => i.kind == "Houses" ? (i.asset.EndsWith("_C") ? 1 : 0) : i.kind is "Trees" or "Fences" or "Snow" ? 2 : 3).ToArray();
        int pages = Math.Max(1, (pool.Length + 11) / 12); page = Math.Clamp(page, 0, pages - 1); Pages.Text = $"{page + 1} / {pages}";
        foreach (var item in pool.Skip(page * 12).Take(12))
        {
            if (game.Model(item.asset) is not { } mesh) continue;
            models[item.asset] = mesh;
            var panel = new StackPanel();
            panel.Children.Add(Mini(item));
            panel.Children.Add(new TextBlock { Text = item.name, Width = 80, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
            var b = Btn(panel, () => { brush = item; selected = -1; SetMode("Place"); ShowInspector(); Render(); }, brush == item && tool is "Place" or "Chamber");
            b.Width = 96; b.Padding = new Thickness(5, 7, 5, 7); b.ToolTip = $"{item.name}  •  {item.kind}\n{item.asset}\n{string.Join(" × ", item.bounds)} cm";
            Point? origin = null;
            b.PreviewMouseLeftButtonDown += (_, e) => origin = e.GetPosition(b);
            b.PreviewMouseMove += (_, e) =>
            {
                if (origin is { } start && e.LeftButton == MouseButtonState.Pressed && (e.GetPosition(b) - start).Length > 6)
                {
                    origin = null;
                    DragDrop.DoDragDrop(b, new DataObject("LUTT.Asset", item.asset), DragDropEffects.Copy);
                }
            };
            Tiles.Children.Add(b);
        }
        CacheLabel.Text = $"{pool.Length:N0} entries   •   Drag into the level";
    }
}
