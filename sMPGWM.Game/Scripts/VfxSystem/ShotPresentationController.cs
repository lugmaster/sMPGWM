using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ShotPresentationController : Node2D
{
    public const int QueueCapacity = 512;
    internal const int ShieldCapacity = 320;
    public const double ShieldDuration = .15;
    private const int MaxSoundDelayTicks = 6;
    private readonly NodePath _shipVisualPath = new("ShipVisuals");
    private readonly Pending[] _pending = new Pending[QueueCapacity];
    private readonly (ProjectileEvent Event, ShipController? Shooter, bool Local)[] _flights =
        new (ProjectileEvent, ShipController?, bool)[ProjectilePool.Capacity * 2];
    private readonly ShotSequenceWindow _dedup = new();
    private readonly ShotSequenceWindow _terminations = new();
    private VfxEffectPool?[] _pools = [];
    private PositionalSoundPool _shots = null!;
    private PositionalSoundPool _impacts = null!;
    private VfxAssetProvider _assets = null!;
    private int _pendingCount;
    private int _flightCount;
    private long _cutoff = -1;
    private Guid _session;
    private double _localTick;
    private double _remoteTick;
    private bool _initialized;
    public int PendingCount => _pendingCount + _flightCount;
    public int QueueHighWater { get; private set; }
    public long QueueDrops { get; private set; }
    // TEST-SUPPORT: SHOT-AUDIO-METRICS-1
    // Tests: sMPGWM.Tests.CombatPresentationProfile
    // Tests: sMPGWM.Tests.CombatPresentationTests
    internal SoundPoolMetrics ShotAudioMetrics => _shots?.Metrics ?? default;
    // TEST-SUPPORT: IMPACT-AUDIO-METRICS-1
    // Tests: sMPGWM.Tests.CombatPresentationProfile
    // Tests: sMPGWM.Tests.CombatPresentationTests
    // Tests: sMPGWM.Tests.ExplosionPresentationTests
    internal SoundPoolMetrics ImpactAudioMetrics => _impacts?.Metrics ?? default;
    // TEST-SUPPORT: COMBAT-AUDIO-POOLS-1
    // Tests: sMPGWM.Tests.CombatAudioProbe
    // Tests: sMPGWM.Tests.CombatPresentationTests
    internal (PositionalSoundPool Weapons, PositionalSoundPool Impacts) AudioPools => (_shots, _impacts);
    public long IdentityDrops => _dedup.CapacityDrops + _terminations.CapacityDrops;
    public event Action<Vector2, ExplosionDefinition>? ExplosionRequested;
    internal event Action<long, int, float>? TurretFired;
    internal event Action<ShieldImpact>? ShieldHit;
    public int ActiveEffects
    {
        get
        {
            var count = 0;
            if (_initialized) for (var i = 0; i < _pools.Length; i++) count += _pools[i]?.ActiveCount ?? 0;
            return count;
        }
    }

    public EffectPoolMetrics MuzzleMetrics(int profile) => Metrics(profile, 0);
    public EffectPoolMetrics TracerMetrics(int profile) => Metrics(profile, 1);
    public EffectPoolMetrics ProjectileMetrics(int profile) => Metrics(profile, 1, projectile: true);
    public EffectPoolMetrics ImpactMetrics(int profile) => Metrics(profile, 2);
    public EffectPoolMetrics ShieldMetrics => _initialized ? _pools[^1]!.Metrics : default;
    private EffectPoolMetrics Metrics(int profile, int kind, bool projectile = false)
    {
        if (!_initialized) return default;
        if ((uint)profile >= _assets.WeaponProfileCount) throw new ArgumentOutOfRangeException(nameof(profile));
        if (kind == 1 && projectile != (_assets.GetWeaponProfile(profile).Projectile != null)) return default;
        return _pools[profile * 3 + kind]?.Metrics ?? default;
    }

    public void Initialize(VfxAssetProvider assets)
    {
        if (_initialized) throw new InvalidOperationException("Weapon presentation is already initialized.");
        _assets = assets;
        _pools = new VfxEffectPool?[assets.WeaponProfileCount * 3 + 1];
        for (var i = 0; i < assets.WeaponProfileCount; i++)
        {
            var profile = assets.GetWeaponProfile(i);
            var first = i * 3;
            _pools[first] = new(this, profile.Definition.MuzzleCapacity, VfxEffectKind.Muzzle, profile.MuzzleDuration,
                profile.Muzzle, namePrefix: $"Effect{first}_");
            _pools[first + 1] = profile.Projectile != null
                ? new(this, profile.Definition.ProjectileCapacity, VfxEffectKind.Projectile, profile.Projectile.Duration,
                    profile.Projectile, namePrefix: $"Effect{first + 1}_")
                : new(this, profile.Definition.TracerCapacity, VfxEffectKind.Tracer, profile.TracerDuration,
                    profile.Tracer, namePrefix: $"Effect{first + 1}_");
            if (profile.Impact != null)
                _pools[first + 2] = new(this, profile.Definition.ImpactCapacity, VfxEffectKind.Impact, profile.ImpactDuration,
                    profile.Impact, namePrefix: $"Effect{first + 2}_");
        }
        _pools[^1] = new(this, ShieldCapacity, VfxEffectKind.Shield, ShieldDuration, namePrefix: $"Effect{_pools.Length - 1}_", zIndex: 11);
        _shots = new(this, "ShotVoice", AudioSettings.WeaponsBus, combineDistant: true);
        _impacts = new(this, "ImpactVoice", AudioSettings.ImpactsBus, combineDistant: true);
        _initialized = true;
    }

    public void Enqueue(AcceptedShot shot, ShipController? shooter = null, bool local = false)
    {
        if (!_initialized || shot.Session == Guid.Empty || shot.Tick <= _cutoff || shot.Sequence <= 0 ||
            shot.Item == 0 || (uint)shot.Profile >= _assets.WeaponProfileCount || shot.Muzzle < 0 || !shot.Origin.IsFinite() ||
            !shot.Endpoint.IsFinite() || !shot.Normal.IsFinite() || shot.ShieldContact && !shot.Hit ||
            _assets.GetWeaponProfile(shot.Profile).Tracer == null) return;
        if (_session == Guid.Empty) _session = shot.Session;
        if (shot.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (shot.Tick < now - 30 || shot.Tick > now + 120) return;
        if (!_dedup.Remember(shot.Item, shot.Sequence, shot.Tick, Math.Min(_localTick, _remoteTick))) return;
        if (_pendingCount == QueueCapacity) { QueueDrops++; return; }
        _pending[_pendingCount++] = new() { Shot = shot, Shooter = shooter, Local = local };
        QueueHighWater = Math.Max(QueueHighWater, PendingCount);
    }

    public void EnqueueProjectile(ProjectileEvent flight, ShipController? shooter = null, bool local = false)
    {
        var baseline = flight.Kind == ProjectileEventKind.Baseline;
        if (!_initialized || !NetworkSystem.ProjectileEventCodec.IsValid(flight, _assets.WeaponProfileCount) ||
            (baseline ? flight.Tick > _cutoff : flight.Tick <= _cutoff) ||
            _assets.GetWeaponProfile(flight.Profile).Projectile == null) return;
        if (_session == Guid.Empty) _session = flight.Session;
        if (flight.Session != _session) return;
        if (flight.Kind != ProjectileEventKind.Correction)
        {
            var launch = baseline || flight.Kind == ProjectileEventKind.Launch;
            var now = Math.Min(_localTick, _remoteTick);
            var window = launch ? _dedup : _terminations;
            if (!window.Remember(flight.Item, flight.Sequence, baseline ? _cutoff : flight.Tick, now)) return;
            if (!launch) _dedup.Remember(flight.Item, flight.Sequence, flight.Tick, now);
        }
        if (_flightCount == _flights.Length) { QueueDrops++; return; }
        _flights[_flightCount++] = (flight, shooter, local);
        QueueHighWater = Math.Max(QueueHighWater, PendingCount);
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        // Release expired slots before accepting this frame's simultaneous burst.
        var localSeconds = _localTick * SimulationTiming.DeltaSeconds;
        var remoteSeconds = _remoteTick * SimulationTiming.DeltaSeconds;
        for (var i = 0; i < _pools.Length; i++) _pools[i]?.Advance(localSeconds, remoteSeconds);
        for (var i = 0; i < _pendingCount;)
        {
            var pending = _pending[i];
            var now = pending.Local ? _localTick : _remoteTick;
            if (pending.Shot.Tick > now) { i++; continue; }
            _pending[i] = _pending[--_pendingCount];
            _pending[_pendingCount] = default;
            if (pending.Shot.Tick > _cutoff && pending.Shot.Tick >= now - 30) Play(pending, now);
        }
        var remaining = 0;
        for (var i = 0; i < _flightCount; i++)
        {
            var (flight, shooter, local) = _flights[i];
            var now = local ? _localTick : _remoteTick;
            if (flight.Tick > now) _flights[remaining++] = _flights[i];
            else PlayProjectile(flight, shooter, local, now);
        }
        if (remaining < _flightCount) Array.Clear(_flights, remaining, _flightCount - remaining);
        _flightCount = remaining;
    }

    public void Advance(double presentationTick) => Advance(presentationTick, presentationTick);

    private void Play(Pending pending, double now)
    {
        var shot = pending.Shot;
        var direction = shot.Endpoint - shot.Origin;
        var angle = direction.Angle();
        if (shot.IsTurret && direction != Vector2.Zero &&
            (now - shot.Tick) * SimulationTiming.DeltaSeconds < _assets.GetWeaponProfile(shot.Profile).MuzzleDuration)
            TurretFired?.Invoke(shot.TurretOwner, shot.TurretIndex, angle);
        PlayLaunch(shot.Profile, shot.Muzzle, shot.Tick, now, pending.Local, shot.Origin, angle, pending.Shooter);
        var tracerPool = _pools[shot.Profile * 3 + 1]!;
        var tracer = Acquire(tracerPool, shot.Tick, now, pending.Local, shot.Origin, angle);
        if (tracer != null)
        {
            tracer.Origin = shot.Origin;
            tracer.Endpoint = shot.Endpoint;
            tracerPool.Refresh(tracer, now * SimulationTiming.DeltaSeconds);
        }
        if (shot.Hit) PlayImpact(shot.Profile, shot.Tick, now, pending.Local, shot.Endpoint, shot.Normal,
            shot.ShieldContact, shot.ShieldImpact, shot.TargetContact);
    }

    private void PlayProjectile(in ProjectileEvent flight, ShipController? shooter, bool local, double now)
    {
        var pool = _pools[flight.Profile * 3 + 1]!;
        if (flight.Kind is ProjectileEventKind.Impact or ProjectileEventKind.Expire)
        {
            pool.EndProjectile(flight.Item, flight.Sequence);
            if (flight.Kind == ProjectileEventKind.Impact)
                PlayImpact(flight.Profile, flight.Tick, now, local, flight.Position, flight.Normal,
                    flight.ShieldContact, flight.ShieldImpact, flight.TargetContact);
            return;
        }
        var angle = flight.Velocity.Angle();
        if (flight.Kind == ProjectileEventKind.Launch)
            PlayLaunch(flight.Profile, flight.Muzzle, flight.Tick, now, local, flight.Origin, angle, shooter, flight.IsAbility);
        var duration = flight.DurationTicks * SimulationTiming.DeltaSeconds;
        var start = flight.Tick * SimulationTiming.DeltaSeconds;
        var seconds = now * SimulationTiming.DeltaSeconds;
        VfxEffectInstance? dummy;
        if (flight.Kind == ProjectileEventKind.Correction)
        {
            dummy = pool.FindProjectile(flight.Item, flight.Sequence);
            if (dummy == null || start <= dummy.StartSeconds) return;
            // A shooter may have left since launch. Keep the sprite on its original timeline.
            seconds = (dummy.Local ? _localTick : _remoteTick) * SimulationTiming.DeltaSeconds;
            if (seconds - start >= duration) return;
            dummy.StartSeconds = start;
            dummy.Duration = duration;
            dummy.Origin = flight.Origin;
            dummy.Node.GlobalRotation = angle;
        }
        else
        {
            dummy = pool.Acquire(start, seconds, local, flight.Origin, angle, duration);
            if (dummy == null) return;
            dummy.ProjectileItem = flight.Item;
            dummy.ProjectileSequence = flight.Sequence;
        }
        dummy.Endpoint = flight.Origin + flight.Velocity * (float)duration;
        pool.Refresh(dummy, seconds);
    }

    private void PlayLaunch(int profile, int fixture, long tick, double now, bool local, Vector2 origin, float angle,
        ShipController? shooter, bool ability = false)
    {
        var pool = _pools[profile * 3]!;
        var muzzle = Acquire(pool, tick, now, local, origin, angle);
        if (!ability && muzzle != null && GodotObject.IsInstanceValid(shooter) && fixture < shooter!.ShipRuntime.WeaponFixturePoints.Count)
        {
            muzzle.Owner = shooter.GetNodeOrNull<Node2D>(_shipVisualPath);
            muzzle.Offset = shooter.ShipRuntime.WeaponFixturePoints[fixture];
            pool.Refresh(muzzle, now * SimulationTiming.DeltaSeconds);
        }
        if (now - tick > MaxSoundDelayTicks) return;
        var weapon = _assets.GetWeaponProfile(profile);
        _shots.Play(weapon.FireSound, origin, _localTick,
            ability ? AudioSettings.AbilitiesBus : null, local, weapon.FireGainDb);
    }

    private void PlayImpact(int profile, double tick, double now, bool local, Vector2 position, Vector2 normal,
        bool shield, ShieldImpact impact, bool targetContact)
    {
        var weapon = _assets.GetWeaponProfile(profile);
        if (now - tick <= MaxSoundDelayTicks)
        {
            var bus = local && targetContact ? AudioSettings.TargetHitsBus :
                weapon.ImpactExplosion == null ? AudioSettings.ImpactsBus : AudioSettings.ExplosionsBus;
            _impacts.Play(shield ? weapon.ShieldImpactSound : weapon.MetalImpactSound, position, _localTick,
                bus, local, weapon.ImpactGainDb);
        }
        // A late projectile confirmation still starts a fresh impact animation.
        var visualTick = weapon.Projectile == null ? tick : now;
        if (weapon.ImpactExplosion is { } explosion)
            ExplosionRequested?.Invoke(position, explosion);
        else
            Acquire(_pools[profile * 3 + 2]!, visualTick, now, local, position, normal.Angle());
        if (!shield) return;
        Acquire(_pools[^1]!, visualTick, now, local, position, normal.Angle());
        if (impact.Entity > 0) ShieldHit?.Invoke(impact);
    }

    private static VfxEffectInstance? Acquire(VfxEffectPool pool, double startTick, double now, bool local, Vector2 position, float angle) =>
        pool.Acquire(startTick * SimulationTiming.DeltaSeconds, now * SimulationTiming.DeltaSeconds, local, position, angle);

    public void Clear(long cutoffTick, Guid session = default)
    {
        _cutoff = cutoffTick;
        _localTick = _remoteTick = cutoffTick;
        _session = session;
        Array.Clear(_pending);
        Array.Clear(_flights, 0, _flightCount);
        _flightCount = 0;
        _pendingCount = 0;
        _dedup.Clear();
        _terminations.Clear();
        if (!_initialized) return;
        for (var i = 0; i < _pools.Length; i++) _pools[i]?.Clear();
        _shots.Clear();
        _impacts.Clear();
    }

    public override void _ExitTree() => Clear(long.MaxValue);

    internal struct Pending
    {
        public AcceptedShot Shot;
        public ShipController? Shooter;
        public bool Local;
    }

}
