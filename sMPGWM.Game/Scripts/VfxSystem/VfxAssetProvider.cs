using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class VfxAssetProvider
{
    internal const int MaxPoolNodes = 8192;
    internal const long MaxTracerGlowBytes = 64L * 1024 * 1024;
    internal long TracerGlowBytes { get; private set; }
    internal int PoolNodeCount { get; }
    private static VfxAssetProvider? _current;
    private readonly Dictionary<string, Resource> _resources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (Texture2D Texture, Color Tint)> _lootSprites = new(StringComparer.Ordinal);
    private readonly Dictionary<(Texture2D, Rect2I, Vector2I, TracerGlowStyle), PreparedTracerGlow> _tracerGlows = new();
    private readonly Dictionary<SoundEffectDefinition, PreparedSoundEffect> _sounds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ExplosionDefinition, PreparedExplosionAnimation> _explosions = new(ReferenceEqualityComparer.Instance);
    private readonly WeaponPresentationProfile[] _weapons;
    private readonly ToolPresentationProfile[] _tools;
    private DronePresentationProfile?[] _drones = [];
    private Color?[] _kitColors = [];
    internal PreparedKitParticles KitParticles { get; }
    internal PreparedDisruptiveExplosion DisruptiveExplosion { get; }
    internal Texture2D PurgeSparkle { get; }
    internal ShaderMaterial DroneMaterial { get; }
    internal QuadMesh DroneQuad { get; } = new() { Size = Vector2.One };
    public static VfxAssetProvider Current => _current ?? throw new InvalidOperationException("VFX assets have not been prepared.");
    public int ToolProfileCount => _tools.Length;
    public int WeaponProfileCount => _weapons.Length;
    public IReadOnlyList<PreparedExplosionAnimation> Explosions { get; }

    public static void Prepare(GameplayCatalogues data)
    {
        if (_current != null) return;
        var assets = new VfxAssetProvider(data.Explosions.All, data.WeaponPresentations.All, data.ToolPresentations.All);
        assets.PrepareLoot(data.ItemCategories, data.Items.All);
        assets._drones = DronePresentationProfile.Prepare(data);
        assets._kitColors = new Color?[data.Items.All.Count];
        for (var i = 0; i < assets._kitColors.Length; i++)
            if (data.Items.All[i] is ConsumableItemDefinition { CategoryId: "kit" } kit)
                assets._kitColors[i] = kit.EffectColor;
        assets.PrepareSounds(data.SoundEffects);
        foreach (var turret in data.TurretPresentations.All) assets.Load<Texture2D>(turret.TexturePath);
        _current = assets;
    }

    public VfxAssetProvider(IReadOnlyList<ExplosionDefinition> explosions,
        IReadOnlyList<WeaponPresentationDefinition> presentations, IReadOnlyList<ToolPresentationDefinition> tools)
    {
        // A single MultiMeshInstance2D holds all drone, beam and impact quads.
        var nodes = 1 + KitEffectPool.Capacity + DisruptiveExplosionPresentation.PoolNodes +
            PurgePresentation.Capacity + ShotPresentationController.ShieldCapacity +
            (long)explosions.Count * ExplosionPresentationController.CapacityPerAnimation;
        foreach (var weapon in presentations)
        {
            nodes += weapon.MuzzleCapacity;
            nodes += weapon.Projectile == null ? weapon.TracerCapacity : weapon.ProjectileCapacity;
            if (weapon.Impact != null) nodes += weapon.ImpactCapacity;
        }
        // Every beam has a root and a polygon. Count extra scene children during validation.
        nodes += 2L * tools.Count * ToolPresentationController.Capacity;
        ValidateBudget(nodes);
        DroneMaterial = new ShaderMaterial { Shader = LoadCanvasShader("res://assets/shaders/drone.gdshader") };
        KitParticles = new(Load<Shader>("res://assets/shaders/kit_rise.gdshader"),
            LoadCanvasShader("res://assets/shaders/kit_spark.gdshader"));
        DisruptiveExplosion = new(Load<Texture2D>("res://assets/vfx/bursts/spark_burst.png"),
            Load<Texture2D>("res://assets/vfx/pulses/lightning_pulse.png"),
            Load<Texture2D>("res://assets/vfx/projectiles/projectile_emp_ball/Tempest.png"),
            LoadCanvasShader("res://assets/shaders/disruptive_explosion.gdshader"));
        PurgeSparkle = Load<Texture2D>("res://assets/vfx/sparkle/blue_sparkle.png");
        if (PurgeSparkle.GetWidth() != PurgeSparkle.GetHeight() * PurgePresentation.Frames)
            throw new InvalidOperationException($"Expected {PurgePresentation.Frames} square frames in {PurgeSparkle.ResourcePath}.");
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
                PrepareOneShot(definition.FireSound), PrepareOneShot(definition.MetalImpactSound),
                PrepareOneShot(definition.ShieldImpactSound));
        }
        _tools = new ToolPresentationProfile[tools.Count];
        for (var i = 0; i < _tools.Length; i++)
        {
            var definition = tools[i];
            _tools[i] = new(definition, Load<PackedScene>(definition.BeamScenePath), LoadCanvasShader(definition.BeamShaderPath),
                definition.PulseSound == null ? null : PrepareOneShot(definition.PulseSound),
                definition.MiningLoopSound == null ? null : PrepareSound(definition.MiningLoopSound));
            nodes += (long)(_tools[i].NodesPerBeam - 2) * ToolPresentationController.Capacity;
            ValidateBudget(nodes);
        }
        PoolNodeCount = (int)nodes;
        var animations = new PreparedExplosionAnimation[explosions.Count];
        for (var i = 0; i < animations.Length; i++)
        {
            var definition = explosions[i];
            animations[i] = new(definition, Load<Texture2D>(definition.TexturePath),
                definition.Sound == null ? null : PrepareOneShot(definition.Sound));
            _explosions.Add(definition, animations[i]);
        }
        Explosions = Array.AsReadOnly(animations);
        // Defer all texture readbacks and RGBA8 allocation until every profile fits.
        foreach (var glow in _tracerGlows.Values) glow.Bake();
    }

    private static void ValidateBudget(long nodes)
    {
        if (nodes > MaxPoolNodes)
            throw new InvalidOperationException($"Effect pools require at least {nodes} nodes. The session limit is {MaxPoolNodes}. " +
                "Reduce weapon capacities, beam scene complexity or the number of presentation profiles.");
    }

    public WeaponPresentationProfile GetWeaponProfile(int index) => _weapons[index];
    public ToolPresentationProfile GetToolProfile(int index) => _tools[index];
    internal DronePresentationProfile? GetDroneProfile(int item) =>
        (uint)item < _drones.Length ? _drones[item] : null;
    internal Color? GetKitColor(int item) => (uint)item < _kitColors.Length ? _kitColors[item] : null;
    internal (Texture2D Texture, Color Tint) GetLootSprite(string itemId) => _lootSprites[itemId];
    public PreparedSoundEffect GetSound(SoundEffectDefinition definition) => _sounds[definition];
    internal Texture2D GetTurretTexture(TurretPresentationDefinition definition) => (Texture2D)_resources[definition.TexturePath];

    internal void PrepareLoot(ItemCategoryDefinitions categories, IReadOnlyList<ItemDefinition> items)
    {
        var textures = new DropTextureLoader();
        var fallback = textures.Load(categories.DefaultDropTexturePath, "DefaultDropTexturePath");
        var defaults = new Dictionary<string, Texture2D>(categories.All.Count, StringComparer.Ordinal);
        _lootSprites.EnsureCapacity(items.Count);
        foreach (var category in categories.All)
        {
            var texture = category.DropTexturePath == null ? fallback : textures.Load(category.DropTexturePath, category.Id);
            defaults.Add(category.Id, texture);
            foreach (var group in category.DropGroups)
            {
                var sprite = group.DropTexturePath == null ? texture : textures.Load(group.DropTexturePath, category.Id);
                foreach (var member in group.Members)
                    _lootSprites.Add(member.ItemId, (sprite, DropTint(member.Tint)));
            }
        }
        foreach (var item in items)
            _lootSprites.TryAdd(item.Id, (defaults[item.CategoryId], Colors.White));
    }

    private static Color DropTint(Color? tint)
    {
        if (tint is not { } color) return Colors.White;
        // The six-tone sprites peak at #BDBDBD. Lift dark deposits without changing their hue.
        const float highlight = 189f / 255f;
        return Color.FromHsv(color.H, color.S, Mathf.Max(color.V, .65f) / highlight);
    }

    internal void PrepareSounds(SoundEffectDefinitions sounds)
    {
        foreach (var sound in sounds.All) PrepareSound(sound);
        PrepareOneShot(sounds.ShieldDown);
        PrepareOneShot(sounds.ShieldUp);
        PrepareOneShot(sounds.WeaponSystemToggle);
        PrepareOneShot(sounds.Landing);
        PrepareOneShot(sounds.TakeOff);
        PrepareOneShot(sounds.Kits);
        PrepareOneShot(sounds.ItemPickup);
        PrepareOneShot(sounds.MiningBreakLoose);
        PrepareOneShot(sounds.DisruptiveExplosionCast);
        PrepareOneShot(sounds.DisruptiveExplosionBlast);
        PrepareOneShot(sounds.PurgeCast);
    }

    private PreparedSoundEffect PrepareOneShot(SoundEffectDefinition definition)
    {
        // A group cached for a managed loop may also be referenced by a one-shot.
        var sound = PrepareSound(definition);
        for (var i = 0; i < sound.Streams.Count; i++)
            if (sound.Streams[i] is AudioStreamWav { LoopMode: not AudioStreamWav.LoopModeEnum.Disabled }
                or AudioStreamOggVorbis { Loop: true } or AudioStreamMP3 { Loop: true }
                or AudioStreamPlaylist { Loop: true })
                throw new InvalidOperationException($"One-shot sound '{definition.Id}' uses a looping stream: {definition.SoundPaths[i]}");
        return sound;
    }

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

    private PreparedWeaponSprite PrepareSprite(string field, WeaponSpriteDefinition sprite, string? shaderPath)
    {
        var texture = Load<Texture2D>(sprite.TexturePath);
        var size = new Vector2I(texture.GetWidth(), texture.GetHeight());
        sprite.Validate($"{field} ({sprite.TexturePath})", size);
        var sheet = sprite.Region ?? new Rect2I(Vector2I.Zero, size);
        if (shaderPath == PreparedTracerGlow.ShaderPath)
        {
            var grid = new Vector2I(sprite.Columns, sprite.Rows);
            var key = (texture, sheet, grid, sprite.GlowStyle);
            if (!_tracerGlows.TryGetValue(key, out var glow))
            {
                glow = new(texture, sheet, grid, sprite.GlowStyle, LoadCanvasShader(shaderPath));
                var bytes = glow.RequiredBytes(field);
                var total = checked(TracerGlowBytes + bytes);
                if (total > MaxTracerGlowBytes)
                    throw new InvalidOperationException($"{field} ({sprite.TexturePath}) adds {bytes} padded RGBA8 bytes " +
                        $"for a total of {total} bytes, exceeding the tracer glow budget of {MaxTracerGlowBytes} bytes. " +
                        "Reduce region or grid dimensions, or share a texture, region, grid and glow style across profiles.");
                TracerGlowBytes = total;
                _tracerGlows.Add(key, glow);
            }
            return new(sprite, texture, sheet, glow.Material, glow.Texture);
        }
        var material = shaderPath == null ? null : new ShaderMaterial { Shader = LoadCanvasShader(shaderPath) };
        return new(sprite, texture, sheet, material);
    }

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
