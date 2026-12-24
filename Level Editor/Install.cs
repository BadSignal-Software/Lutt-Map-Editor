using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Studio;

public partial class MainWindow
{
    void InstallLoader(object sender, RoutedEventArgs args) => Guard(() =>
    {
        var target = Path.GetFullPath(WinPath.Text);
        if (!File.Exists(Path.Combine(target, "LightUpTheTown-Win64-Shipping.exe"))) throw new IOException("Select the game's Binaries/Win64 folder first.");
        if (!File.Exists(Path.Combine(target, "ue4ss/UE4SS.dll"))) throw new IOException("A working UE4SS installation is required. The installer leaves existing proxy DLLs and disabled mods alone.");
        var bundle = Path.GetFullPath(Path.Combine(Root, "../Loader/Binaries/Win64"));
        if (!File.Exists(Path.Combine(bundle, "lutt_loader.dll")))
        {
            var d = new OpenFolderDialog { Title = "Choose the built loader's Binaries/Win64 directory" };
            if (d.ShowDialog() != true) return;
            bundle = d.FolderName;
        }
        string[] files = ["lutt_loader.dll", "lutt-bridge.exe", "ue4ss/Mods/LuttMaps/Scripts/main.lua", "ue4ss/Mods/LuttMaps/enabled.txt"];
        foreach (string file in files)
        {
            if (!File.Exists(Path.Combine(bundle, file))) throw new IOException("Missing loader file " + file);
            if (File.Exists(Path.Combine(target, file))) throw new IOException("A loader is already installed. Back it up before upgrading.");
        }
        foreach (string file in files)
        {
            string path = Path.Combine(target, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.Copy(Path.Combine(bundle, file), path, false);
        }
        Report.Text = "Installed LuttMaps. Restart the game after staging.";
    });
}
