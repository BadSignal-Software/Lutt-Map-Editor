using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Media.Imaging;

namespace Studio;

public record Entry(string name, string kind, string asset, int[] bounds, SortedDictionary<string, bool> properties, string thumbnail, string mesh);
public record Meta(string name);
public record EnvironmentSpec(string preset, string anchor, string level, int[]? sky = null);
public record Actor(string asset, int[] pos, int[] rot, double[] scale, SortedDictionary<string, bool> properties, string? target = null, bool remove = false);
public record Project(Meta meta, EnvironmentSpec environment, List<Actor> actors,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    Landscape? landscape = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    int[]? spawn = null);

static class Models
{
    public static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    public static Model3DGroup Light()
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(137, 153, 182)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(255, 237, 204), new Vector3D(0.35, 0.5, -1)));
        group.Children.Add(new DirectionalLight(Color.FromRgb(68, 138, 183), new Vector3D(-1, -0.25, -0.2)));
        return group;
    }
    static GeometryModel3D Shape(MeshGeometry3D mesh, string color, bool lit = false)
    {
        var brush = Brush(color);
        var mat = new MaterialGroup();
        mat.Children.Add(new DiffuseMaterial(lit ? Brush("#000000") : brush));
        if (lit) mat.Children.Add(new EmissiveMaterial(brush));
        return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
    }
    static void Face(MeshGeometry3D mesh, params Point3D[] points)
    {
        int start = mesh.Positions.Count;
        foreach (var p in points) mesh.Positions.Add(p);
        for (int i = 1; i < points.Length - 1; i++)
        {
            mesh.TriangleIndices.Add(start); mesh.TriangleIndices.Add(start + i); mesh.TriangleIndices.Add(start + i + 1);
        }
    }
    public static GeometryModel3D Box(double x, double y, double z, double w, double d, double h, string color, bool glow = false)
    {
        var m = new MeshGeometry3D();
        double l = x - w / 2, r = x + w / 2, b = y - d / 2, f = y + d / 2, t = z + h;
        Face(m, new(l, b, z), new(r, b, z), new(r, b, t), new(l, b, t));
        Face(m, new(r, b, z), new(r, f, z), new(r, f, t), new(r, b, t));
        Face(m, new(r, f, z), new(l, f, z), new(l, f, t), new(r, f, t));
        Face(m, new(l, f, z), new(l, b, z), new(l, b, t), new(l, f, t));
        Face(m, new(l, b, t), new(r, b, t), new(r, f, t), new(l, f, t));
        Face(m, new(l, f, z), new(r, f, z), new(r, b, z), new(l, b, z));
        return Shape(m, color, glow);
    }
    public static Model3D Ring(double x, double y, double z, double r, double top, double h, string color, int sides = 12, bool glow = false)
    {
        var m = new MeshGeometry3D();
        Point3D P(int i, double radius, double height)
        {
            var a = 2 * Math.PI * i / sides;
            return new(x + radius * Math.Cos(a), y + radius * Math.Sin(a), z + height);
        }
        for (int i = 0; i < sides; i++)
        {
            Face(m, P(i, r, 0), P(i + 1, r, 0), P(i + 1, top, h), P(i, top, h));
            Face(m, P(i, top, h), P(i + 1, top, h), new(x, y, z + h));
            Face(m, P(i + 1, r, 0), P(i, r, 0), new(x, y, z));
        }
        return Shape(m, color, glow);
    }

}
