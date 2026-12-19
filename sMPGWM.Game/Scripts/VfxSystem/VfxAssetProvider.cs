using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class VfxAssetProvider
{
    private static VfxAssetProvider? _current;
    private readonly Dictionary<string, Resource> _resources = new(StringComparer.Ordinal);
    private readonly Dictionary<SoundEffectDefinition, PreparedSoundEffect> _sounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ExplosionDefinition, PreparedExplosionAnimation> _explosions = new(ReferenceEqualityComparer.Instance);
    private readonly WeaponPresentationProfile[] _weapons;
    private readonly ToolPresentationProfile[] _tools;
    public static VfxAssetProvider Current => _current ?? throw new InvalidOperationException("VFX assets have not been prepared.");
    public int ToolProfileCount => _tools.Length;
    public int WeaponProfileCount => _weapons.Length;
    public IReadOnlyList<PreparedExplosionAnimation> Explosions { get; }

    public static void Prepare(GameplayCatalogues data)
    {
        if (_current != null) return;
        var assets = new VfxAssetProvider(data.Explosions.All, data.WeaponPresentations.All, data.ToolPresentations.All);
        foreach (var sound in data.SoundEffects.All) assets.PrepareSound(sound);
        _current = assets;
    }

    public VfxAssetProvider(IReadOnlyList<ExplosionDefinition> explosions,
        IReadOnlyList<WeaponPresentationDefinition> presentations, IReadOnlyList<ToolPresentationDefinition> tools)
    {
        _weapons = new WeaponPresentationProfile[presentations.Count];
        for (var i = 0; i < _weapons.Length; i++)
        {
            var definition = presentations[i];
            if ((definition.Tracer == null) == (definition.Projectile == null))
                throw new InvalidOperationException("Expected a tracer or an animated projectile: " + definition.Id);
            if ((definition.Impact == null) == (definition.ImpactExplosion == null))
                throw new InvalidOperationException("Expected an impact sprite or an explosion: " + definition.Id);
            _weapons[i] = new(definition,
                PrepareSprite($"{definition.Id}.Muzzle", definition.Muzzle, definition.MuzzleShaderPath),
                definition.Tracer == null ? null :
                    PrepareSprite($"{definition.Id}.Tracer", definition.Tracer, definition.TracerShaderPath),
                definition.Projectile == null ? null :
                    PrepareSprite($"{definition.Id}.Projectile", definition.Projectile, definition.ProjectileShaderPath),
                definition.Impact == null ? null :
                    PrepareSprite($"{definition.Id}.Impact", definition.Impact, definition.ImpactShaderPath),
                PrepareSound(definition.FireSound), PrepareSound(definition.MetalImpactSound),
                PrepareSound(definition.ShieldImpactSound));
        }
        _tools = new ToolPresentationProfile[tools.Count];
        for (var i = 0; i < _tools.Length; i++)
        {
            var definition = tools[i];
            _tools[i] = new(definition, Load<PackedScene>(definition.BeamScenePath), LoadCanvasShader(definition.BeamShaderPath),
                definition.PulseSound == null ? null : PrepareSound(definition.PulseSound));
        }
        var animations = new PreparedExplosionAnimation[explosions.Count];
        for (var i = 0; i < animations.Length; i++)
        {
            var definition = explosions[i];
            animations[i] = new(definition, Load<Texture2D>(definition.TexturePath),
                definition.Sound == null ? null : PrepareSound(definition.Sound));
            _explosions.Add(definition, animations[i]);
        }
        Explosions = Array.AsReadOnly(animations);
    }

    public WeaponPresentationProfile GetWeaponProfile(int index) => _weapons[index];
    public ToolPresentationProfile GetToolProfile(int index) => _tools[index];
    public PreparedSoundEffect GetSound(SoundEffectDefinition definition) => _sounds[definition];

    private PreparedSoundEffect PrepareSound(SoundEffectDefinition definition)
    {
        if (_sounds.TryGetValue(definition, out var sound)) return sound;
        var streams = new AudioStream[definition.SoundPaths.Count];
        for (var i = 0; i < streams.Length; i++) streams[i] = Load<AudioStream>(definition.SoundPaths[i]);
        sound = new PreparedSoundEffect(streams, definition.PitchScales);
        _sounds.Add(definition, sound);
        return sound;
    }

    public PreparedExplosionAnimation GetExplosion(ExplosionDefinition definition) =>
        _explosions.TryGetValue(definition, out var animation) ? animation :
            throw new InvalidOperationException("Explosion animation has not been prepared: " + definition.TexturePath);

    private PreparedWeaponSprite PrepareSprite(string field, WeaponSpriteDefinition sprite, string? shaderPath) =>
        new(field, sprite, Load<Texture2D>(sprite.TexturePath),
            shaderPath == null ? null : new ShaderMaterial { Shader = LoadCanvasShader(shaderPath) });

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
