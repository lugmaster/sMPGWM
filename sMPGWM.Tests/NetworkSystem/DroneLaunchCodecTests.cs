using System.Buffers.Binary;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

public sealed class DroneLaunchCodecTests
{
    private readonly Guid _session = Guid.NewGuid();
    private GameplayCatalogues _data = null!;
    private AcceptedDroneLaunch _launch;

    [OneTimeSetUp]
    public void Prepare()
    {
        _data = GameplayTestData.Load();
        _launch = new(_session, 90, 1, 123, 456, _data.Items.GetIndexById("repair_drone"), new(120.5f, -300));
    }

    [Test]
    public void FullBatchFitsThePacketBudgetAndReusesStorage()
    {
        var launches = new AcceptedDroneLaunch[DroneLaunchCodec.MaxEvents];
        var decoded = new AcceptedDroneLaunch[launches.Length];
        var bytes = new byte[DroneLaunchCodec.HeaderBytes + launches.Length * DroneLaunchCodec.EventBytes];
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(1200));
        for (var i = 0; i < launches.Length; i++)
            launches[i] = _launch with { Sequence = i + 1, Target = i == 0 ? _launch.Caster : _launch.Target };
        DroneLaunchCodec.EncodeInto(_session, launches, bytes, _data);
        Assert.That(DroneLaunchCodec.TryDecode(bytes, _session, decoded, _data, out var count), Is.True);
        var valid = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            DroneLaunchCodec.EncodeInto(_session, launches, bytes, _data);
            valid &= DroneLaunchCodec.TryDecode(bytes, _session, decoded, _data, out count) && count == launches.Length;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(allocated, Is.Zero);
        Assert.That(decoded, Is.EqualTo(launches));
    }

    [Test]
    public void RejectsWrongSessionMalformedRowsAndNonDroneItems()
    {
        var kit = _data.Items.GetIndexById("weapon_kit");
        var bytes = new byte[DroneLaunchCodec.HeaderBytes + DroneLaunchCodec.EventBytes * 2];
        var decoded = new AcceptedDroneLaunch[2];
        DroneLaunchCodec.EncodeInto(_session, [_launch, _launch with { Sequence = 2 }], bytes, _data);
        Assert.That(DroneLaunchCodec.TryDecode(bytes, Guid.NewGuid(), decoded, _data, out _), Is.False);
        Assert.That(DroneLaunchCodec.TryDecode(bytes.AsSpan(0, bytes.Length - 1), _session, decoded, _data, out _), Is.False);
        Assert.That(DroneLaunchCodec.TryDecode(bytes, _session, decoded.AsSpan(0, 1), _data, out _), Is.False);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(bytes.Length - 12), kit);
        Assert.That(DroneLaunchCodec.TryDecode(bytes, _session, decoded, _data, out var count), Is.False);
        Assert.That(count, Is.Zero);
        foreach (var row in new[]
        {
            _launch with { Session = Guid.Empty },
            _launch with { Sequence = 0 },
            _launch with { Tick = -1 },
            _launch with { Caster = 0 },
            _launch with { Target = -1 },
            _launch with { ItemIndex = _data.Items.All.Count },
            _launch with { ItemIndex = -1 },
            _launch with { ItemIndex = kit },
            _launch with { Origin = new(float.NaN, 0) }
        }) Assert.That(DroneLaunchCodec.IsValid(row, _data), Is.False);
    }
}
