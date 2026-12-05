using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

public sealed class PlayerSpawnPolicyTests
{
    [TestCase(0, 640, 360)]
    [TestCase(3, 1060, 360)]
    [TestCase(4, 640, 500)]
    [TestCase(1000, 640, 35360)]
    public void SharedSpawnPolicyPreservesColumnsAndLaterRows(int index, float x, float y)
    {
        Assert.That(PlayerSpawnPolicy.Position(index), Is.EqualTo(new Vector2(x, y)));
        Assert.That(PlayerSpawnPolicy.Position(index).X, Is.InRange(PlayerSpawnPolicy.MinColumnX, PlayerSpawnPolicy.MaxColumnX));
    }

    [Test]
    public void NegativeSpawnIndexIsRejected() => Assert.Throws<ArgumentOutOfRangeException>(() => PlayerSpawnPolicy.Position(-1));
}
