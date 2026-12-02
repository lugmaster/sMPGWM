using System;
using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidCatalogueLoader
{
    public const int MaximumAppearances = 4096;
    public const int MaximumInstances = 256;
    public const int MaximumImageSide = 8192;
    public const int MaximumImagePixels = 16777216;

    public static IReadOnlyList<CatalogueSource> FamilySources { get; } = Array.AsReadOnly(new[]
    {
        new CatalogueSource("asteroid_families.yml", "asteroid_families.schema.yml", "archetypes",
            IdentityField: "archetype_id", DefaultDirectory: "world/asteroids/", UserDirectory: "asteroids/")
    });
    public static CatalogueSource FieldSource { get; } = new("asteroid_field.yml", "asteroid_field.schema.yml",
        "fields", IdentityField: "id", DefaultDirectory: "world/asteroids/", UserDirectory: "asteroids/");

    // The reader applies the JSON schema before returning each document.
    public static AsteroidCatalogue Load(Func<CatalogueSource, JObject> read, Func<string, Vector2I> imageSize) =>
        Load(read, imageSize, FamilySources);

    internal static AsteroidCatalogue Load(Func<CatalogueSource, JObject> read, Func<string, Vector2I> imageSize,
        IReadOnlyList<CatalogueSource> familySources)
    {
        var types = AsteroidTypeLoader.Load(read);
        var pending = new List<AsteroidAppearanceDefinition>();
        var atlases = new HashSet<string>(StringComparer.Ordinal);
        var occupied = new Dictionary<(string Path, int X, int Y), string>();
        foreach (var source in familySources)
            CatalogueParser.WithSource(source, () =>
            {
                ReadAtlas(read(source), types, imageSize, atlases, occupied, pending);
                return true;
            });
        if (pending.Count == 0) throw new ArgumentException("Required asteroid family catalogues are empty.");
        pending.Sort(CompareAppearances);
        var appearances = new AsteroidAppearanceDefinition[pending.Count];
        var families = new List<AsteroidFamilyDefinition>();
        var lookup = new Dictionary<(string Atlas, string Archetype, string Type), int>();
        for (var i = 0; i < pending.Count;)
        {
            var first = pending[i];
            var start = i;
            while (i < pending.Count && SameFamily(first, pending[i]))
            {
                var entry = pending[i];
                var cells = new Vector2I[entry.FootprintCells.Count];
                for (var c = 0; c < cells.Length; c++) cells[c] = entry.FootprintCells[c];
                appearances[i] = new AsteroidAppearanceDefinition(i, entry.AtlasId, entry.ArchetypeId, entry.TypeId,
                    entry.AppearanceIndex, entry.ImagePath, entry.Rect, cells, entry.PackingRotationDegrees);
                i++;
            }
            var indices = new int[i - start];
            for (var j = 0; j < indices.Length; j++) indices[j] = start + j;
            lookup.Add((first.AtlasId, first.ArchetypeId, first.TypeId), families.Count);
            families.Add(new AsteroidFamilyDefinition(families.Count, first.AtlasId, first.ArchetypeId, first.TypeId, indices));
        }
        var fields = CatalogueParser.WithSource(FieldSource, () => ReadFields(read(FieldSource), lookup));
        return new AsteroidCatalogue(types, appearances, families.ToArray(), fields);
    }

    private static void ReadAtlas(JObject document, DefinitionSet<AsteroidTypeDefinition> types,
        Func<string, Vector2I> imageSize, HashSet<string> atlases,
        Dictionary<(string Path, int X, int Y), string> occupied, List<AsteroidAppearanceDefinition> result)
    {
        Header(document, "smpgwm_asteroid_atlas");
        var atlas = Id(document, "atlas_id");
        if (!atlases.Add(atlas)) throw new ArgumentException($"Duplicate atlas '{atlas}'.");
        if (Integer(document, "cell_size") != 64) throw new ArgumentException($"{atlas}: cell_size must be 64.");
        var images = new Dictionary<string, (string Path, Vector2I Size)>(StringComparer.Ordinal);
        foreach (var image in Rows(document, "images"))
        {
            var id = Id(image, "id");
            var path = (string?)image["path"];
            if (path == null || !path.StartsWith("res://", StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal))
                throw new ArgumentException($"{atlas}/{id}: expected a PNG resource path.");
            var size = imageSize(path);
            if (size.X <= 0 || size.Y <= 0 || size.X > MaximumImageSide || size.Y > MaximumImageSide ||
                (long)size.X * size.Y > MaximumImagePixels)
                throw new ArgumentException($"{atlas}/{id}: missing image or image exceeds admission limits: {path} ({size}).");
            if (!images.TryAdd(id, (path, size))) throw new ArgumentException($"{atlas}: duplicate image '{id}'.");
        }
        var archetypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var archetype in Rows(document, "archetypes"))
        {
            var archetypeId = Id(archetype, "archetype_id");
            if (!archetypes.Add(archetypeId)) throw new ArgumentException($"{atlas}: duplicate archetype '{archetypeId}'.");
            var familyIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var family in Rows(archetype, "families"))
            {
                var type = Id(family, "type_id");
                var identity = $"{atlas}/{archetypeId}/{type}";
                if (!familyIds.Add(type)) throw new ArgumentException($"{identity}: duplicate family.");
                if (!types.TryGetById(type, out _)) throw new ArgumentException($"{identity}: unknown shared type.");
                var memberIds = new HashSet<int>();
                foreach (var member in Rows(family, "appearances"))
                {
                    var index = Integer(member, "appearance_index");
                    var memberIdentity = $"{identity}/{index}";
                    try
                    {
                        if (index < 1 || !memberIds.Add(index)) throw new ArgumentException("Invalid or duplicate appearance_index.");
                        if (!images.TryGetValue(Id(member, "image"), out var image)) throw new ArgumentException("Unknown image reference.");
                        if (result.Count >= MaximumAppearances) throw new ArgumentException($"More than {MaximumAppearances} appearances.");
                        var appearance = Appearance(member, atlas, archetypeId, type, index, image.Path, image.Size);
                        for (var c = 0; c < appearance.FootprintCells.Count; c++)
                        {
                            var packed = appearance.PackedCell(c) + appearance.Rect.Position / 64;
                            var key = (image.Path, packed.X, packed.Y);
                            if (!occupied.TryAdd(key, memberIdentity))
                                throw new ArgumentException($"Packed cell ({packed.X},{packed.Y}) is already owned by '{occupied[key]}'.");
                        }
                        result.Add(appearance);
                    }
                    catch (ArgumentException error) { throw new ArgumentException($"{memberIdentity}: {error.Message}", error); }
                }
            }
            if (!familyIds.Contains("plain") || familyIds.Count < 2)
                throw new ArgumentException($"{atlas}/{archetypeId}: requires plain and a resource family.");
        }
    }

    private static AsteroidAppearanceDefinition Appearance(JToken row, string atlas, string archetype, string type,
        int index, string path, Vector2I imageSize)
    {
        var rotation = Integer(row, "packing_rotation_degrees");
        if (rotation is not (0 or 90 or 180 or 270)) throw new ArgumentException("Invalid packing_rotation_degrees.");
        var rectValues = Tuple(row["rect"], 4, "rect");
        var rect = new Rect2I(rectValues[0], rectValues[1], rectValues[2], rectValues[3]);
        if (rect.Position.X < 0 || rect.Position.Y < 0 || rect.Position.X % 64 != 0 || rect.Position.Y % 64 != 0 ||
            rect.Size.X is not (64 or 128) || rect.Size.Y is not (64 or 128) ||
            (long)rect.Position.X + rect.Size.X > imageSize.X || (long)rect.Position.Y + rect.Size.Y > imageSize.Y)
            throw new ArgumentException("rect must be grid aligned and within image bounds.");
        var rows = Rows(row, "footprint_cells");
        if (rows.Count > 3) throw new ArgumentException("Expected one, two or three footprint cells.");
        var cells = new Vector2I[rows.Count];
        var min = new Vector2I(1, 1);
        var max = Vector2I.Zero;
        var unique = new HashSet<Vector2I>();
        for (var i = 0; i < cells.Length; i++)
        {
            var pair = Tuple(rows[i], 2, "footprint_cells");
            var cell = new Vector2I(pair[0], pair[1]);
            if (cell.X is < 0 or > 1 || cell.Y is < 0 or > 1 || !unique.Add(cell))
                throw new ArgumentException("Footprint cells must be distinct coordinates in a 2x2 grid.");
            min = new Vector2I(Math.Min(min.X, cell.X), Math.Min(min.Y, cell.Y));
            max = new Vector2I(Math.Max(max.X, cell.X), Math.Max(max.Y, cell.Y));
            cells[i] = cell;
        }
        if (min != Vector2I.Zero) throw new ArgumentException("Footprint cells must be normalized to minimum X/Y zero.");
        if (cells.Length == 2 && Math.Abs(cells[0].X - cells[1].X) + Math.Abs(cells[0].Y - cells[1].Y) != 1)
            throw new ArgumentException("Double footprint cells must be edge adjacent.");
        var size = (max + Vector2I.One) * 64;
        var packedSize = rotation % 180 == 0 ? size : new Vector2I(size.Y, size.X);
        if (packedSize != rect.Size) throw new ArgumentException("rect does not match the rotated footprint bounds.");
        Array.Sort(cells, (left, right) => left.Y != right.Y ? left.Y.CompareTo(right.Y) : left.X.CompareTo(right.X));
        return new AsteroidAppearanceDefinition(-1, atlas, archetype, type, index, path, rect, cells, rotation);
    }

    private static AsteroidFieldDefinition[] ReadFields(JObject document,
        Dictionary<(string Atlas, string Archetype, string Type), int> lookup)
    {
        Header(document, "smpgwm_asteroid_field");
        var rows = Rows(document, "fields");
        var ordered = new JToken[rows.Count];
        for (var i = 0; i < rows.Count; i++) ordered[i] = rows[i];
        Array.Sort(ordered, (left, right) => StringComparer.Ordinal.Compare(Id(left, "id"), Id(right, "id")));
        var result = new AsteroidFieldDefinition[rows.Count];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < result.Length; i++)
        {
            var row = ordered[i];
            var id = Id(row, "id");
            try
            {
                if (!ids.Add(id)) throw new ArgumentException("Duplicate field ID.");
                var atlas = Id(row, "atlas_id");
                var archetype = Id(row, "archetype_id");
                var count = row["asteroid_count"] ?? throw new ArgumentException("Missing asteroid_count.");
                var range = new AsteroidIntegerRange(Integer(count, "min"), Integer(count, "max"));
                if (range.Min < 2 || range.Max > MaximumInstances) throw new ArgumentException("asteroid_count must be within 2..256.");
                if ((string?)row["appearance_selection"] != "uniform") throw new ArgumentException("appearance_selection must be uniform.");
                var placement = row["placement"] ?? throw new ArgumentException("Missing placement.");
                var radius = Number(placement, "radius");
                var pair = Number(placement, "max_pair_overlap_ratio");
                var total = Number(placement, "max_total_overlap_ratio");
                if (radius <= 0 || radius > float.MaxValue || pair < 0 || total < pair || total >= 1)
                    throw new ArgumentException("Invalid radius or overlap limits; require 0 <= pair <= total < 1.");
                var familyRows = Rows(row, "families");
                var families = new AsteroidFieldFamily[familyRows.Count];
                var familyIds = new HashSet<string>(StringComparer.Ordinal);
                var weightTotal = 0.0;
                for (var f = 0; f < families.Length; f++)
                {
                    var type = Id(familyRows[f], "type_id");
                    if (!familyIds.Add(type)) throw new ArgumentException($"Duplicate family '{type}'.");
                    if (!lookup.TryGetValue((atlas, archetype, type), out var index))
                        throw new ArgumentException($"Unknown family '{atlas}/{archetype}/{type}'.");
                    var weight = Number(familyRows[f], "weight");
                    weightTotal += weight;
                    if (weight <= 0 || !double.IsFinite(weightTotal)) throw new ArgumentException($"Invalid family weight '{type}'.");
                    families[f] = new AsteroidFieldFamily(index, weight);
                }
                if (familyIds.Count < 2 || !familyIds.Contains("plain")) throw new ArgumentException("Requires plain and a resource family.");
                Array.Sort(families, (left, right) => left.FamilyIndex.CompareTo(right.FamilyIndex));
                result[i] = new AsteroidFieldDefinition(i, id, atlas, archetype, range, radius, pair, total, families);
            }
            catch (ArgumentException error) { throw new ArgumentException($"Field '{id}': {error.Message}", error); }
        }
        return result;
    }

    private static bool SameFamily(AsteroidAppearanceDefinition left, AsteroidAppearanceDefinition right) =>
        left.AtlasId == right.AtlasId && left.ArchetypeId == right.ArchetypeId && left.TypeId == right.TypeId;

    private static int CompareAppearances(AsteroidAppearanceDefinition left, AsteroidAppearanceDefinition right)
    {
        var order = StringComparer.Ordinal.Compare(left.AtlasId, right.AtlasId);
        if (order != 0) return order;
        order = StringComparer.Ordinal.Compare(left.ArchetypeId, right.ArchetypeId);
        if (order != 0) return order;
        order = StringComparer.Ordinal.Compare(left.TypeId, right.TypeId);
        return order != 0 ? order : left.AppearanceIndex.CompareTo(right.AppearanceIndex);
    }

    private static void Header(JToken document, string format)
    {
        if ((string?)document["format"] != format || Integer(document, "schema_version") != 1)
            throw new ArgumentException("Unsupported format or schema_version.");
    }

    private static string Id(JToken row, string key)
    {
        if (row[key]?.Type != JTokenType.String || string.IsNullOrEmpty((string?)row[key]))
            throw new ArgumentException($"{key}: required identifier.");
        var value = (string)row[key]!;
        for (var i = 0; i < value.Length; i++)
            if (!(value[i] is >= 'a' and <= 'z') && (i == 0 || !(value[i] is >= '0' and <= '9' or '_')))
                throw new ArgumentException($"{key}: invalid identifier '{value}'.");
        return value;
    }

    private static int Integer(JToken row, string key) => row[key]?.Type == JTokenType.Integer
        ? (int)row[key]! : throw new ArgumentException($"{key}: expected integer.");

    private static double Number(JToken row, string key)
    {
        if (row[key]?.Type is not (JTokenType.Integer or JTokenType.Float)) throw new ArgumentException($"{key}: expected number.");
        var value = (double)row[key]!;
        return double.IsFinite(value) ? value : throw new ArgumentException($"{key}: expected finite number.");
    }

    private static JArray Rows(JToken row, string key) => row[key] is JArray { Count: > 0 } array
        ? array : throw new ArgumentException($"{key}: expected nonempty array.");

    private static int[] Tuple(JToken? value, int count, string key)
    {
        if (value is not JArray array || array.Count != count) throw new ArgumentException($"{key}: expected {count} integers.");
        var result = new int[count];
        for (var i = 0; i < count; i++) result[i] = array[i].Type == JTokenType.Integer
            ? (int)array[i] : throw new ArgumentException($"{key}: expected integer coordinates.");
        return result;
    }
}
