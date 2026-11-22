using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.MovementSystem;

public sealed class FixtureInputWireTests
{
    [TestCase(FixtureKind.Weapons)]
    [TestCase(FixtureKind.Tools)]
    public void FixtureAndHeldFireSurviveCommandRoundTrip(FixtureKind fixture)
    {
        var input = new ShipInputState(Vector2.Zero, 0, false, false, false, true, 3, 9) { ActiveFixture = fixture };
        var commands = new[] { new MovementCommand(30, input) };
        var bytes = new byte[MovementWire.CommandHeaderBytes + MovementWire.CommandBytes];
        var destination = new MovementCommand[1];
        MovementWire.CommandsInto(Guid.NewGuid(), 1, 1, commands, bytes);
        Assert.That(MovementWire.ReadCommands(bytes, destination, out _, out _, out _, out var count), Is.True);
        Assert.That(count, Is.EqualTo(1));
        Assert.That(destination[0].Input, Is.EqualTo(input));
        bytes[MovementWire.CommandHeaderBytes + 20] |= 32;
        Assert.That(MovementWire.ReadCommands(bytes, destination, out _, out _, out _, out _), Is.False);
    }

    [Test]
    public void UnknownFixtureIsNotValidInput() =>
        Assert.That(MovementWire.Valid(default(ShipInputState) with { ActiveFixture = (FixtureKind)2 }), Is.False);
}
