using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ShotPresentationController : Node2D
{
    public const int QueueCapacity = 512;
    public const double TracerDuration = .08;
    public const double ShieldDuration = .15;
    private readonly NodePath _shipVisualPath = new("ShipVisuals");
    private readonly Pending[] _pending = new Pending[QueueCapacity];
    private readonly ShotSequenceWindow _dedup = new();
    private readonly VfxEffectPool[] _pools = new VfxEffectPool[7];
    private readonly AudioStreamPlayer2D[] _voices = new AudioStreamPlayer2D[24];
    private readonly double[] _voiceTicks = new double[24];
    private WeaponPresentationProfile[] _profiles = [];
    private int _pendingCount;
    private long _cutoff = -1;
    private Guid _session;
    private double _localTick;
    private double _remoteTick;
    private bool _initialized;
    public int PendingCount => _pendingCount;
    public int QueueHighWater { get; private set; }
    public long QueueDrops { get; private set; }
    public long AudioDrops { get; private set; }
    public long IdentityDrops => _dedup.CapacityDrops;
    public int ActiveEffects
    {
        get
        {
            var count = 0;
            if (_initialized) for (var i = 0; i < _pools.Length; i++) count += _pools[i].ActiveCount;
            return count;
        }
    }

    public EffectPoolMetrics MuzzleMetrics(int profile) => Metrics(profile, 0);
    public EffectPoolMetrics TracerMetrics(int profile) => Metrics(profile, 1);
    public EffectPoolMetrics ImpactMetrics(int profile) => Metrics(profile, 2);
    public EffectPoolMetrics ShieldMetrics => _initialized ? _pools[6].Metrics : default;
    private EffectPoolMetrics Metrics(int profile, int kind)
    {
        if (profile is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(profile));
        return _initialized ? _pools[profile * 3 + kind].Metrics : default;
    }

    public void Initialize()
    {
        if (_initialized) throw new InvalidOperationException("Weapon presentation is already initialized.");
        _profiles = new WeaponPresentationProfile[WeaponPresentationProfiles.Count];
        for (var i = 0; i < _profiles.Length; i++) _profiles[i] = VfxAssetProvider.Current.GetWeaponProfile(i);
        // ceil(90 weapons * profile rate * lifetime) + one synchronized 90-shot burst, rounded up.
        var capacities = new[] { 192, 224, 416, 128, 128, 224, 320 };
        for (var i = 0; i < _pools.Length; i++)
        {
            var profile = i / 3;
            var kind = i == 6 ? 3 : i % 3;
            var scene = kind switch { 0 => _profiles[profile].Muzzle, 1 => _profiles[profile].Tracer,
                2 => _profiles[profile].Impact, _ => null };
            var ends = kind switch { 0 => _profiles[profile].MuzzleFrameEnds, 2 => _profiles[profile].ImpactFrameEnds, _ => null };
            var duration = kind switch { 0 => _profiles[profile].MuzzleDuration, 1 => TracerDuration,
                2 => _profiles[profile].ImpactDuration, _ => ShieldDuration };
            _pools[i] = new VfxEffectPool(this, capacities[i], (VfxEffectKind)kind, duration,
                scene, ends, namePrefix: "Effect" + i + "_", zIndex: kind == 3 ? 11 : 10);
        }
        for (var i = 0; i < _voices.Length; i++)
        {
            var voice = _voices[i] = new() { Name = "ShotVoice" + i, MaxDistance = 1600, VolumeDb = -16, MaxPolyphony = 1 };
            AddChild(voice);
        }
        _initialized = true;
    }

    public void Enqueue(AcceptedShot shot, ShipController? shooter = null, bool local = false)
    {
        if (!_initialized || shot.Session == Guid.Empty || shot.Tick <= _cutoff || shot.Sequence <= 0 ||
            shot.Item == 0 || shot.Profile is < 0 or > 1 || shot.Muzzle < 0 || !shot.Origin.IsFinite() ||
            !shot.Endpoint.IsFinite() || !shot.Normal.IsFinite() || shot.ShieldContact && !shot.Hit) return;
        if (_session == Guid.Empty) _session = shot.Session;
        if (shot.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (shot.Tick < now - 30 || shot.Tick > now + 120) return;
        if (!_dedup.Remember(shot.Item, shot.Sequence, shot.Tick, Math.Min(_localTick, _remoteTick))) return;
        if (_pendingCount == QueueCapacity) { QueueDrops++; return; }
        _pending[_pendingCount++] = new() { Shot = shot, Shooter = shooter, Local = local };
        QueueHighWater = Math.Max(QueueHighWater, _pendingCount);
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        // Release expired slots before accepting this frame's simultaneous burst.
        for (var i = 0; i < _pools.Length; i++) _pools[i].Advance(_localTick / 60, _remoteTick / 60);
        for (var i = 0; i < _pendingCount;)
        {
            var pending = _pending[i];
            var now = pending.Local ? _localTick : _remoteTick;
            if (pending.Shot.Tick > now) { i++; continue; }
            _pending[i] = _pending[--_pendingCount];
            _pending[_pendingCount] = default;
            if (pending.Shot.Tick > _cutoff && pending.Shot.Tick >= now - 30) Play(pending, now);
        }
    }

    public void Advance(double presentationTick) => Advance(presentationTick, presentationTick);

    private void Play(Pending pending, double now)
    {
        var shot = pending.Shot;
        var direction = shot.Endpoint - shot.Origin;
        var angle = direction.Angle();
        var muzzle = Acquire(_pools[shot.Profile * 3], shot.Tick, now, pending.Local, shot.Origin, angle);
        if (muzzle != null && GodotObject.IsInstanceValid(pending.Shooter))
        {
            var shooter = pending.Shooter!;
            if (shot.Muzzle < shooter.ShipRuntime.WeaponFixturePoints.Count)
            {
                muzzle.Owner = shooter.GetNodeOrNull<Node2D>(_shipVisualPath);
                muzzle.Offset = shooter.ShipRuntime.WeaponFixturePoints[shot.Muzzle];
                _pools[shot.Profile * 3].Refresh(muzzle, now / 60);
            }
        }
        var tracerPool = _pools[shot.Profile * 3 + 1];
        var tracer = Acquire(tracerPool, shot.Tick, now, pending.Local, shot.Origin, angle);
        if (tracer != null)
        {
            tracer.Origin = shot.Origin;
            tracer.Endpoint = shot.Endpoint;
            tracerPool.Refresh(tracer, now / 60);
        }
        if (shot.Hit)
            Acquire(_pools[shot.Profile * 3 + 2], shot.Tick, now, pending.Local, shot.Endpoint, shot.Normal.Angle());
        if (shot.ShieldContact)
            PlayShieldContact(shot.Tick, now, pending.Local, shot.Endpoint, shot.Normal);
        if (now - shot.Tick > 6) return;
        for (var i = 0; i < _voices.Length; i++)
        {
            if (_voices[i].Playing && _voiceTicks[i] > _localTick - 15) continue;
            _voices[i].Stop();
            _voices[i].Stream = _profiles[shot.Profile].Audio;
            _voices[i].GlobalPosition = shot.Origin;
            _voices[i].Play();
            _voiceTicks[i] = _localTick;
            return;
        }
        AudioDrops++;
    }

    private void PlayShieldContact(long tick, double now, bool local, Vector2 position, Vector2 normal) =>
        Acquire(_pools[6], tick, now, local, position, normal.Angle());

    private static VfxEffectInstance? Acquire(VfxEffectPool pool, long startTick, double now, bool local, Vector2 position, float angle) =>
        pool.Acquire(startTick / 60d, now / 60, local, position, angle);

    public void Clear(long cutoffTick, Guid session = default)
    {
        _cutoff = cutoffTick;
        _localTick = _remoteTick = cutoffTick;
        _session = session;
        Array.Clear(_pending);
        _pendingCount = 0;
        _dedup.Clear();
        if (!_initialized) return;
        for (var i = 0; i < _pools.Length; i++) _pools[i].Clear();
        for (var i = 0; i < _voices.Length; i++) { _voices[i].Stop(); _voices[i].Stream = null; _voiceTicks[i] = 0; }
    }

    public override void _ExitTree() => Clear(long.MaxValue);

    internal struct Pending
    {
        public AcceptedShot Shot;
        public ShipController? Shooter;
        public bool Local;
    }

}
