using System;
using System.Collections.Generic;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidCatalogueLoader
{
    public const int MaximumAppearances = 4096;
    public const int MaximumImageSide = 8192;
    public const int MaximumImagePixels = 16777216;

    public static IReadOnlyList<CatalogueSource> FamilySources { get; } = Array.AsReadOnly(new[]
    {
        new CatalogueSource("asteroid_families.yml", "asteroid_families.schema.yml", "Archetypes",
            IdentityField: "ArchetypeId", DefaultDirectory: "worlds/asteroids/", UserDirectory: "asteroids/")
    });
    public static CatalogueSource FieldSource { get; } = new("asteroid_fields.yml", "asteroid_fields.schema.yml",
        "Fields", IdentityField: "Id", DefaultDirectory: "worlds/asteroids/", UserDirectory: "asteroids/");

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
        var document = read(FieldSource);
        var generation = CatalogueParser.WithSource(FieldSource, () => ReadGeneration(document));
        var fields = CatalogueParser.WithSource(FieldSource, () => ReadFields(document, lookup, generation.Layers));
        return new AsteroidCatalogue(types, appearances, families.ToArray(), fields, generation);
    }

    private static void ReadAtlas(JObject document, DefinitionSet<AsteroidTypeDefinition> types,
        Func<string, Vector2I> imageSize, HashSet<string> atlases,
        Dictionary<(string Path, int X, int Y), string> occupied, List<AsteroidAppearanceDefinition> result)
    {
        Header(document, "smpgwm_asteroid_atlas");
        var atlas = Id(document, "AtlasId");
        if (!atlases.Add(atlas)) throw new ArgumentException($"Duplicate atlas '{atlas}'.");
        if (Integer(document, "CellSize") != 64) throw new ArgumentException($"{atlas}: CellSize must be 64.");
        var images = new Dictionary<string, (string Path, Vector2I Size)>(StringComparer.Ordinal);
        foreach (var image in Rows(document, "Images"))
        {
            var id = Id(image, "Id");
            var path = (string?)image["Path"];
            if (path == null || !path.StartsWith("res://", StringComparison.Ordinal) || !path.EndsWith(".png", StringComparison.Ordinal))
                throw new ArgumentException($"{atlas}/{id}: expected a PNG resource path.");
            var size = imageSize(path);
            if (size.X <= 0 || size.Y <= 0 || size.X > MaximumImageSide || size.Y > MaximumImageSide ||
                (long)size.X * size.Y > MaximumImagePixels)
                throw new ArgumentException($"{atlas}/{id}: missing image or image exceeds admission limits: {path} ({size}).");
            if (!images.TryAdd(id, (path, size))) throw new ArgumentException($"{atlas}: duplicate image '{id}'.");
        }
        var archetypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var archetype in Rows(document, "Archetypes"))
        {
            var archetypeId = Id(archetype, "ArchetypeId");
            if (!archetypes.Add(archetypeId)) throw new ArgumentException($"{atlas}: duplicate archetype '{archetypeId}'.");
            var familyIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var family in Rows(archetype, "Families"))
            {
                var type = Id(family, "TypeId");
                var identity = $"{atlas}/{archetypeId}/{type}";
                if (!familyIds.Add(type)) throw new ArgumentException($"{identity}: duplicate family.");
                if (!types.TryGetById(type, out _)) throw new ArgumentException($"{identity}: unknown shared type.");
                var memberIds = new HashSet<int>();
                foreach (var member in Rows(family, "Appearances"))
                {
                    var index = Integer(member, "AppearanceIndex");
                    var memberIdentity = $"{identity}/{index}";
                    try
                    {
                        if (index < 1 || !memberIds.Add(index)) throw new ArgumentException("Invalid or duplicate AppearanceIndex.");
                        if (!images.TryGetValue(Id(member, "Image"), out var image)) throw new ArgumentException("Unknown image reference.");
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
        var rotation = Integer(row, "PackingRotationDegrees");
        if (rotation is not (0 or 90 or 180 or 270)) throw new ArgumentException("Invalid PackingRotationDegrees.");
        var rectValues = Tuple(row["Rect"], 4, "Rect");
        var rect = new Rect2I(rectValues[0], rectValues[1], rectValues[2], rectValues[3]);
        if (rect.Position.X < 0 || rect.Position.Y < 0 || rect.Position.X % 64 != 0 || rect.Position.Y % 64 != 0 ||
            rect.Size.X is not (64 or 128) || rect.Size.Y is not (64 or 128) ||
            (long)rect.Position.X + rect.Size.X > imageSize.X || (long)rect.Position.Y + rect.Size.Y > imageSize.Y)
            throw new ArgumentException("rect must be grid aligned and within image bounds.");
        var rows = Rows(row, "FootprintCells");
        if (rows.Count > 3) throw new ArgumentException("Expected one, two or three footprint cells.");
        var cells = new Vector2I[rows.Count];
        var min = new Vector2I(1, 1);
        var max = Vector2I.Zero;
        var unique = new HashSet<Vector2I>();
        for (var i = 0; i < cells.Length; i++)
        {
            var pair = Tuple(rows[i], 2, "FootprintCells");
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
        Dictionary<(string Atlas, string Archetype, string Type), int> lookup, int layers)
    {
        Header(document, "smpgwm_asteroid_fields");
        var rows = Rows(document, "Fields");
        if (rows.Count != 2) throw new ArgumentException("Exactly in_system and open_space environment rules are required.");
        var ordered = new JToken[rows.Count];
        for (var i = 0; i < rows.Count; i++) ordered[i] = rows[i];
        Array.Sort(ordered, (left, right) => StringComparer.Ordinal.Compare(Id(left, "Id"), Id(right, "Id")));
        var result = new AsteroidFieldDefinition[2];
        for (var i = 0; i < result.Length; i++)
        {
            var row = ordered[i];
            var id = Id(row, "Id");
            try
            {
                if (id != (i == 0 ? "in_system" : "open_space")) throw new ArgumentException("Invalid environment rule.");
                var atlas = Id(row, "AtlasId");
                var archetype = Id(row, "ArchetypeId");
                var count = row["AsteroidCount"] ?? throw new ArgumentException("Missing AsteroidCount.");
                var range = new AsteroidIntegerRange(Integer(count, "Min"), Integer(count, "Max"));
                var maximum = GameConfigSystem.GameConfig.AsteroidMaxInstancesPerField;
                if (range.Min < 1 || (long)range.Max * layers > maximum)
                    throw new ArgumentException($"AsteroidCount must be positive and AsteroidCount.Max ({range.Max}) * Generation.Layers ({layers}) must not exceed [asteroids] max_instances_per_field ({maximum}) in config.cfg.");
                var coverage = Number(row, "Coverage");
                var extentScale = Number(row, "ExtentScale");
                if (coverage <= 0 || coverage > 0.5 || extentScale < 1 || extentScale > 16)
                    throw new ArgumentException("Invalid Coverage or ExtentScale.");
                var familyRows = Rows(row, "Families");
                var families = new AsteroidFieldFamily[familyRows.Count];
                var familyIds = new HashSet<string>(StringComparer.Ordinal);
                for (var f = 0; f < families.Length; f++)
                {
                    var type = Id(familyRows[f], "TypeId");
                    if (!familyIds.Add(type)) throw new ArgumentException($"Duplicate family '{type}'.");
                    if (!lookup.TryGetValue((atlas, archetype, type), out var index))
                        throw new ArgumentException($"Unknown family '{atlas}/{archetype}/{type}'.");
                    families[f] = new AsteroidFieldFamily(index);
                }
                if (familyIds.Count < 2 || !familyIds.Contains("plain")) throw new ArgumentException("Requires plain and a resource family.");
                Array.Sort(families, (left, right) => left.FamilyIndex.CompareTo(right.FamilyIndex));
                result[i] = new AsteroidFieldDefinition(i, id, atlas, archetype, range, coverage, extentScale, families);
            }
            catch (ArgumentException error) { throw new ArgumentException($"Field '{id}': {error.Message}", error); }
        }
        if (result[1].ExtentScale <= result[0].ExtentScale)
            throw new ArgumentException("Open-space ExtentScale must exceed in-system ExtentScale.");
        return result;
    }

    private static AsteroidGenerationDefinition ReadGeneration(JObject document)
    {
        var row = document["Generation"] ?? throw new ArgumentException("Missing Generation.");
        var range = row["SystemFieldCount"] ?? throw new ArgumentException("Missing SystemFieldCount.");
        var counts = new AsteroidIntegerRange(Integer(range, "Min"), Integer(range, "Max"));
        if (counts.Min < 1 || counts.Max > 32) throw new ArgumentException("SystemFieldCount must be within 1..32.");
        double Bounded(string key, double min, double max)
        {
            var value = Number(row, key);
            if (value < min || value > max) throw new ArgumentException($"Generation.{key} must be within {min}..{max}.");
            return value;
        }
        int Count(string key, int min, int max)
        {
            var value = Integer(row, key);
            if (value < min || value > max) throw new ArgumentException($"Generation.{key} must be within {min}..{max}.");
            return value;
        }
        if (row["Ridged"]?.Type != JTokenType.Boolean) throw new ArgumentException("Generation.Ridged must be boolean.");
        return new AsteroidGenerationDefinition(counts, Bounded("OpenSpaceFieldsPerSystem", 0, 8),
            Bounded("FieldSeparation", 0, 100000), Bounded("WorldBorderMargin", 0, 100000), Bounded("CelestialMargin", 0, 100000),
            Bounded("SpawnClearance", 1, 100000), Bounded("StationClearance", 1, 100000), Bounded("DiscoveryDistance", 1, 100000),
            Bounded("RegenerationSafetyMargin", 0, 100000), Count("DistributionAttempts", 1, 100000), Count("CandidatesPerInstance", 1, 100000),
            Count("PlacementAttempts", 1, 32), Bounded("MinimumSpacing", 0, 1024), Bounded("WarpFrequency", 0.01, 100),
            Bounded("WarpAmplitude", 0, 1), Bounded("NoiseFrequency", 0.01, 100), Count("NoiseOctaves", 1, 8), (bool)row["Ridged"]!,
            Bounded("PowerExponent", 0.1, 8), Bounded("CoreRadius", 0.05, 0.8), Count("ArmCount", 1, 8),
            Bounded("ArmWidth", 0.01, 0.5), Bounded("ArmWinding", 0, 16), Bounded("OuterDensity", 0, 1), Bounded("NoiseFloor", 0, 1), Bounded("FewFrequency", 0.1, 4), Bounded("NormalFrequency", 0.1, 4),
            Bounded("ManyFrequency", 0.1, 4), Bounded("LayerShift", 0, 0.2), Bounded("LayerRotation", 0, 1), Count("Layers", 1, 2));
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
        if ((string?)document["Format"] != format || Integer(document, "SchemaVersion") != 1)
            throw new ArgumentException("Unsupported format or SchemaVersion.");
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
