using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolPresentationController : Node2D
{
    public const int Capacity = 192;
    private VfxEffectPool[] _pools = [];
    private PositionalSoundPool? _sounds;
    private readonly (ShipController? Ship, AudioStreamPlayer2D Voice, int Profile, bool Local, long Start, long End)[]
        _miners = new (ShipController?, AudioStreamPlayer2D, int, bool, long, long)[MovementWire.MaxPlayers];
    private VfxAssetProvider _assets = null!;
    private readonly NetworkSystem.ShotSequenceWindow _sequences = new();
    private Guid _session;
    private double _localTick, _remoteTick;
    private bool _initialized;
    public long CapacityDrops
    {
        get
        {
            long drops = 0;
            foreach (var pool in _pools) drops += pool.Metrics.Dropped;
            return drops;
        }
    }

    public int ActiveCount
    {
        get
        {
            var count = 0;
            foreach (var pool in _pools) count += pool.ActiveCount;
            return count;
        }
    }

    public EffectPoolMetrics Metrics(int profile) => _pools[profile].Metrics;

    public void Initialize(VfxAssetProvider assets)
    {
        if (_initialized) throw new InvalidOperationException("Tool presentation already initialized.");
        _assets = assets;
        _pools = new VfxEffectPool[assets.ToolProfileCount];
        for (var i = 0; i < _pools.Length; i++)
        {
            var profile = assets.GetToolProfile(i);
            var pool = _pools[i] = new(this, Capacity, VfxEffectKind.ToolBeam, 1,
                namePrefix: $"ToolEffect{i}_", toolProfile: profile);
            if (profile.Audio is not { } sound) continue;
            _sounds ??= new PositionalSoundPool(this, "ToolVoice", AudioSettings.AbilitiesBus);
            _sounds.Bind(pool, sound);
        }
        for (var i = 0; i < _miners.Length; i++)
            _miners[i].Voice = PositionalSoundPool.CreateVoice(this, "MiningVoice" + i, AudioSettings.AbilitiesBus);
        _initialized = true;
    }

    public void Enqueue(AcceptedToolPulse pulse, bool local, ShipController? ship = null)
    {
        if (!_initialized || !ToolPulseCodec.IsValid(pulse, _pools.Length) || pulse.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (now >= pulse.Tick + pulse.DurationTicks ||
            !_sequences.Accept(pulse.Session, pulse.Item, pulse.Sequence, pulse.Tick, (long)now)) return;
        var pool = _pools[pulse.Profile];
        var seconds = now * SimulationTiming.DeltaSeconds;
        var effect = pool.Acquire(pulse.Tick * SimulationTiming.DeltaSeconds, seconds, local, pulse.Origin,
            (pulse.Endpoint - pulse.Origin).Angle(), pulse.DurationTicks * SimulationTiming.DeltaSeconds);
        if (effect == null) return;
        if (pulse.Kind == ToolKind.Mining && ship != null)
        {
            effect.Owner = ship;
            TrackMiner(ship, pulse, local);
        }
        ((ToolBeamEffect)effect.Node).SetPulse(pulse);
        pool.Refresh(effect, seconds);
    }

    private void TrackMiner(ShipController ship, in AcceptedToolPulse pulse, bool local)
    {
        var free = -1;
        for (var i = 0; i < _miners.Length; i++)
        {
            ref var miner = ref _miners[i];
            if (miner.Ship == null && free < 0) free = i;
            if (!ReferenceEquals(miner.Ship, ship)) continue;
            if (miner.Profile == pulse.Profile)
            {
                miner.End = Math.Max(miner.End, pulse.Tick + pulse.DurationTicks);
                return;
            }
            StopMiner(i);
            free = i;
            break;
        }
        if (free >= 0)
            _miners[free] = (ship, _miners[free].Voice, pulse.Profile, local, pulse.Tick, pulse.Tick + pulse.DurationTicks);
    }

    private void AdvanceMining()
    {
        for (var i = 0; i < _miners.Length; i++)
        {
            ref var miner = ref _miners[i];
            if (miner.Ship is not { } ship) continue;
            var now = miner.Local ? _localTick : _remoteTick;
            // Unreliable pulses can arrive before the gameplay delta that starts the tool.
            if (!IsInstanceValid(ship) || !ship.IsStationaryForMining || !ship.ShipRuntime.MiningActive &&
                (ship.ShipRuntime.AuthoritativeTick >= miner.Start || now >= miner.End))
            {
                StopMiner(i);
                continue;
            }
            if (now < miner.Start || miner.Voice.Playing || _assets.GetToolProfile(miner.Profile).MiningLoop is not { } loop)
                continue;
            PositionalSoundPool.Start(miner.Voice, loop, ship.GlobalTransform * ship.ShipRuntime.ToolFixturePoint);
        }
    }

    private void StopMiner(int index)
    {
        ref var miner = ref _miners[index];
        if (miner.Ship == null) return;
        _pools[miner.Profile].ReleaseOwnedBy(miner.Ship);
        miner.Ship = null;
        miner.Voice.Stop();
        miner.Voice.Stream = null;
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        var localSeconds = _localTick * SimulationTiming.DeltaSeconds;
        var remoteSeconds = _remoteTick * SimulationTiming.DeltaSeconds;
        AdvanceMining();
        foreach (var pool in _pools) pool.Advance(localSeconds, remoteSeconds);
    }

    public void Clear(long cutoff, Guid session)
    {
        _session = session;
        _localTick = _remoteTick = cutoff;
        _sequences.Clear(session, cutoff);
        if (!_initialized) return;
        for (var i = 0; i < _miners.Length; i++) StopMiner(i);
        foreach (var pool in _pools) pool.Clear();
        _sounds?.Clear();
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
