using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using static Studio.Models;

namespace Studio;

public partial class MainWindow
{
    void PickSpawn(object s, RoutedEventArgs e) => SetMode("Spawn");
    void ResetSpawn(object s, RoutedEventArgs e)
    {
        if (map.spawn != null) { Remember(); map = map with { spawn = null }; }
        SetMode("Select"); Render();
    }
    void DrawSpawn()
    {
        var pos = map.spawn;
        SpawnInfo.Text = pos != null ? $"X {pos[0]}   Y {pos[1]}   Z {pos[2]} cm" :
            map.environment.anchor == "Island" ? "Default   •   Island centre" : "Default   •   Game start";
        if (pos == null) return;
        double r = Math.Clamp(span * .012, 42, 145);
        var marker = new Model3DGroup();
        marker.Children.Add(Ring(0,0,3,r,r,4,"#FFC556",32,true));
        marker.Children.Add(Ring(0,0,8,r*.82,r*.82,2,"#163B48",32,true));
        marker.Children.Add(Ring(0,0,10,r*.09,r*.09,r*2.25,"#FFF3DA",12,true));
        marker.Children.Add(Ring(0,0,r*2.25,1,r*.55,r*.55,"#FFAC43",16,true));
        marker.Children.Add(Ring(0,0,r*2.8,r*.55,1,r*.55,"#FFCF63",16,true));
        marker.Freeze();
        View.Children.Add(new ModelVisual3D { Content = marker, Transform = new TranslateTransform3D(pos[0],pos[1],pos[2]) });
    }
    void PlaceSpawn(Point at)
    {
        int[]? point = null;
        VisualTreeHelper.HitTest(View, null, hit =>
        {
            if (hit is not RayMeshGeometry3DHitTestResult ray || ray.VisualHit is not ModelVisual3D visual)
                return HitTestResultBehavior.Continue;
            if (visual == landVisual && map.landscape is { } land && ray.ModelHit is GeometryModel3D tile)
            {
                int i = tiles.IndexOf(tile);
                if (i < 0) return HitTestResultBehavior.Continue;
                var c = land.Center(i);
                point = [(int)c.X,(int)c.Y,(int)c.Z];
            }
            else if (visual == groundVisual || visuals.ContainsKey(visual))
            {
                var p = ray.PointHit;
                point = [(int)Math.Round(p.X), (int)Math.Round(p.Y), (int)Math.Round(p.Z)];
            }
            else return HitTestResultBehavior.Continue;
            return HitTestResultBehavior.Stop;
        }, new PointHitTestParameters(at));
        if (point == null || map.environment.anchor == "Island" && !ExportCatalog.Supported(map, point))
        {
            Status.Text = "Pick a clear landscape tile or the top of a solid floor away from its edge."; return;
        }
        Remember(); selected = -1; map = map with { spawn = point };
        SetMode("Select"); Render();
        Status.Text = "Bean starts at the gold marker. Keep the area clear.";
    }
}
