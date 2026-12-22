using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AudioSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ExplosionPresentationController : Node2D
{
    internal const int CapacityPerAnimation = 64;
    private readonly Dictionary<ExplosionDefinition, (VfxEffectPool Pool, PreparedSoundEffect? Sound)> _byDefinition =
        new(ReferenceEqualityComparer.Instance);
    private VfxEffectPool[] _pools = [];
    private PositionalSoundPool? _sounds;
    private double _time;
    private bool _initialized;
    public int ActiveEffects { get; private set; }
    // TEST-SUPPORT: EXPLOSION-AUDIO-METRICS-1
    // Tests: sMPGWM.Tests.ExplosionPresentationTests
    internal SoundPoolMetrics AudioMetrics => _sounds?.Metrics ?? default;

    public void Initialize(int capacityPerAnimation = CapacityPerAnimation)
    {
        if (_initialized) throw new InvalidOperationException("Explosion presentation is already initialized.");
        if (capacityPerAnimation is <= 0 or > CapacityPerAnimation)
            throw new ArgumentOutOfRangeException(nameof(capacityPerAnimation));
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
            _byDefinition.Add(definition, (pool, animation.Audio));
            if (animation.Audio != null)
                _sounds ??= new PositionalSoundPool(this, "ExplosionVoice", AudioSettings.ExplosionsBus);
        }
        _initialized = true;
        SetProcess(false);
    }

    public EffectPoolMetrics Metrics(ExplosionDefinition definition) => _byDefinition[definition].Pool.Metrics;

    public void Play(Vector2 position, ExplosionDefinition? definition) => Present(position, definition, true);

    // The weapon chooses the shield or hull impact sound.
    internal void PlayImpact(Vector2 position, ExplosionDefinition definition) => Present(position, definition, false);

    private void Present(Vector2 position, ExplosionDefinition? definition, bool playSound)
    {
        if (!_initialized || definition == null || !IsInsideTree() || !position.IsFinite()) return;
        if (!_byDefinition.TryGetValue(definition, out var animation))
            throw new InvalidOperationException("Explosion animation has not been prepared: " + definition.TexturePath);
        if (animation.Pool.Acquire(_time, _time, true, position, 0) == null) return;
        if (playSound && animation.Sound != null) _sounds!.Play(animation.Sound, position);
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
