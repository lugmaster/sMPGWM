using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Tests;

public sealed class ToolPulseCodecTests
{
    private const int ProfileCount = 3;

    [Test]
    public void PreservesBothKindsProfilesGeometryTimingAndIdentity()
    {
        var session = Guid.NewGuid();
        var mining = new AcceptedToolPulse(session, 123, 3, 89, 7, ToolKind.Mining, 1, 30, new(10, 20), new(310, 20), new(304, 13));
        var repairing = mining with { Kind = ToolKind.Repairing, Profile = 2, Item = 90, DurationTicks = 15,
            Endpoint = new(60, 20), StrokeEnd = new(60, 20) };
        var bytes = new byte[ToolPulseCodec.HeaderBytes + 2 * ToolPulseCodec.EventBytes];
        ToolPulseCodec.EncodeInto(session, [mining, repairing], bytes, ProfileCount);
        var decoded = new AcceptedToolPulse[2];
        Assert.That(ToolPulseCodec.TryDecode(bytes, decoded, ProfileCount, out var identity, out var count), Is.True);
        Assert.That(identity, Is.EqualTo(session));
        Assert.That(count, Is.EqualTo(2));
        Assert.That(decoded, Is.EqualTo(new[] { mining, repairing }));
        Assert.That(ToolPulseCodec.TryDecode(bytes.AsSpan(0, bytes.Length - 1), decoded, ProfileCount, out _, out _), Is.False);
        Assert.That(ToolPulseCodec.TryDecode(bytes, new AcceptedToolPulse[1], ProfileCount, out _, out _), Is.False);
        Assert.That(ToolPulseCodec.TryDecode(bytes, decoded, ProfileCount - 1, out _, out count), Is.False);
        Assert.That(count, Is.Zero);
        Assert.Throws<ArgumentException>(() => ToolPulseCodec.EncodeInto(session, [mining, repairing], bytes, ProfileCount - 1));
    }

    [Test]
    public void MaximumBatchPreservesTheLastProfileAndFitsThePacketBudget()
    {
        var session = Guid.NewGuid();
        var pulses = new AcceptedToolPulse[ToolPulseCodec.MaxEvents];
        for (var i = 0; i < pulses.Length; i++)
            pulses[i] = new(session, 1, 1, 1, i + 1, ToolKind.Mining, 255, 30, Vector2.Zero, Vector2.Right, Vector2.One);
        var bytes = new byte[ToolPulseCodec.HeaderBytes + pulses.Length * ToolPulseCodec.EventBytes];
        ToolPulseCodec.EncodeInto(session, pulses, bytes, 256);
        Assert.That(bytes.Length, Is.EqualTo(1177));
        var decoded = new AcceptedToolPulse[pulses.Length];
        Assert.That(ToolPulseCodec.TryDecode(bytes, decoded, 256, out _, out var count), Is.True);
        Assert.That(count, Is.EqualTo(pulses.Length));
        Assert.That(decoded, Is.EqualTo(pulses));
    }

    [Test]
    public void RejectsInvalidGeometryKindTimingAndIdentity()
    {
        var pulse = new AcceptedToolPulse(Guid.NewGuid(), 1, 1, 1, 1, ToolKind.Mining, 0, 30, Vector2.Zero, Vector2.Right, Vector2.One);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Origin = new(float.NaN, 0) }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Endpoint = new(0, float.PositiveInfinity) }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { StrokeEnd = new(float.NaN, 0) }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Kind = (ToolKind)2 }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Profile = -1 }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Profile = 256 }, 257), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { DurationTicks = 0 }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Session = Guid.Empty }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Shooter = 0 }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Item = 0 }, ProfileCount), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Sequence = 0 }, ProfileCount), Is.False);
    }
}
