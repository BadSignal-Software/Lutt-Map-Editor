using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Versions;
using CUE4Parse.UE4.Assets;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Component.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Meshes;
using AssetRipper.TextureDecoder.Bc;
using AssetRipper.TextureDecoder.Rgb.Formats;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Text.RegularExpressions;
using System.Diagnostics;

namespace Studio;

sealed class Unreal : IDisposable
{
    readonly DefaultFileProvider provider;
    readonly Dictionary<string, Material> mats = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Model3D> geometry = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> skipped = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, Entry> Library = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, string> Lighting = new();
    public readonly List<string> Levels = [];
    public int Textures { get; private set; }
    public int Missing { get; private set; }
    public string LastError = "";
    public int Instances;
    const string content = "LightUpTheTown/Content/";

    public void Dispose() => provider.Dispose();

    public Unreal(string win, IEnumerable<Entry> initial)
    {
        var root = Path.GetFullPath(Path.Combine(win, "../.."));
        string? mappings = Environment.GetEnvironmentVariable("LUTT_USMAP") ??
            Directory.EnumerateFiles(win, "*.usmap", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (mappings == null) throw new FileNotFoundException("Choose your LUTT Win64 folder containing a UE4SS .usmap mapping, or set LUTT_USMAP.");
        provider = new DefaultFileProvider(Path.Combine(root, "Content", "Paks"), SearchOption.TopDirectoryOnly, new VersionContainer(EGame.GAME_UE5_4), StringComparer.OrdinalIgnoreCase);
        provider.MappingsContainer = new FileUsmapTypeMappingsProvider(mappings);
        provider.Initialize(); provider.Mount();
        foreach (var entry in initial) Library[entry.asset] = entry;
        foreach (var name in provider.Files.Keys.Order(StringComparer.Ordinal))
        {
            if (!name.StartsWith(content, StringComparison.OrdinalIgnoreCase)) continue;
            var file = name[content.Length..];
            string stem = Path.GetFileNameWithoutExtension(file);
            if (file.EndsWith(".umap") && file.StartsWith("Levels/LightingScenarios/")) Lighting[stem] = name;
            if (Regex.IsMatch(file, @"^Levels/[a-zA-Z0-9_]+\.umap$")) Levels.Add(stem);
            if (!file.EndsWith(".uasset")) continue;
            var path = "/Game/" + file[..^7] + "." + stem;
            if (file.StartsWith("AI/Character_") && ExportCatalog.Npc(path + "_C")) Register(path + "_C", "NPC", stem[10..]);
            else if (Regex.IsMatch(stem, "^(SM_|SM[0-9]|S_Mesh)", RegexOptions.IgnoreCase) && !stem.Contains("_Foliage") && ExportCatalog.Mesh(path))
                Register(path, "Mesh", Friendly(stem));
            if (Library.TryGetValue(path, out var entry) && entry.kind == "Mesh")
            {
                string kind = stem switch
                {
                    "SM_house_01" or "SM_house_02" or "SM_house_04" or "SM_house_05" => "Houses",
                    _ when stem.Contains("Fence", StringComparison.OrdinalIgnoreCase) => "Fences",
                    _ when Regex.IsMatch(stem, @"^SM_(PineTree|TreeLittle|tree_\d|CurvedTree)", RegexOptions.IgnoreCase) => "Trees",
                    _ when Regex.IsMatch(stem, "^SM_(SnowPile|Pileofsnow)") => "Snow",
                    _ when Regex.IsMatch(stem, "^SM_road_", RegexOptions.IgnoreCase) => "Roads",
                    _ => "Mesh"
                };
                if (kind != "Mesh")
                {
                    string label = Friendly(stem).Replace("building fence", "Picket").Replace("wooden fence", "Wood")
                        .Replace("metal fence", "Metal").Replace("Fence Wooden Gate", "Wood gate")
                        .Replace("PineTree NoSnow", "Pine • bare")
                        .Replace("PineTree", "Snow pine").Replace("SnowPile", "Drift").Replace("house ", "House ");
                    Library[path] = entry with { name = label, kind = kind };
                }
            }
        }
        if (Levels.Count == 0) throw new IOException("No LUTT levels found in " + root);
        Register(ExportCatalog.Floor, "Mesh", "Floor block");
    }
    static string Friendly(string name) => Regex.Replace(name, @"^(SM_|PF_)", "", RegexOptions.IgnoreCase).Replace('_', ' ');
    void Register(string path, string kind, string name)
    {
        Library.TryAdd(path, new(name, kind, path, [100, 100, 100], new() { { "collision", kind != "NPC" }, { "hidden", false } }, "", ""));
    }
    void Note(Exception e) { LastError = e.Message; Debug.WriteLine(e); }
    public Model3D? Model(string path)
    {
        if (geometry.TryGetValue(path, out var known)) return known;
        if (skipped.Contains(path)) return null;
        try
        {
            Model3D? model = path == ExportCatalog.Floor ? Models.Box(0, 0, -50, 100, 100, 100, "#AAC6DF") :
                path.EndsWith("_C") ? Blueprint(path) : Mesh(provider.LoadPackageObject<UStaticMesh>(path));
            if (model != null && !model.Bounds.IsEmpty)
            {
                model.Freeze(); geometry[path] = model;
                var b = model.Bounds;
                if (Library.TryGetValue(path, out var item))
                {
                    int[] dims = [(int)Math.Ceiling(b.SizeX), (int)Math.Ceiling(b.SizeY), (int)Math.Ceiling(b.SizeZ)];
                    Array.Copy(dims, item.bounds, 3);
                }
                return model;
            }
        }
        catch (Exception e) { Note(e); }
        skipped.Add(path); return null;
    }
    Model3D? Blueprint(string path)
    {
        var package = provider.LoadPackage(path.Split('.')[0] + ".uasset");
        var group = new Model3DGroup();
        foreach (var c in package.GetExports().OfType<USceneComponent>())
        {
            try
            {
                var reference = c switch
                {
                    USkeletalMeshComponent sk => sk.GetSkeletalMesh(),
                    UStaticMeshComponent sm => sm.GetStaticMesh(),
                    _ => null
                };
                var obj = reference?.Load();
                if (obj is not (UStaticMesh or USkeletalMesh)) continue;
                var key = obj.GetPathName();
                if (!geometry.TryGetValue(key, out var part))
                {
                    part = Mesh(obj); part.Freeze(); geometry[key] = part;
                }
                group.Children.Add(new Model3DGroup { Transform = Transform(c.GetRelativeTransform()), Children = { part } });
            }
            catch (Exception e) { Note(e); }
        }
        if (group.Children.Count == 0)
        {
            string? fallback = path.Split('.').Last() switch
            {
                "BP_BushLeaves_C" => "/Game/stylized_house/meshes/bushes/SM_bush_01.SM_bush_01",
                "BP_ShakeMailbox_C" => "/Game/Meshes/PF_Mailbox01.PF_Mailbox01",
                "BP_BouncePadBase_C" => "/Game/Blueprints/Environment/BouncePad/Trampoline01.Trampoline01",
                _ => null
            };
            return fallback == null ? null : Model(fallback);
        }
        return group;
    }
    static Transform3D Transform(FTransform t)
    {
        var m = Matrix3D.Identity; var q = t.Rotation; var v = t.Translation; var scale = t.Scale3D;
        m.Scale(new(scale.X, scale.Y, scale.Z)); m.Rotate(new(q.X, q.Y, q.Z, q.W)); m.Translate(new(v.X, v.Y, v.Z));
        return new MatrixTransform3D(m);
    }
    Model3D Mesh(UObject obj)
    {
        var group = new Model3DGroup();
        void Build(uint[] indices, int first, int triangles, FPackageIndex? material, Func<int, (FVector, FMeshUVFloat)> vertex)
        {
            if (triangles < 1 || triangles > 500000 || first < 0 || first + 3L * triangles > indices.Length) return;
            var mesh = new MeshGeometry3D();
            Dictionary<uint, int> lookup = [];
            void Index(int idx)
            {
                var id = indices[idx];
                if (!lookup.TryGetValue(id, out int mapped))
                {
                    mapped = mesh.Positions.Count; lookup[id] = mapped;
                    var (v, uv) = vertex((int)id);
                    mesh.Positions.Add(new(v.X, v.Y, v.Z)); mesh.TextureCoordinates.Add(new(uv.U, uv.V));
                }
                mesh.TriangleIndices.Add(mapped);
            }
            for (int i = first; i < first + triangles * 3; i += 3) { Index(i); Index(i + 2); Index(i + 1); }
            var mat = MaterialFor(material);
            group.Children.Add(new GeometryModel3D(mesh, mat) { BackMaterial = mat });
        }
        if (obj is UStaticMesh sm)
        {
            var lod = (sm.RenderData?.LODs ?? []).Last(l => l?.IndexBuffer?.Buffer?.Length > 0 && l.PositionVertexBuffer?.Verts?.Length > 0);
            foreach (var s in lod.Sections)
            {
                var mat = sm.StaticMaterials?.ElementAtOrDefault(s.MaterialIndex)?.MaterialInterface ?? sm.Materials?.ElementAtOrDefault(s.MaterialIndex);
                Build(lod.IndexBuffer!.Buffer!, s.FirstIndex, s.NumTriangles, mat, i => (lod.PositionVertexBuffer!.Verts[i], lod.VertexBuffer!.UV[i].UV.FirstOrDefault()));
            }
        }
        else if (obj is USkeletalMesh sk)
        {
            var lod = (sk.LODModels ?? []).First(l => l?.Indices?.Buffer?.Length > 0 && l.VertexBufferGPUSkin?.GetVertexCount() > 0);
            var vb = lod.VertexBufferGPUSkin!;
            FSkelMeshVertexBase[] verts = vb.bUseFullPrecisionUVs ? vb.VertsFloat : vb.VertsHalf;
            foreach (var s in lod.Sections)
            {
                var mat = sk.SkeletalMaterials?.ElementAtOrDefault(s.MaterialIndex)?.MaterialInterface;
                Build(lod.Indices!.Buffer!, s.BaseIndex, s.NumTriangles, mat, i => (verts[i].Pos, verts[i].UVs.FirstOrDefault()));
            }
        }
        return group;
    }
    Material MaterialFor(FPackageIndex? index)
    {
        var key = index?.ResolvedObject?.GetPathName() ?? "";
        if (mats.TryGetValue(key, out var found)) return found;
        Brush color = Models.Brush("#9FAFBC");
        try
        {
            if (index?.Load() is UMaterialInterface material)
            {
                var p = new CMaterialParams(); material.GetParams(p);
                if (p.DiffuseColor is { } c) color = Models.Brush("#" + c.Hex[..6]);
                var texture = p.Diffuse?.Load() as UTexture;
                if (texture?.Name.EndsWith("_M") == true)
                {
                    var alt = texture.GetPathName().Replace("_M.", "_ALB.");
                    if (provider.TryLoadPackageObject<UTexture>(alt[..^2] + "_ALB", out var albedo)) texture = albedo;
                }
                if (key.Contains("EyeWhite")) color = Brushes.White;
                if (key.Contains("EyePupil")) color = Brushes.Black;
                if (key.Contains("Beak")) color = Brushes.Goldenrod;
                if (key.Contains("foliage", StringComparison.OrdinalIgnoreCase) && texture?.Name == "BlendFunc_DefBlend") color = Models.Brush("#668E82");
                color = TextureBrush(texture, color);
            }
        }
        catch (Exception e) { Note(e); }
        var mat = new DiffuseMaterial(color); mat.Freeze(); return mats[key] = mat;
    }
    public Material SurfaceMaterial(string surface)
    {
        var (key, tint) = surface switch
        {
            "Dirt" => ("/Game/AdvancedFurShader/Textures/Dirt/dirt_01_diffuse", "#926F52"),
            "Road" => ("/Game/AdvancedFurShader/Textures/Surfaces/asphalt01", "#525865"),
            "Grass" => ("/Game/stylized_house/Textures/landscape_textures/grass/T_grass_BaseColor", "#649153"),
            _ => ("/Game/Materials/snow/T_Snow_B", "#DEF1FA")
        };
        if (mats.TryGetValue(key, out var known)) return known;
        Brush brush = Models.Brush(tint);
        try { brush = TextureBrush(provider.LoadPackageObject<UTexture>(key + "." + key.Split('/').Last()), brush); }
        catch (Exception e) { Note(e); }
        var mat = new DiffuseMaterial(brush); mat.Freeze(); return mats[key] = mat;
    }
    Brush TextureBrush(UTexture? texture, Brush color)
    {
        if (texture != null && !Regex.IsMatch(texture.Name, "BlendFunc|mask|_orm|occlusion|_mra|_rma|_arm|normal|_M$", RegexOptions.IgnoreCase) && texture.GetMipByMaxSize(256) is { } mip &&
           mip.SizeX is > 0 and <= 512 && mip.SizeY is > 0 and <= 512 && mip.BulkData?.Data is { } data)
        {
            int w = mip.SizeX, h = mip.SizeY;
            byte[] bgra = [];
            switch (texture.Format)
            {
                case EPixelFormat.PF_DXT1: Bc1.Decompress<ColorBGRA<byte>, byte>(data, w, h, out bgra); break;
                case EPixelFormat.PF_DXT5: Bc3.Decompress<ColorBGRA<byte>, byte>(data, w, h, out bgra); break;
                case EPixelFormat.PF_BC7: Bc7.Decompress<ColorBGRA<byte>, byte>(data, w, h, out bgra); break;
                case EPixelFormat.PF_B8G8R8A8: bgra = data; break;
            }
            if (bgra.Length == w * h * 4)
            {
                var masked = Regex.IsMatch(texture.Name, "leaf|leaves|bush|pine|branch|tree|card", RegexOptions.IgnoreCase);
                var bitmap = BitmapSource.Create(w, h, 96, 96, masked ? PixelFormats.Bgra32 : PixelFormats.Bgr32, null, bgra, w * 4); bitmap.Freeze();
                color = new ImageBrush(bitmap) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1) };
                Textures++;
            }
        }
        return color;
    }
    readonly Dictionary<string, Model3DGroup> domes = [];
    public Model3DGroup? Dome(EnvironmentSpec env)
    {
        if (env.sky is not { } s || !Lighting.TryGetValue(env.preset, out var file)) return null;
        if (domes.TryGetValue(file, out var cached)) return cached;
        try
        {
            var all = provider.LoadPackage(file).GetExports().ToArray();
            var bp = all.FirstOrDefault(o => o.ExportType == "BP_Sky_Sphere_C");
            if (bp == null) return null;
            var dome = new Model3DGroup();
            var sphere = provider.LoadPackageObject<UStaticMesh>("/Engine/EngineSky/SM_SkySphere.SM_SkySphere");
            var tex = provider.LoadPackageObject<UTexture>("/Engine/EngineSky/T_Sky_Clouds_M.T_Sky_Clouds_M");
            var stars = provider.LoadPackageObject<UTexture>("/Engine/EngineSky/T_Sky_Stars.T_Sky_Stars");
            var cloud = tex.GetMipByMaxSize(512)!; var star = stars.GetMipByMaxSize(512)!;
            var field = cloud.BulkData!.Data!;
            if (tex.Format != EPixelFormat.PF_B8G8R8A8 || stars.Format != EPixelFormat.PF_DXT1) return null;
            Bc1.Decompress<ColorBGRA<byte>, byte>(star.BulkData!.Data!, star.SizeX, star.SizeY, out byte[] points);
            var rgb = new byte[cloud.SizeX * cloud.SizeY * 4];
            double opacity = Math.Clamp(bp.GetOrDefault<float>("Cloud opacity", .6f), 0, 1);
            double brightness = Math.Clamp(bp.GetOrDefault<float>("Stars brightness", 0), 0, 4);
            for (int y = 0; y < cloud.SizeY; y++) for (int x = 0; x < cloud.SizeX; x++)
            {
                int i = (y * cloud.SizeX + x) * 4, j = (y * star.SizeY / cloud.SizeY * star.SizeX + x * star.SizeX / cloud.SizeX) * 4;
                double haze = Math.Pow(Math.Sin(Math.PI * y / cloud.SizeY), 4);
                double fraction = field[i + 2] / 255.0 * opacity;
                for (int channel = 0; channel < 3; channel++)
                {
                    double baseColor = (1 - haze) * s[channel] + haze * s[channel + 3];
                    rgb[i + 2 - channel] = (byte)Math.Clamp(baseColor * (1 - fraction) + s[6 + channel] * fraction + points[j] * brightness, 0, 255);
                }
            }
            var image = BitmapSource.Create(cloud.SizeX, cloud.SizeY, 96, 96, PixelFormats.Bgr32, null, rgb, cloud.SizeX * 4);
            var mat = new MaterialGroup();
            mat.Children.Add(new DiffuseMaterial(Brushes.Black)); mat.Children.Add(new EmissiveMaterial(new ImageBrush(image)));
            var mesh = (Model3DGroup)Mesh(sphere);
            foreach (var part in mesh.Children.OfType<GeometryModel3D>())
            {
                part.Material = mat; part.BackMaterial = mat;
            }
            mesh.Transform = new ScaleTransform3D(100, 100, 100);
            dome.Children.Add(mesh);
            dome.Children.Add(Models.Light());
            foreach (var comp in all.OfType<UStaticMeshComponent>())
            {
                var key = comp.GetStaticMesh()?.ResolvedObject?.GetPathName();
                if (key == null || !key.Contains("/Sky/Clouds/") || Model(key) is not { } part) continue;
                dome.Children.Add(new Model3DGroup { Transform = Transform(comp.GetAbsoluteTransform()), Children = { part } });
            }
            dome.Freeze(); return domes[file] = dome;
        }
        catch (Exception ex) { Note(ex); return null; }
    }
    public int[] Sky(string name)
    {
        var all = provider.LoadPackage(Lighting[name]).GetExports().ToArray();
        var sky = all.FirstOrDefault(o => o.ExportType == "BP_Sky_Sphere_C");
        var fog = all.FirstOrDefault(o => o.ExportType == "ExponentialHeightFogComponent");
        var sun = all.FirstOrDefault(o => o.ExportType == "SkyLightComponent");
        var values = new List<int>();
        void ColorOf(UObject? o, string field, string fallback)
        {
            var hex = o?.GetOrDefault<FLinearColor?>(field)?.Hex ?? fallback;
            values.AddRange(Convert.FromHexString(hex[..6]).Select(n => (int)n));
        }
        ColorOf(sky, "Zenith Color", "2C6299"); ColorOf(sky, "Horizon color", "C7DEE9");
        ColorOf(fog, "FogInscatteringLuminance", "ADC8DE");
        values.Add((int)Math.Clamp((fog?.GetOrDefault<float>("FogDensity") ?? 0) * 10000, 0, 10000));
        values.Add((int)Math.Clamp((sun?.GetOrDefault<float>("Intensity", 1) ?? 1) * 1000, 0, 10000));
        return values.ToArray();
    }
    // Landscape packs unsigned height into R:G, with a duplicated row at subsection seams.
    static GeometryModel3D? Landscape(ULandscapeComponent c)
    {
        var tex = c.GetHeightmap();
        if (tex?.Format != EPixelFormat.PF_B8G8R8A8 || tex.GetFirstMip() is not { } mip || mip.BulkData?.Data is not { } pixels) return null;
        var bias = c.HeightmapScaleBias; int n = c.ComponentSizeQuads, k = c.SubsectionSizeQuads;
        if (n < 1 || n > 512 || k < 1) return null;
        var mesh = new MeshGeometry3D();
        var world = c.GetAbsoluteTransform();
        int Sample(int i) => i + Math.Min(i / k, c.NumSubsections - 1);
        for (int y = 0; y <= n; y++) for (int x = 0; x <= n; x++)
        {
            int u = (int)Math.Round(bias.Z * mip.SizeX) + Sample(x), v = (int)Math.Round(bias.W * mip.SizeY) + Sample(y);
            int offset = (v * mip.SizeX + u) * 4;
            if (offset < 0 || offset + 2 >= pixels.Length) return null;
            float z = ((pixels[offset + 2] << 8) + pixels[offset + 1] - 32768) / 128f;
            var p = world.TransformPosition(new FVector(x, y, z));
            mesh.Positions.Add(new(p.X, p.Y, p.Z));
            if (x == n || y == n) continue;
            int i = y * (n + 1) + x;
            foreach (int j in new[] { i, i + 1, i + n + 1, i + 1, i + n + 2, i + n + 1 }) mesh.TriangleIndices.Add(j);
        }
        var mat = new DiffuseMaterial(Models.Brush("#B1C8DE"));
        return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
    }
    public record Imported(List<Actor> Actors, Model3DGroup Foliage, Model3DGroup Terrain, int Missing);
    public Imported ReadLevel(string level, Action<int, int>? progress = null)
    {
        if (!Levels.Contains(level)) throw new InvalidDataException("Level missing from this build.");
        var all = provider.LoadPackage(content + "Levels/" + level + ".umap").GetExports().ToArray();
        var blueprints = Library.Values.Where(e => e.asset.EndsWith("_C")).ToDictionary(e => e.asset.Split('.').Last());
        List<Actor> actors = []; var foliage = new Model3DGroup(); var terrain = new Model3DGroup();
        Missing = 0; Instances = 0;
        for (int i = 0; i < all.Length; i++)
        {
            var o = all[i];
            if (i % 200 == 0) progress?.Invoke(i, all.Length);
            try
            {
                if (o is ULandscapeComponent land && Landscape(land) is { } ground) { terrain.Children.Add(ground); continue; }
                if (o is UInstancedStaticMeshComponent inst)
                {
                    if (inst.GetStaticMesh()?.ResolvedObject?.GetPathName() is not string mesh || !ExportCatalog.Mesh(mesh)) continue;
                    Register(mesh, "Mesh", Friendly(mesh.Split('.').Last()));
                    if (Model(mesh) is not { } part) continue;
                    foreach (var instance in inst.GetInstances() ?? [])
                    {
                        if (Instances >= 6000) break;
                        foliage.Children.Add(new Model3DGroup { Transform = Transform(instance.TransformData * inst.GetAbsoluteTransform()), Children = { part } });
                        Instances++;
                    }
                    continue;
                }
                bool isStatic = o.ExportType == "StaticMeshActor";
                blueprints.TryGetValue(o.ExportType, out var bp);
                if (!isStatic && bp == null) continue;
                if (o.GetOrDefault<FPackageIndex>("RootComponent")?.Load() is not USceneComponent root) { Missing++; continue; }
                string? path = isStatic ? (root as UStaticMeshComponent)?.GetStaticMesh()?.ResolvedObject?.GetPathName() : bp!.asset;
                if (path == null || (isStatic && !ExportCatalog.Mesh(path)) || !ExportCatalog.Target(o.Name, path)) { Missing++; continue; }
                Register(path, "Mesh", Friendly(path.Split('.').Last()));
                if (Model(path) == null) { Missing++; continue; }
                var t = root.GetAbsoluteTransform(); var v = t.Translation; var r = t.Rotator(); var s = t.Scale3D;
                int I(float x) => (int)Math.Round(x);
                var a = new Actor(path, [I(v.X), I(v.Y), I(v.Z)], [I(r.Pitch), I(r.Yaw), I(r.Roll)],
                    [Math.Round(s.X, 5), Math.Round(s.Y, 5), Math.Round(s.Z, 5)], new(Library[path].properties), o.Name);
                if (a.scale.Any(n => !double.IsFinite(n) || Math.Abs(n) is < 0.00001 or > 2000)) { Missing++; continue; }
                actors.Add(a);
            }
            catch (Exception e) { Missing++; Note(e); }
        }
        foliage.Freeze(); terrain.Freeze();
        return new(actors, foliage, terrain, Missing);
    }
}
