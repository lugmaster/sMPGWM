using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AudioSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ExplosionPresentationController : Node2D
{
    private readonly Dictionary<ExplosionDefinition, VfxEffectPool> _byDefinition = new(ReferenceEqualityComparer.Instance);
    private VfxEffectPool[] _pools = [];
    private PositionalSoundPool? _sounds;
    private double _time;
    private bool _initialized;
    public int ActiveEffects { get; private set; }

    public void Initialize(int capacityPerAnimation = 64)
    {
        if (_initialized) throw new InvalidOperationException("Explosion presentation is already initialized.");
        if (capacityPerAnimation <= 0) throw new ArgumentOutOfRangeException(nameof(capacityPerAnimation));
        var animations = VfxAssetProvider.Current.Explosions;
        _pools = new VfxEffectPool[animations.Count];
        for (var i = 0; i < animations.Count; i++)
        {
            var animation = animations[i];
            var definition = animation.Definition;
            var pool = new VfxEffectPool(this, capacityPerAnimation, VfxEffectKind.Explosion,
                definition.FrameCount / definition.FramesPerSecond, texture: animation.Texture,
                explosion: definition, namePrefix: "Explosion" + i + "_", zIndex: 100);
            _pools[i] = pool;
            _byDefinition.Add(definition, pool);
            if (animation.Audio is { } sound)
            {
                _sounds ??= new PositionalSoundPool(this, "ExplosionVoice", AudioSettings.ExplosionsBus);
                _sounds.Bind(pool, sound);
            }
        }
        _initialized = true;
        SetProcess(false);
    }

    public EffectPoolMetrics Metrics(ExplosionDefinition definition) => _byDefinition[definition].Metrics;

    public void Play(Vector2 position, ExplosionDefinition? definition)
    {
        if (!_initialized || definition == null || !IsInsideTree() || !position.IsFinite()) return;
        if (!_byDefinition.TryGetValue(definition, out var pool))
            throw new InvalidOperationException("Explosion animation has not been prepared: " + definition.TexturePath);
        if (pool.Acquire(_time, _time, true, position, 0) == null) return;
        ActiveEffects++;
        SetProcess(true);
    }

    public void Advance(double delta)
    {
        if (!_initialized || !double.IsFinite(delta) || delta < 0) return;
        _time += delta;
        ActiveEffects = 0;
        foreach (var pool in _pools)
        {
            pool.Advance(_time, _time);
            ActiveEffects += pool.ActiveCount;
        }
        if (ActiveEffects == 0) SetProcess(false);
    }

    public void Clear()
    {
        foreach (var pool in _pools) pool?.Clear();
        _sounds?.Clear();
        ActiveEffects = 0;
        _time = 0;
        SetProcess(false);
    }

    public override void _Process(double delta) => Advance(delta);
    public override void _ExitTree() => Clear();
}
