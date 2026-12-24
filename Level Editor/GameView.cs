using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Studio;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    struct Area { public int left, top, right, bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Thumbnail
    {
        public uint flags;
        public Area destination, source;
        public byte opacity;
        public int visible, clientOnly;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Dimensions { public int width, height; }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(nint dest, nint src, out nint handle);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(nint handle, ref Thumbnail properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(nint handle);
    [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(nint handle, out Dimensions size);
    nint thumbnail;
    readonly DispatcherTimer gameWatch = new() { Interval = TimeSpan.FromMilliseconds(250) };
    void StopView()
    {
        gameWatch.Stop();
        gameWatch.Tick -= UpdateView;
        if (thumbnail != 0) DwmUnregisterThumbnail(thumbnail);
        thumbnail = 0;
        Live.Visibility = Visibility.Collapsed;
        GameButton.Content = "Game view";
    }
    void UpdateView(object? sender, EventArgs args)
    {
        if (thumbnail == 0) return;
        if (DwmQueryThumbnailSourceSize(thumbnail, out var size) != 0 || size.width <= 0 || size.height <= 0)
        {
            StopView(); Status.Text = "Game window unavailable."; return;
        }
        var pos = Live.TranslatePoint(new Point(), (UIElement)Content);
        var dpi = VisualTreeHelper.GetDpi(this);
        double ratio = Math.Min(Live.ActualWidth / size.width, Live.ActualHeight / size.height);
        double w = ratio * size.width, h = ratio * size.height;
        int x = (int)((pos.X + (Live.ActualWidth - w) / 2) * dpi.DpiScaleX);
        int y = (int)((pos.Y + (Live.ActualHeight - h) / 2) * dpi.DpiScaleY);
        var settings = new Thumbnail
        {
            flags = 1 | 4 | 8 | 16,
            visible = 1,
            opacity = 255,
            clientOnly = 1,
            destination = new Area { left = x, top = y, right = x + (int)(w * dpi.DpiScaleX), bottom = y + (int)(h * dpi.DpiScaleY) }
        };
        if (DwmUpdateThumbnailProperties(thumbnail, ref settings) != 0) StopView();
    }
    void GameView(object sender, RoutedEventArgs args)
    {
        if (thumbnail != 0) { StopView(); Status.Text = "Editing project"; return; }
        var game = Process.GetProcessesByName("LightUpTheTown-Win64-Shipping").FirstOrDefault(p => p.MainWindowHandle != 0);
        if (game == null) { Status.Text = "Start Light Up The Town in a window or borderless mode to use Game view."; return; }
        using (game)
        {
            if (DwmRegisterThumbnail(new WindowInteropHelper(this).Handle, game.MainWindowHandle, out thumbnail) != 0)
            {
                Status.Text = "Cannot mirror the LUTT window."; return;
            }
        }
        GameButton.Content = "Editor view";
        DropPanel.Visibility = Visibility.Collapsed; Live.Visibility = Visibility.Visible;
        gameWatch.Tick += UpdateView; gameWatch.Start();
        Status.Text = "Live game camera  •  Project edits appear after signing, staging and restarting LUTT.";
    }
}
