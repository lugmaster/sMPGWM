using Godot;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.VfxSystem;

internal sealed class VfxBenchmarkWorkload
{
    private readonly VfxBenchmarkEmitter[] _emitters;
    private readonly ShotPresentationController? _shots;
    private readonly ToolPresentationController? _tools;
    private readonly BaselineShotPresentationController? _oldShots;
    private readonly BaselineToolPresentationController? _oldTools;
    private readonly Guid _session = Guid.NewGuid();
    private readonly int _players;
    private readonly bool _weaponsOnly;
    private long _shotsSubmitted;
    private long _toolsSubmitted;
    public long Spawned
    {
        get { var count = _shotsSubmitted * 4 + _toolsSubmitted; foreach (var emitter in _emitters) count += emitter.Spawned; return count; }
    }
    public long Drops
    {
        get
        {
            long count = 0;
            foreach (var emitter in _emitters) count += emitter.Dropped;
            if (_shots != null)
            {
                for (var i = 0; i < 2; i++) count += _shots.MuzzleMetrics(i).Dropped + _shots.TracerMetrics(i).Dropped + _shots.ImpactMetrics(i).Dropped;
                count += _shots.ShieldMetrics.Dropped + _shots.QueueDrops + _shots.IdentityDrops + _tools!.CapacityDrops;
            }
            if (_oldShots != null)
            {
                for (var i = 0; i < 2; i++) count += _oldShots.MuzzleMetrics(i).Dropped + _oldShots.TracerMetrics(i).Dropped + _oldShots.ImpactMetrics(i).Dropped;
                count += _oldShots.ShieldMetrics.Dropped + _oldShots.QueueDrops + _oldShots.IdentityDrops + _oldTools!.CapacityDrops;
            }
            return count;
        }
    }
    public VfxBenchmarkWorkload(Node parent, string mode, int players, string scenario)
    {
        _players = players;
        _weaponsOnly = scenario == "weapons";
        var emitters = new List<VfxBenchmarkEmitter>();
        var pooled = mode == "pooled";
        if (scenario is "combat" or "weapons")
        {
            if (pooled)
            {
                _shots = new(); parent.AddChild(_shots); _shots.Initialize(VfxAssetProvider.Current); _shots.Clear(0, _session);
                _tools = new(); parent.AddChild(_tools); _tools.Initialize(VfxAssetProvider.Current); _tools.Clear(0, _session);
            }
            else
            {
                _oldShots = new(); parent.AddChild(_oldShots); _oldShots.Initialize(); _oldShots.Clear(0, _session);
                _oldTools = new(); parent.AddChild(_oldTools); _oldTools.Initialize(); _oldTools.Clear(0, _session);
            }
        }
        else
        {
            for (var i = 0; i < 2; i++)
            {
                var profile = VfxAssetProvider.Current.GetWeaponProfile(i);
                emitters.Add(new(parent, pooled, VfxEffectKind.Muzzle, profile.MuzzleDuration, profile.Muzzle, profile.MuzzleFrameEnds, groupRenderer: true));
                emitters.Add(new(parent, pooled, VfxEffectKind.Tracer, profile.TracerDuration, profile.Tracer, groupRenderer: true));
                emitters.Add(new(parent, pooled, VfxEffectKind.Impact, profile.ImpactDuration, profile.Impact, profile.ImpactFrameEnds, groupRenderer: true));
            }
            emitters.Add(new(parent, pooled, VfxEffectKind.Shield, .15, groupRenderer: true));
            emitters.Add(new(parent, pooled, VfxEffectKind.ToolBeam, .2, groupRenderer: true));
        }
        if (_weaponsOnly) { _emitters = []; return; }
        var ship = GameplayDefinitions.Current.Ships.All[0].Explosion!;
        var station = GameplayDefinitions.Current.SpaceStations.All[0].Explosion!;
        foreach (var definition in new[] { ship, station })
            emitters.Add(new(parent, pooled, VfxEffectKind.Explosion, definition.FrameCount / definition.FramesPerSecond,
                texture: VfxAssetProvider.Current.GetExplosion(definition).Texture, explosion: definition, groupRenderer: scenario == "effects"));
        _emitters = emitters.ToArray();
    }
    public void Step(int tick)
    {
        var now = tick / 60d;
        foreach (var emitter in _emitters) emitter.Advance(now);
        _shots?.Advance(tick); _oldShots?.Advance(tick);
        _tools?.Advance(tick, tick); _oldTools?.Advance(tick, tick);
        if (tick % 6 == 0)
        {
            for (var player = 0; player < _players; player++)
            {
                var position = new Vector2(60 + player % 5 * 170, 80 + player / 5 * 260);
                if (_emitters.Length > 2)
                {
                    for (var effect = 0; effect < 7; effect++) _emitters[effect].Spawn(now, position + new Vector2(0, effect * 15));
                }
                else
                {
                    for (var weapon = 0; weapon < 9; weapon++)
                    {
                        var item = (ulong)(player * 9 + weapon + 1);
                        var origin = position + new Vector2(0, weapon * 12);
                        var shot = new AcceptedShot(_session, tick, item, 1, 1, tick / 6, weapon % 2, 0,
                            origin, origin + new Vector2(70, 0), Vector2.Left, true, true);
                        _shots?.Enqueue(shot, local: true); _oldShots?.Enqueue(shot, local: true);
                        _shotsSubmitted++;
                    }
                }
            }
        }
        if (tick % 15 == 0)
        {
            for (var player = 0; player < _players; player++)
            {
                var origin = new Vector2(60 + player % 5 * 170, 200 + player / 5 * 260);
                if (_emitters.Length > 2) _emitters[7].Spawn(now, origin);
                else
                {
                    var pulse = new AcceptedToolPulse(_session, tick, 1, (ulong)(player + 1), tick / 15,
                        player % 2 == 0 ? ToolKind.Mining : ToolKind.Repairing, 0, 12, origin, origin + new Vector2(100, 0));
                    _tools?.Enqueue(pulse, true); _oldTools?.Enqueue(pulse, true); _toolsSubmitted++;
                }
            }
        }
        if (!_weaponsOnly && tick % 30 == 0)
            for (var player = 0; player < _players; player++)
                _emitters[^2].Spawn(now, new Vector2(60 + player % 5 * 170, 150 + player / 5 * 260));
        if (!_weaponsOnly && tick % 60 == 0) _emitters[^1].Spawn(now, new Vector2(450, 300));
        // Consume current-frame requests exactly as the production presentation binding does.
        _shots?.Advance(tick); _oldShots?.Advance(tick);
        _tools?.Advance(tick, tick); _oldTools?.Advance(tick, tick);
    }
}


