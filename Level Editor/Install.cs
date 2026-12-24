using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;

namespace Studio;

public partial class MainWindow
{
    void InstallLoader(object sender, RoutedEventArgs args) => Guard(() =>
    {
        string target = string.IsNullOrWhiteSpace(WinPath.Text) ? Detect() ??
            throw new IOException("Choose the game's Binaries/Win64 folder first.") : WinPath.Text;
        WinPath.Text = Path.GetFullPath(target);
        if (Process.GetProcessesByName("LightUpTheTown-Win64-Shipping").Length != 0)
            throw new IOException("Close LUTT before installing the mod.");
        Report.Text = LoaderInstall.Apply(WinPath.Text);
    });
}

internal static class LoaderInstall
{
    const string Mod = "ue4ss/Mods/LuttMaps/";
    internal static readonly string[] Files = [
        "lutt_loader.dll", "lutt-bridge.exe", Mod+"Scripts/runtime.lua", Mod+"Scripts/session.lua",
        Mod+"Scripts/main.lua", Mod+"enabled.txt"
    ];

    static void CheckPath(string path)
    {
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
        {
            try
            {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Install blocked by a link or junction at " + p);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    static byte[] Payload(string file)
    {
        using var stream = typeof(LoaderInstall).Assembly.GetManifestResourceStream("LuttMaps." + Path.GetFileName(file));
        if (stream == null) throw new IOException("This build lacks the bundled loader. Use the full Studio release.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    internal static string Apply(string target)
    {
        target = Path.GetFullPath(target);
        if (!File.Exists(Path.Combine(target, "LightUpTheTown-Win64-Shipping.exe")))
            throw new IOException("Choose the game's Binaries/Win64 folder first.");
        if (!File.Exists(Path.Combine(target, "ue4ss/UE4SS.dll")) ||
            !File.Exists(Path.Combine(target, "ue4ss/Mods/shared/UEHelpers/UEHelpers.lua")))
            throw new IOException("This button installs LuttMaps. A working UE4SS with UEHelpers is required.");
        var manifest = Path.Combine(target, "ue4ss/Mods/mods.txt");
        if (File.Exists(manifest) && File.ReadLines(manifest).Any(line =>
            System.Text.RegularExpressions.Regex.IsMatch(line, @"^\s*LuttMaps\s*:\s*0\b",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            throw new IOException("LuttMaps is explicitly disabled in mods.txt. Enable it before updating.");
        var payload = Files.ToDictionary(f => f, Payload);
        var changed = new List<string>();
        foreach (var (file, bytes) in payload)
        {
            var dest = Path.Combine(target, file);
            CheckPath(dest);
            if (Directory.Exists(dest)) throw new IOException("Expected a file at " + dest);
            if (File.Exists(dest) && File.ReadAllBytes(dest).AsSpan().SequenceEqual(bytes)) continue;
            changed.Add(file);
        }
        if (changed.Count == 0) return "LuttMaps is up to date. Add a map to the library and start LUTT.";
        var backup = Path.Combine(target, "LuttMaps-Backups", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));
        CheckPath(backup);
        bool upgrade = false;
        foreach (var file in changed)
        {
            var dest = Path.Combine(target, file);
            if (!File.Exists(dest)) continue;
            upgrade = true;
            var copy = Path.Combine(backup, file);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(dest, copy);
        }
        var applied = new Stack<string>();
        try
        {
            foreach (var file in changed)
            {
                var dest = Path.Combine(target, file);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                var temp = dest + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, payload[file]);
                    File.Move(temp, dest, File.Exists(Path.Combine(backup, file)));
                    applied.Push(file);
                }
                finally { File.Delete(temp); }
            }
        }
        catch (Exception error)
        {
            var failures = new List<string>();
            foreach (var file in applied)
            {
                var old = Path.Combine(backup, file);
                var dest = Path.Combine(target, file);
                try { if (File.Exists(old)) File.Copy(old, dest, true); else File.Delete(dest); }
                catch (Exception) { failures.Add(file); }
            }
            if (failures.Count > 0) throw new IOException("Restore failed for " + string.Join(", ", failures) + ". Check " + backup, error);
            throw;
        }
        return (upgrade ? "Updated LuttMaps. Previous files are in Win64/LuttMaps-Backups." : "Installed LuttMaps.") +
            " Add a map to the library, then start LUTT.";
    }
}
