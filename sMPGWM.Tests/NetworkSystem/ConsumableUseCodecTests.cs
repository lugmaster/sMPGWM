using System.Buffers.Binary;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class ConsumableUseCodecTests
{
    private readonly Guid _session = Guid.NewGuid();
    private GameplayCatalogues _data = null!;
    private AcceptedConsumableUse _use;

    [OneTimeSetUp]
    public void Prepare()
    {
        _data = GameplayTestData.Load();
        _use = new(_session, 90, 1, 123, 456, _data.Items.GetIndexById("repair_drone"), new(120.5f, -300));
    }

    [Test]
    public void FullBatchFitsThePacketBudgetAndReusesStorage()
    {
        var uses = new AcceptedConsumableUse[ConsumableUseCodec.MaxEvents];
        var decoded = new AcceptedConsumableUse[uses.Length];
        var bytes = new byte[ConsumableUseCodec.HeaderBytes + uses.Length * ConsumableUseCodec.EventBytes];
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(1200));
        for (var i = 0; i < uses.Length; i++)
            uses[i] = _use with { Sequence = i + 1, Target = i == 0 ? _use.Caster : _use.Target };
        uses[1] = uses[1] with { ItemIndex = _data.Items.GetIndexById("health_kit"), Target = _use.Caster };
        ConsumableUseCodec.EncodeInto(_session, uses, bytes, _data);
        Assert.That(ConsumableUseCodec.TryDecode(bytes, _session, decoded, _data, out var count), Is.True);
        var valid = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            ConsumableUseCodec.EncodeInto(_session, uses, bytes, _data);
            valid &= ConsumableUseCodec.TryDecode(bytes, _session, decoded, _data, out count) && count == uses.Length;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(allocated, Is.Zero);
        Assert.That(decoded, Is.EqualTo(uses));
    }

    [Test]
    public void RejectsWrongSessionMalformedRowsNonConsumablesAndKitsTargetingOtherShips()
    {
        var kit = _data.Items.GetIndexById("weapon_kit");
        var bytes = new byte[ConsumableUseCodec.HeaderBytes + ConsumableUseCodec.EventBytes * 2];
        var decoded = new AcceptedConsumableUse[2];
        ConsumableUseCodec.EncodeInto(_session, [_use, _use with { Sequence = 2 }], bytes, _data);
        Assert.That(ConsumableUseCodec.TryDecode(bytes, Guid.NewGuid(), decoded, _data, out _), Is.False);
        Assert.That(ConsumableUseCodec.TryDecode(bytes.AsSpan(0, bytes.Length - 1), _session, decoded, _data, out _), Is.False);
        Assert.That(ConsumableUseCodec.TryDecode(bytes, _session, decoded.AsSpan(0, 1), _data, out _), Is.False);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(bytes.Length - 12), kit);
        Assert.That(ConsumableUseCodec.TryDecode(bytes, _session, decoded, _data, out var count), Is.False);
        Assert.That(count, Is.Zero);
        foreach (var row in new[]
        {
            _use with { Session = Guid.Empty },
            _use with { Sequence = 0 },
            _use with { Tick = -1 },
            _use with { Caster = 0 },
            _use with { Target = -1 },
            _use with { ItemIndex = _data.Items.All.Count },
            _use with { ItemIndex = -1 },
            _use with { ItemIndex = _data.Items.GetIndexById("hazardous_rocket_launcher_mk1") },
            _use with { ItemIndex = kit },
            _use with { Origin = new(float.NaN, 0) }
        }) Assert.That(ConsumableUseCodec.IsValid(row, _data), Is.False);
    }
}
