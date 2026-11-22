using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Tests;

public sealed class ToolPulseCodecTests
{
    [Test]
    public void PreservesBothKindsGeometryTimingAndIdentity()
    {
        var session = Guid.NewGuid();
        var mining = new AcceptedToolPulse(session, 123, 3, 89, 7, ToolKind.Mining, 30, new(10, 20), new(310, 20));
        var repairing = mining with { Kind = ToolKind.Repairing, Item = 90, DurationTicks = 15, Endpoint = new(60, 20) };
        var bytes = new byte[ToolPulseCodec.HeaderBytes + 2 * ToolPulseCodec.EventBytes];
        ToolPulseCodec.EncodeInto(session, 4, [mining, repairing], bytes);
        var decoded = new AcceptedToolPulse[2];
        Assert.That(ToolPulseCodec.TryDecode(bytes, decoded, out var identity, out var batch, out var count), Is.True);
        Assert.That(identity, Is.EqualTo(session));
        Assert.That(batch, Is.EqualTo(4));
        Assert.That(count, Is.EqualTo(2));
        Assert.That(decoded, Is.EqualTo(new[] { mining, repairing }));
        Assert.That(ToolPulseCodec.TryDecode(bytes.AsSpan(0, bytes.Length - 1), decoded, out _, out _, out _), Is.False);
        Assert.That(ToolPulseCodec.TryDecode(bytes, new AcceptedToolPulse[1], out _, out _, out _), Is.False);
    }

    [Test]
    public void RejectsInvalidGeometryKindTimingAndIdentity()
    {
        var pulse = new AcceptedToolPulse(Guid.NewGuid(), 1, 1, 1, 1, ToolKind.Mining, 30, Vector2.Zero, Vector2.Right);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Origin = new(float.NaN, 0) }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Endpoint = new(0, float.PositiveInfinity) }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Kind = (ToolKind)2 }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { DurationTicks = 0 }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Session = Guid.Empty }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Shooter = 0 }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Item = 0 }), Is.False);
        Assert.That(ToolPulseCodec.IsValid(pulse with { Sequence = 0 }), Is.False);
    }
}
