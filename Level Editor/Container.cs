using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Studio;

// V2 holds changes relative to an installed map, not the game's vertex or texture data.
static class ExportCatalog
{
    public const string Floor = "/Engine/BasicShapes/Cube.Cube";
    public const int Limit = 8 * 1024 * 1024;
    static readonly JsonSerializerOptions Options = new() { UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow };
    static readonly string[] Bps = JsonSerializer.Deserialize<Entry[]>(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "palette.json")))!.Select(x => x.asset).ToArray();
    public static bool Npc(string path)
    {
        var name = path.Split('.').Last();
        return Regex.IsMatch(name, @"^Character_[A-Za-z0-9_]+_C\z") && path == "/Game/AI/" + name[..^2] + "." + name;
    }
    public static bool Mesh(string path)
    {
        if (path == Floor) return true;
        var parts = path.Split('.');
        return path.Length <= 256 && parts.Length == 2 && path.StartsWith("/Game/", StringComparison.Ordinal)
            && !path.Contains("//") && !path.EndsWith("_C", StringComparison.Ordinal)
            && Regex.IsMatch(parts[0], @"^/[A-Za-z0-9_/-]+\z") && parts[1].Length > 0 && parts[0].Split('/').Last() == parts[1];
    }
    public static bool Target(string name, string path)
    {
        string prefix = Mesh(path) ? "StaticMeshActor_" : path.Split('.').Last() + "_";
        return name.Length <= 128 && name.StartsWith(prefix, StringComparison.Ordinal) && name.Length > prefix.Length && name[prefix.Length..].All(char.IsAsciiDigit);
    }
    static void Require(bool ok, string why) { if (!ok) throw new InvalidDataException(why); }
    public static void Validate(Project p)
    {
        var e = p.environment;
        Require(!string.IsNullOrWhiteSpace(p.meta.name) && p.meta.name.Length <= 96 && !p.meta.name.Any(char.IsControl), "Enter a map name (1–96 characters).");
        Require(e.anchor is "World" or "Player" or "Island" && Regex.IsMatch(e.level, @"^[A-Za-z0-9_]{1,80}\z") && Regex.IsMatch(e.preset, @"^[A-Za-z0-9_]{1,128}\z"), "Invalid environment.");
        Require(e.sky == null || e.sky.Length == 11 && e.sky.Take(9).All(x => x is >= 0 and <= 255) && e.sky.Skip(9).All(x => x is >= 0 and <= 10000), "Invalid sky settings.");
        p.landscape?.Validate(e.anchor);
        if (p.spawn is { } point)
        {
            Require(point.Length == 3 && point.All(n => n is >= -2000000 and <= 2000000), "Invalid Bean spawn.");
            Require(e.anchor != "Island" || Supported(p, point), "Choose a new Bean spawn on solid island ground.");
        }
        Require(p.actors.Count + (p.landscape?.heights.Length ?? 0) <= 8192, "Maximum 8192 changes per map.");
        var seen = new HashSet<string>();
        foreach (var a in p.actors)
        {
            Require(Mesh(a.asset) || Npc(a.asset) || Bps.Contains(a.asset), "Unsupported asset " + a.asset);
            Require(a.target == null ? !a.remove : e.level != "Current" && e.anchor == "World" && Target(a.target, a.asset) && seen.Add(a.target), "Invalid level edit");
            Require(a.pos.Length == 3 && a.pos.All(n => n is >= -2000000 and <= 2000000) && a.rot.Length == 3 && a.rot.All(n => n is >= -360 and <= 360)
                && a.scale.Length == 3 && a.scale.All(n => Math.Abs(n) is >= .00001 and <= 2000), "Invalid transform for " + a.asset);
            Require(a.properties.Count == 2 && a.properties.ContainsKey("hidden") && a.properties.ContainsKey("collision"), "Invalid properties.");
        }
    }
    public static bool Supported(Project p, int[] point)
    {
        if (p.landscape is { } l && Enumerable.Range(0, Landscape.Count).Any(i =>
            l.Center(i) == new System.Windows.Media.Media3D.Point3D(point[0], point[1], point[2]))) return true;
        foreach (var a in p.actors)
        {
            if (a.asset != Floor || a.remove || a.rot is not [0, _, 0] || a.scale.Length != 3 || a.pos.Length != 3 ||
                !a.properties["collision"] || a.properties["hidden"] || Math.Abs(a.pos[2] + 50 * Math.Abs(a.scale[2]) - point[2]) > 1) continue;
            double x = point[0] - (double)a.pos[0], y = point[1] - (double)a.pos[1], yaw = a.rot[1] * Math.PI / 180;
            if (Math.Abs(x * Math.Cos(yaw) + y * Math.Sin(yaw)) + 55 < 50 * Math.Abs(a.scale[0]) &&
                Math.Abs(y * Math.Cos(yaw) - x * Math.Sin(yaw)) + 55 < 50 * Math.Abs(a.scale[1])) return true;
        }
        return false;
    }
    public static byte[] Pack(Project p)
    {
        Validate(p);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(p, Options);
        Require(payload.Length <= Limit, "Map too large");
        byte[] bytes = new byte[16 + payload.Length + 32];
        "LUTTMAP\0"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), payload.Length);
        payload.CopyTo(bytes, 16);
        SHA256.HashData(bytes.AsSpan(0, bytes.Length - 32), bytes.AsSpan(bytes.Length - 32));
        return bytes;
    }
    public static Project Unpack(byte[] b)
    {
        Require(b.Length >= 48 && b.AsSpan(0, 8).SequenceEqual("LUTTMAP\0"u8), "Invalid or truncated LUTTMAP.");
        Require(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(8)) == 2, "Requires v2. Re-export the original .luttproj.");
        Require(b.Length <= Limit + 48 && BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(12)) == b.Length - 48, "Invalid length.");
        Require(SHA256.HashData(b.AsSpan(0, b.Length - 32)).AsSpan().SequenceEqual(b.AsSpan(b.Length - 32)), "Map checksum failed.");
        var p = JsonSerializer.Deserialize<Project>(b.AsSpan(16, b.Length - 48), Options)!; Validate(p); return p;
    }
    public static void Atomic(string path, byte[] bytes)
    {
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, path, true); } finally { File.Delete(temp); }
    }
}
