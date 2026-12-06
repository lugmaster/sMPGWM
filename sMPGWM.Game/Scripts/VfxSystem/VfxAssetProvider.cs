using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class VfxAssetProvider
{
    private static VfxAssetProvider? _current;
    private readonly Dictionary<string, Resource> _resources = new(StringComparer.Ordinal);
    private readonly Dictionary<ExplosionDefinition, PreparedExplosionAnimation> _explosions = new();
    private readonly WeaponPresentationProfile[] _weapons;
    public static VfxAssetProvider Current => _current ?? throw new InvalidOperationException("VFX assets have not been prepared.");
    public PackedScene ToolBeam { get; }
    public IReadOnlyList<PreparedExplosionAnimation> Explosions { get; }

    public static void Prepare(IReadOnlyList<ShipDefinition> ships, IReadOnlyList<SpaceStationDefinition> stations)
    {
        _current ??= new VfxAssetProvider(ships, stations);
    }

    public VfxAssetProvider(IReadOnlyList<ShipDefinition> ships, IReadOnlyList<SpaceStationDefinition> stations)
    {
        _weapons = new WeaponPresentationProfile[WeaponPresentationProfiles.Count];
        for (var i = 0; i < _weapons.Length; i++)
        {
            var id = WeaponPresentationProfiles.GetId(i);
            _weapons[i] = new(id,
                Load<PackedScene>($"res://scenes/vfx/muzzle_flashes/muzzle_{id}/muzzle_{id}.tscn"),
                Load<PackedScene>($"res://scenes/vfx/tracers/tracer_{id}/tracer_{id}.tscn"),
                Load<PackedScene>($"res://scenes/vfx/impacts/metal_impact_{id}/metal_impact_{id}.tscn"),
                Load<AudioStream>($"res://assets/audio/sound_effects/shooting_{id}/shooting_{id}.wav"));
        }
        ToolBeam = Load<PackedScene>("res://scenes/vfx/ToolBeam.tscn");
        foreach (var ship in ships) PrepareExplosion(ship.Explosion);
        foreach (var station in stations) PrepareExplosion(station.Explosion);
        var explosions = new PreparedExplosionAnimation[_explosions.Count];
        _explosions.Values.CopyTo(explosions, 0);
        Explosions = Array.AsReadOnly(explosions);
    }

    public WeaponPresentationProfile GetWeaponProfile(int index) => _weapons[index];

    public PreparedExplosionAnimation GetExplosion(ExplosionDefinition definition) =>
        _explosions.TryGetValue(definition, out var animation) ? animation :
            throw new InvalidOperationException("Explosion animation has not been prepared: " + definition.TexturePath);

    private void PrepareExplosion(ExplosionDefinition? definition)
    {
        if (definition == null || _explosions.ContainsKey(definition)) return;
        _explosions.Add(definition, new(definition, Load<Texture2D>(definition.TexturePath)));
    }

    private T Load<T>(string path) where T : Resource
    {
        if (_resources.TryGetValue(path, out var existing)) return (T)existing;
        var resource = GD.Load<T>(path) ?? throw new InvalidOperationException("Missing VFX resource: " + path);
        _resources.Add(path, resource);
        return resource;
    }
}
