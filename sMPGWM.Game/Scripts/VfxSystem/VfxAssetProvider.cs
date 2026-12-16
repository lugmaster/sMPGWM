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
    private readonly ToolPresentationProfile[] _tools;
    public static VfxAssetProvider Current => _current ?? throw new InvalidOperationException("VFX assets have not been prepared.");
    public int ToolProfileCount => _tools.Length;
    public int WeaponProfileCount => _weapons.Length;
    public IReadOnlyList<PreparedExplosionAnimation> Explosions { get; }

    public static void Prepare(IReadOnlyList<ShipDefinition> ships, IReadOnlyList<SpaceStationDefinition> stations,
        IReadOnlyList<WeaponPresentationDefinition> presentations, IReadOnlyList<ToolPresentationDefinition> tools)
    {
        _current ??= new VfxAssetProvider(ships, stations, presentations, tools);
    }

    public VfxAssetProvider(IReadOnlyList<ShipDefinition> ships, IReadOnlyList<SpaceStationDefinition> stations,
        IReadOnlyList<WeaponPresentationDefinition> presentations, IReadOnlyList<ToolPresentationDefinition> tools)
    {
        _weapons = new WeaponPresentationProfile[presentations.Count];
        for (var i = 0; i < _weapons.Length; i++)
        {
            var definition = presentations[i];
            if ((definition.TracerScenePath == null) == (definition.ProjectileScenePath == null) ||
                (definition.ProjectileScenePath == null) != (definition.ProjectileAnimation == null))
                throw new InvalidOperationException("Expected a tracer or an animated projectile: " + definition.Id);
            _weapons[i] = new(definition, Load<PackedScene>(definition.MuzzleScenePath),
                Load<PackedScene>(definition.TracerScenePath ?? definition.ProjectileScenePath!), Load<PackedScene>(definition.ImpactScenePath),
                Load<AudioStream>(definition.FireSoundPath), LoadMaterial(definition.MuzzleShaderPath),
                LoadMaterial(definition.TracerShaderPath), LoadMaterial(definition.ImpactShaderPath));
        }
        _tools = new ToolPresentationProfile[tools.Count];
        for (var i = 0; i < _tools.Length; i++)
        {
            var definition = tools[i];
            _tools[i] = new(definition, Load<PackedScene>(definition.BeamScenePath), LoadCanvasShader(definition.BeamShaderPath),
                definition.PulseSoundPath == null ? null : Load<AudioStream>(definition.PulseSoundPath));
        }
        foreach (var ship in ships) PrepareExplosion(ship.Explosion);
        foreach (var station in stations) PrepareExplosion(station.Explosion);
        var explosions = new PreparedExplosionAnimation[_explosions.Count];
        _explosions.Values.CopyTo(explosions, 0);
        Explosions = Array.AsReadOnly(explosions);
    }

    public WeaponPresentationProfile GetWeaponProfile(int index) => _weapons[index];
    public ToolPresentationProfile GetToolProfile(int index) => _tools[index];

    public PreparedExplosionAnimation GetExplosion(ExplosionDefinition definition) =>
        _explosions.TryGetValue(definition, out var animation) ? animation :
            throw new InvalidOperationException("Explosion animation has not been prepared: " + definition.TexturePath);

    private void PrepareExplosion(ExplosionDefinition? definition)
    {
        if (definition == null || _explosions.ContainsKey(definition)) return;
        _explosions.Add(definition, new(definition, Load<Texture2D>(definition.TexturePath)));
    }

    private ShaderMaterial? LoadMaterial(string? path) =>
        path == null ? null : new ShaderMaterial { Shader = LoadCanvasShader(path) };

    private Shader LoadCanvasShader(string path)
    {
        var shader = Load<Shader>(path);
        if (shader.GetMode() != Shader.Mode.CanvasItem)
            throw new InvalidOperationException("Expected a canvas_item shader: " + path);
        return shader;
    }

    private T Load<T>(string path) where T : Resource
    {
        if (!_resources.TryGetValue(path, out var resource))
        {
            resource = GD.Load(path) ?? throw new InvalidOperationException("Missing VFX resource: " + path);
            _resources.Add(path, resource);
        }
        return resource as T ?? throw new InvalidOperationException($"Expected a {typeof(T).Name} resource: {path}");
    }
}
