using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class AreaSnapshotCodecTests
{
    private readonly Guid _session = Guid.NewGuid();
    private readonly string _caster = Guid.NewGuid().ToString("N");
    private GameplayCatalogues _data = null!;
    private TemporaryArea _area;
    private readonly TemporaryArea[] _decoded = new TemporaryArea[GameWorld.MaximumAreas];

    [OneTimeSetUp]
    public void Prepare()
    {
        _data = GameplayTestData.Load();
        _area = new(7, _data.Effects.GetIndexById("psionic_drain"), new Vector2(32, -40), 200, 320, 3, _caster,
            TargetCategories.Enemy | TargetCategories.Neutral) { Ability = _data.AbilityDefinitions.GetById("psionic_drain") };
    }

    private byte[] Packet(params TemporaryArea[] rows)
    {
        var buffer = new byte[AreaSnapshotCodec.HeaderBytes + rows.Length * AreaSnapshotCodec.RowBytes];
        AreaSnapshotCodec.EncodeInto(_session, 20, 64, rows, [], _data, id => id == _caster ? 15 : 99, buffer);
        return buffer;
    }

    private bool Decode(byte[] packet, long tick = 0, long revision = 0) =>
        AreaSnapshotCodec.TryDecode(packet, _session, tick, revision, _data, id => id == 15 ? _caster : null,
            _decoded, [], out _, out _, out _, out _);

    [Test]
    public void FullAndEmptySnapshotsRoundTripWithNumericReferences()
    {
        var rows = new TemporaryArea[GameWorld.MaximumAreas];
        var sources = Enum.GetValues<EffectSource>();
        for (var i = 0; i < rows.Length; i++)
            rows[i] = _area with
            {
                Id = i + 1, CasterId = i == 0 ? null : _caster, SourceId = sources[i % sources.Length]
            };
        var packet = Packet(rows);
        Assert.That(AreaSnapshotCodec.TryDecode(packet, _session, 19, 63, _data, id => id == 15 ? _caster : null,
            _decoded, [], out var tick, out var revision, out var count, out _), Is.True);
        Assert.That(_decoded, Is.EqualTo(rows));
        Assert.That((tick, revision, count), Is.EqualTo((20L, 64L, GameWorld.MaximumAreas)));
        Assert.That(Decode(Packet()), Is.True);
    }

    [Test]
    public void OrbsRoundTripWithCloudsAndRejectInvalidGeometryTimingAndSource()
    {
        var index = _data.AbilityDefinitions.GetIndexById("disruptiveExplosion");
        var orb = new DeployedOrb(9, index, 170, _caster, 3, Vector2.Zero, new(600, 0), 10);
        var decoded = new DeployedOrb[2];
        bool RoundTrip(params DeployedOrb[] orbs)
        {
            var packet = new byte[AreaSnapshotCodec.HeaderBytes + AreaSnapshotCodec.RowBytes + orbs.Length * AreaSnapshotCodec.OrbBytes];
            AreaSnapshotCodec.EncodeInto(_session, 20, 64, [_area], orbs, _data, id => id == _caster ? 15 : 99, packet);
            return AreaSnapshotCodec.TryDecode(packet, _session, 0, 0, _data, id => id == 15 ? _caster : null,
                _decoded, decoded, out _, out _, out var count, out var orbCount) && count == 1 && orbCount == orbs.Length;
        }
        var burst = orb with { Id = 8, DetonationTick = 13, SourceId = EffectSource.Runtime };
        Assert.That(RoundTrip(orb, burst), Is.True);
        Assert.That(decoded, Is.EqualTo(new[] { orb, burst }));
        Assert.That(RoundTrip(orb, orb with { Id = 11 }), Is.False);
        foreach (var invalid in new[]
        {
            orb with { Id = _area.Id }, orb with { Owner = 0 }, orb with { Ability = -1 },
            orb with { Ability = _data.AbilityDefinitions.GetIndexById("psionic_drain") },
            orb with { Destination = new(601, 0) }, orb with { CasterPosition = new(float.NaN, 0) },
            orb with { Faction = -1 }, orb with { CasterId = "unknown" },
            orb with { DetonationTick = 9 }, orb with { LaunchTick = 21 }, orb with { DetonationTick = 21 }
        }) Assert.That(RoundTrip(invalid), Is.False);
    }

    [Test]
    public void RejectsUnknownAreaAbilityAndInvalidSources()
    {
        var index = _data.AbilityDefinitions.GetIndexById("disruptiveExplosion");
        var orb = new DeployedOrb(9, index, 170, _caster, 3, Vector2.Zero, new(600, 0), 10);
        var packet = new byte[AreaSnapshotCodec.HeaderBytes + AreaSnapshotCodec.RowBytes + AreaSnapshotCodec.OrbBytes];
        AreaSnapshotCodec.EncodeInto(_session, 20, 64, [_area], [orb], _data, _ => 15, packet);
        var decoded = new DeployedOrb[1];
        bool Valid() => AreaSnapshotCodec.TryDecode(packet, _session, 0, 0, _data, _ => _caster,
            _decoded, decoded, out _, out _, out _, out _);
        Assert.That(Valid(), Is.True);
        const int areaSource = AreaSnapshotCodec.HeaderBytes + AreaSnapshotCodec.RowBytes - 1;
        packet[areaSource] = (byte)EffectSource.Weapon + 1;
        Assert.That(Valid(), Is.False);
        packet[areaSource] = 0;
        packet[^1] = (byte)EffectSource.Weapon + 1;
        Assert.That(Valid(), Is.False);
        packet[^1] = 0;
        packet.AsSpan(areaSource - sizeof(int), sizeof(int)).Fill(0xff);
        Assert.That(Valid(), Is.False);
    }

    [Test]
    public void RejectsStaleDuplicateUnresolvableAndMalformedSnapshots()
    {
        var valid = Packet(_area);
        Assert.That(Decode(valid, tick: 21), Is.False);
        Assert.That(Decode(valid, revision: 64), Is.False);
        Assert.That(Decode(valid[..^1]), Is.False);
        Assert.That(Decode(Packet(_area, _area)), Is.False);
        foreach (var row in new[]
        {
            _area with { Id = 0 },
            _area with { Effect = -1 },
            _area with { Effect = _data.Effects.GetIndexById("infection") },
            _area with { Deadline = 20 },
            _area with { Deadline = 321 },
            _area with { CasterId = "unknown" },
            _area with { Faction = -1 },
            _area with { AffectedTargets = TargetCategories.None },
            _area with { AffectedTargets = (TargetCategories)16 },
            _area with { Centre = new(float.NaN, 0) },
            _area with { Centre = new(0, float.PositiveInfinity) }
        }) Assert.That(Decode(Packet(row)), Is.False);
        valid[0] ^= 0xff;
        Assert.That(Decode(valid), Is.False);
    }
}
