using System;
using Godot;
using sMPGWM.Scripts.UniverseSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class UniverseManifestCodec
{
    private const int Version = 5;
    private const int MaximumBodies = UniversePreset.MaximumBodies;
    private const float MaximumCoordinate = 100_000_000;

    internal static Array Encode(UniverseManifest manifest)
    {
        var systems = new Array();
        foreach (var system in manifest.Systems)
            systems.Add(new Array { system.Id, system.SunId, system.Position.X, system.Position.Y, system.Radius, (int)system.Size });
        var bodies = new Array();
        foreach (var body in manifest.Bodies)
            bodies.Add(new Array { body.Id, body.ParentId, body.SystemId, (int)body.Role,
                body.Position.X, body.Position.Y, body.Radius, body.CelestialIndex,
                body.SurfaceSeed, body.FrameIndex, body.Rotation, body.LightOrigin.X, body.LightOrigin.Y, body.FullLight });
        return new Array { Version, manifest.Identity, manifest.Seed, manifest.Bounds.X, manifest.Bounds.Y,
            manifest.SpawnBodyId, manifest.SpawnPosition.X, manifest.SpawnPosition.Y, systems, bodies, manifest.Size, manifest.Layout,
            manifest.ParallaxFactor, manifest.Resources.Identity };
    }

    internal static bool TryReadSelection(Array payload, out UniverseManifest manifest)
    {
        manifest = null!;
        if (payload.Count != 14 || !Integer(payload[0], Version, Version, out _) ||
            payload[2].VariantType != Variant.Type.Int || payload[10].VariantType != Variant.Type.String ||
            payload[11].VariantType != Variant.Type.String) return false;
        var seed = payload[2].AsInt64();
        var size = payload[10].AsString();
        var layout = payload[11].AsString();
        if (seed <= -9007199254740992L || seed >= 9007199254740992L ||
            size is not ("small" or "medium" or "large") ||
            layout is not ("disk" or "gaussian" or "spiral" or "ring")) return false;
        var local = UniverseGenerator.Generate(UniverseSizeCatalog.LoadSelection(seed, size, layout));
        return TryRead(payload, local, out manifest);
    }

    internal static bool TryRead(Array payload, UniverseManifest local, out UniverseManifest manifest)
    {
        manifest = null!;
        if (payload.Count != 14 || !Integer(payload[0], Version, Version, out _) ||
            payload[1].VariantType != Variant.Type.String || payload[1].AsString() != local.Identity ||
            payload[2].VariantType != Variant.Type.Int || payload[2].AsInt64() != local.Seed ||
            payload[10].VariantType != Variant.Type.String || payload[10].AsString() != local.Size ||
            payload[11].VariantType != Variant.Type.String || payload[11].AsString() != local.Layout ||
            !Number(payload[12], out var parallaxFactor) || parallaxFactor is < 0.01f or > 1 ||
            payload[13].VariantType != Variant.Type.String || payload[13].AsString() != local.Resources.Identity ||
            !Number(payload[3], out var width) || !Number(payload[4], out var height) || width <= 0 || height <= 0 ||
            !Number(payload[6], out var spawnX) || !Number(payload[7], out var spawnY) ||
            payload[8].VariantType != Variant.Type.Array || payload[9].VariantType != Variant.Type.Array) return false;
        var systemRows = payload[8].AsGodotArray();
        var bodyRows = payload[9].AsGodotArray();
        if (systemRows.Count is < 1 or > 100 || bodyRows.Count is < 1 or > MaximumBodies ||
            systemRows.Count != local.Systems.Length || bodyRows.Count != local.Bodies.Length ||
            !Integer(payload[5], 0, bodyRows.Count - 1, out var spawnId)) return false;
        var bounds = new Vector2(width, height);
        if (MathF.Abs(width - local.Bounds.X) > 1 || MathF.Abs(height - local.Bounds.Y) > 1) return false;
        var spawn = new Vector2(spawnX, spawnY);
        if (!Inside(spawn, bounds)) return false;
        var systems = new UniverseSystemDefinition[systemRows.Count];
        var bodies = new UniverseBody[bodyRows.Count];
        for (var i = 0; i < systems.Length; i++)
        {
            if (systemRows[i].VariantType != Variant.Type.Array) return false;
            var row = systemRows[i].AsGodotArray();
            if (row.Count != 6 || !Integer(row[0], i, i, out _) || !Integer(row[1], 0, bodies.Length - 1, out var sun) ||
                !Number(row[2], out var x) || !Number(row[3], out var y) || !Number(row[4], out var radius) || radius <= 0 ||
                !Inside(new Vector2(x, y), bounds) || !Integer(row[5], 0, 2, out var size)) return false;
            systems[i] = new UniverseSystemDefinition(i, sun, new Vector2(x, y), radius, (UniverseSystemSize)size);
            if (sun != local.Systems[i].SunId || radius != local.Systems[i].Radius || systems[i].Size != local.Systems[i].Size) return false;
        }
        for (var i = 0; i < bodies.Length; i++)
        {
            if (bodyRows[i].VariantType != Variant.Type.Array) return false;
            var row = bodyRows[i].AsGodotArray();
            if (row.Count != 14 || !Integer(row[0], i, i, out _) ||
                !Integer(row[1], -1, i - 1, out var parent) || !Integer(row[2], 0, systems.Length - 1, out var system) ||
                !Integer(row[3], 0, 2, out var role) || !Number(row[4], out var x) || !Number(row[5], out var y) ||
                !Number(row[6], out var radius) || radius <= 0 ||
                !Integer(row[7], 0, local.Celestials.Length - 1, out var celestial) || !Integer(row[8], 0, int.MaxValue, out var seed) ||
                !Integer(row[9], 0, 8, out var frame) || !Number(row[10], out var rotation) ||
                !Number(row[11], out var lightX) || !Number(row[12], out var lightY) ||
                lightX is < 0 or > 1 || lightY is < 0 or > 1 || row[13].VariantType != Variant.Type.Bool ||
                !Inside(new Vector2(x, y), bounds)) return false;
            var bodyRole = (UniverseBodyRole)role;
            if (bodyRole == UniverseBodyRole.Sun)
            {
                if (parent != -1 || systems[system].SunId != i || !row[13].AsBool()) return false;
            }
            else if (parent < 0 || bodies[parent].SystemId != system || row[13].AsBool() ||
                bodies[parent].Role != (bodyRole == UniverseBodyRole.Planet ? UniverseBodyRole.Sun : UniverseBodyRole.Planet)) return false;
            var expected = local.Bodies[i];
            if (bodyRole != expected.Role || parent != expected.ParentId || system != expected.SystemId || celestial != expected.CelestialIndex ||
                radius != expected.Radius)
                return false;
            bodies[i] = new UniverseBody(i, parent, system, bodyRole, new Vector2(x, y), radius, celestial,
                seed, frame, rotation, new Vector2(lightX, lightY), row[13].AsBool());
        }
        if (spawnId != local.SpawnBodyId || bodies[spawnId].Role != UniverseBodyRole.Planet ||
            spawn != bodies[spawnId].Position) return false;
        manifest = new UniverseManifest(local.Seed, local.Identity, bounds, spawn, spawnId, bodies, systems, local.Celestials)
            { Size = local.Size, Layout = local.Layout, ParallaxFactor = parallaxFactor, Resources = local.Resources };
        return true;
    }

    private static bool Integer(Variant value, int minimum, int maximum, out int result)
    {
        result = 0;
        if (value.VariantType != Variant.Type.Int) return false;
        var raw = value.AsInt64();
        if (raw < minimum || raw > maximum) return false;
        result = (int)raw;
        return true;
    }

    private static bool Number(Variant value, out float result)
    {
        result = 0;
        if (value.VariantType is not (Variant.Type.Float or Variant.Type.Int)) return false;
        result = value.AsSingle();
        return float.IsFinite(result) && MathF.Abs(result) <= MaximumCoordinate;
    }

    private static bool Inside(Vector2 point, Vector2 bounds) =>
        point.X >= 0 && point.Y >= 0 && point.X <= bounds.X && point.Y <= bounds.Y;
}
