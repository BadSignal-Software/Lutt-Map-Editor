
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using static Studio.Models;

namespace Studio;

public partial class MainWindow : Window
{
    static readonly string Root = AppContext.BaseDirectory;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    static T Read<T>(string file) => new FileInfo(file).Length <= 16 * 1024 * 1024 ?
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(file), Json) ?? throw new InvalidDataException("Empty document") :
        throw new InvalidDataException("File is larger than 16 MiB.");
    string win = Environment.GetEnvironmentVariable("LUTT_WIN64") ?? "";
    string category = "All", tool = "Select", saved = "";
    string? projectPath;
    byte[]? staged;
    readonly List<string> history = [];

    Dictionary<string, Entry> entries = [];
    Project map = new(new("Winter square"), new("Original", "Player", "Current"), []);
    int selected = -1;
    Entry brush = null!;
    bool refreshing;
    static readonly string[] Modes = ["Select", "Place", "Chamber", "Erase", "Landscape", "Spawn"];
    static readonly string[] Categories = ["All", "Houses", "Trees", "Fences", "Snow", "Roads", "Mesh", "Prop", "Item", "NPC"];
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            var app = new Application();
            if (args.Length >= 3 && args[0] == "--probe")
            {
                using var source = new Unreal(args[1], Read<Entry[]>(Path.Combine(Root, "palette.json")));
                foreach (var level in args.Skip(2))
                {
                    var imported = source.ReadLevel(level);
                    Console.WriteLine($"{level} objects={imported.Actors.Count} ignored={source.Missing} geometry={source.Instances} textures={source.Textures} assets={source.Library.Count} NPCs={imported.Actors.Count(a => source.Library[a.asset].kind == "NPC")} error={source.LastError}");
                }
                foreach (var e in source.Library.Values.Where(e => e.kind == "NPC").ToArray()) Console.WriteLine(e.name + " " + source.Model(e.asset)?.Bounds.SizeZ);
                Console.WriteLine(string.Join(",", source.Sky("Lighting_Suburb02Evening")));
                return 0;
            }
            var window = new MainWindow();
            if (args.Length > 0 && args[0] == "--smoke") return window.Smoke(args);
            app.Run(window);
            return 0;
        }
        catch (Exception e)
        {
            if (args.Length > 0) { Directory.CreateDirectory("target"); Console.Error.WriteLine(e); File.WriteAllText("target/studio-error.txt", e.ToString()); return 1; }
            MessageBox.Show(e.Message, "LUTT Studio"); return 1;
        }
    }
    public MainWindow()
    {
        InitializeComponent();
        WinPath.Text = win;
        Anchor.ItemsSource = new[] { "Player", "World", "Island" };
        Snap.ItemsSource = new[] { "25 cm", "50 cm", "100 cm", "200 cm" }; Snap.SelectedIndex = 2;
        Loaded += async (_, _) => await Connect();
        MapName.TextChanged += (_, _) => { if (!refreshing) map = map with { meta = new(MapName.Text) }; };
        foreach (var box in new[] { Preset, Anchor }) box.SelectionChanged += (_, _) =>
        {
            if (refreshing) return;
            Remember();
            var preset = Preset.TextValue();
            int[]? sky = null;
            try { if (game?.Lighting.ContainsKey(preset) == true) sky = game.Sky(preset); }
            catch (Exception ex) { Status.Text = ex.Message; }
            map = map with { environment = new(preset, Anchor.TextValue(), map.environment.level, sky) };
            LoadBackdrop(); Render();
        };
        Snap.SelectionChanged += (_, _) => Render();
        Scene.MouseDown += Start; Scene.MouseUp += Finish; Scene.MouseMove += MovePointer;
        Scene.MouseWheel += (_, e) => { span = Math.Clamp(span * Math.Pow(.86, e.Delta / 120.0), 200, 150000); if (originals.Count == 0 && map.landscape == null) Render(); else { HideCursor(); Camera(); } };
        Scene.SizeChanged += (_, _) => Camera();
        Radius.ValueChanged += (_, _) => BrushLabels(); Strength.ValueChanged += (_, _) => BrushLabels();
        Scene.MouseLeave += (_, _) => HideCursor();
        Scene.LostMouseCapture += (_, _) => { drag = null; lastCell = -1; strokeStart = null; };
        PreviewKeyDown += Shortcut;
        Closed += (_, _) => { StopView(); game?.Dispose(); };
        Closing += (_, e) => e.Cancel = busy || !Discard();
        PreviewDragOver += (_, e) => { e.Effects = (e.Data.GetDataPresent("LUTT.Asset") || e.Data.GetDataPresent(DataFormats.FileDrop)) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        PreviewDrop += (_, e) => { e.Handled = true; AcceptDrop(e.Data, e.GetPosition(Scene)); };
        saved = Snapshot(); Status.Text = "Connecting to LUTT…";
    }
    void AcceptDrop(IDataObject data, Point? drop = null)
    {
        if (data.GetData("LUTT.Asset") is string asset && entries.TryGetValue(asset, out var entry) &&
            drop is Point point && new Rect(Scene.RenderSize).Contains(point) && !DropPanel.IsVisible && !Live.IsVisible &&
            !busy && models.ContainsKey(asset))
        {
            brush = entry; Add([Surface(point)]); SetMode("Select"); return;
        }
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files) Inspect(files[0]);
    }
    string Snapshot() => JsonSerializer.Serialize(map, Json);
    void Remember()
    {
        history.Add(Snapshot());
        if (history.Count > (map.actors.Count > 500 ? 15 : 80)) history.RemoveAt(0);
    }
    void Undo(object? sender, RoutedEventArgs e)
    {
        if (history.Count == 0 || drag != null) return;
        var prior = history[^1]; history.RemoveAt(history.Count - 1);
        Bind(JsonSerializer.Deserialize<Project>(prior, Json)!, projectPath, true);
    }
    void Bind(Project p, string? file, bool undo = false)
    {

        refreshing = true;
        map = p; projectPath = file; selected = -1;
        MapName.Text = p.meta.name; Preset.SelectedItem = p.environment.preset; Anchor.SelectedItem = p.environment.anchor; Level.SelectedItem = p.environment.level == "Current" ? "Suburb02" : p.environment.level;
        Anchor.IsEnabled = p.environment.level == "Current";
        refreshing = false;
        if (!undo) { saved = Snapshot(); history.Clear(); Frame(); }
        if (!undo && p.actors.Count > 0 && p.environment.level == "Current") selected = 0;
        LoadBackdrop(); Render(); ShowInspector(); RefreshLandscape();
    }
    bool Discard() => Snapshot() == saved || MessageBox.Show(this, "Discard changes to this project?", "Unsaved changes", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    void NewMap(object s, RoutedEventArgs e)
    {
        if (!busy && game != null && Discard()) Scratch();
    }
    async void OpenMap(object s, RoutedEventArgs e)
    {
        if (busy || game == null) return;
        var d = new OpenFileDialog { Filter = "LUTT maps and projects|*.luttproj;*.luttmap" };
        if (d.ShowDialog() != true || !Discard()) return;
        try
        {
            bool compiled = Path.GetExtension(d.FileName).Equals(".luttmap", StringComparison.OrdinalIgnoreCase);
            var changes = compiled ? ExportCatalog.Unpack(ReadMap(d.FileName)) : Read<Project>(d.FileName);
            ExportCatalog.Validate(changes);
            await LoadProject(changes, compiled ? null : d.FileName);
        }
        catch (Exception ex) { Error(ex); }
    }
    void Guard(Action task) { try { task(); } catch (Exception ex) { Status.Text = ex.Message; MessageBox.Show(this, ex.Message, "LUTT Studio"); } }
    void SaveMap(object s, RoutedEventArgs e)
    {
        if (projectPath == null) { SaveAs(s, e); return; }
        Save(projectPath);
    }
    void SaveAs(object s, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "LUTT project|*.luttproj", DefaultExt = ".luttproj" };
        if (dialog.ShowDialog() == true) Save(dialog.FileName);
    }
    void Save(string path) => Guard(() =>
    {
        var changes = Changes(); ExportCatalog.Validate(changes); string data = JsonSerializer.Serialize(changes, Json), temp = path + "." + Guid.NewGuid() + ".tmp";
        try { File.WriteAllText(temp, data); File.Move(temp, path, true); } finally { File.Delete(temp); }
        projectPath = path; saved = Snapshot(); Status.Text = "Project saved  •  " + path;
    });
    void Export(object sender, RoutedEventArgs args)
    {
        var d = new SaveFileDialog { Filter = "LUTT map|*.luttmap", DefaultExt = ".luttmap" };
        if (d.ShowDialog() != true) return;
        Guard(() =>
        {
            ExportCatalog.Atomic(d.FileName, ExportCatalog.Pack(Changes()));
            Status.Text = "Exported locally • " + d.FileName;
            Inspect(d.FileName);
        });
    }
    void Injector(object s, RoutedEventArgs e) { StopView(); DropPanel.Visibility = DropPanel.IsVisible ? Visibility.Collapsed : Visibility.Visible; }
    void BrowseMap(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "LUTT map|*.luttmap" };
        if (d.ShowDialog() == true) Inspect(d.FileName);
    }
    static byte[] ReadMap(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > ExportCatalog.Limit + 48) throw new InvalidDataException("Oversize map");
        var data = new byte[stream.Length]; stream.ReadExactly(data); return data;
    }
    void Inspect(string path)
    {
        StopView(); DropPanel.Visibility = Visibility.Visible; Stage.IsEnabled = false; staged = null;
        try
        {
            var bytes = ReadMap(path); var p = ExportCatalog.Unpack(bytes);
            staged = bytes; Stage.IsEnabled = true;
            Report.Text = $"{p.meta.name}  /  {p.actors.Count + (p.landscape?.heights.Length ?? 0)} changes  /  {p.environment.level}\n{Path.GetFileName(path)}";
        }
        catch (Exception ex) { Report.Text = ex.Message; }
    }
    void StageMap(object sender, RoutedEventArgs args)
    {
        if (staged == null) return;
        try
        {
            string dir = Path.GetFullPath(WinPath.Text);
            if (!Directory.Exists(dir) || !Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)).Equals("Win64", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Choose Binaries/Win64");
            var folder = Directory.CreateDirectory(Path.Combine(dir, "maps"));
            string path = Path.Combine(folder.FullName, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(staged))+".luttmap");
            ExportCatalog.Atomic(path, staged);
            Report.Text = "Added to Custom Levels  •  "+ExportCatalog.Unpack(staged).meta.name;
        }
        catch (Exception ex) { Report.Text = ex.Message; }
    }
    void PickWin(object s, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Choose LUTT Binaries/Win64" };
        if (d.ShowDialog() == true) WinPath.Text = d.FolderName;
    }
    static Button Btn(object label, Action click, bool active = false)
    {
        var b = new Button { Content = label, Padding = new Thickness(8, 7, 8, 7) };
        if (active) { b.Background = Brush("#78E0E8"); b.Foreground = Brush("#102631"); }
        b.Click += (_, _) => click();
        return b;
    }
    void SetMode(string m)
    {
        tool = m; Tools.Children.Clear();
        bool land = m == "Landscape";
        LandPanel.Visibility = land ? Visibility.Visible : Visibility.Collapsed;
        ObjectPanel.Visibility = land ? Visibility.Collapsed : Visibility.Visible;
        Hints.Text = land ? "Drag  Brush     •     Right drag  Orbit     •     Middle drag  Pan     •     Scroll  Zoom" :
            "Shift drag  Height     •     Right drag  Orbit     •     Middle drag  Pan     •     Scroll  Zoom";
        if (land) { selected = -1; Render(); RefreshLandscape(); }
        else { HideCursor(); ShowInspector(); }
        foreach (var mode in Modes) Tools.Children.Add(Btn(mode, () => SetMode(mode), mode == m));
        Palette();
        Status.Text = m switch
        {
            "Landscape" => "Drag to sculpt or paint   •   Shift reverses raise, lower and snow   •   Ctrl+Z undoes a stroke",
            "Spawn" => "Click where Bean should start. Choose clear ground away from walls. Esc cancels.",
            "Place" => "Click to place " + brush.name + ".",
            "Chamber" => "Drag a rectangle to line its perimeter with " + brush.name + ".",
            "Select" => "Click a model to inspect it. Drag to move it.",
            _ => "Click an actor to remove it."
        };
    }
    void Shortcut(object s, KeyEventArgs e)
    {
        if (busy || game == null) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) { SaveMap(s, e); e.Handled = true; return; }
        if (Keyboard.FocusedElement is TextBox || DropPanel.IsVisible || Live.IsVisible) return;
        if (e.Key == Key.F) FocusActor(s, e); if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control) Duplicate(s, e);
        if (e.Key == Key.Delete) Remove(selected);
        if (e.Key == Key.Escape) SetMode("Select");
        if (e.Key == Key.Home) Frame();
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z) Undo(s, e);
    }
}
static class Extensions
{
    public static string TextValue(this ComboBox box) => (string)box.SelectedItem;
}
