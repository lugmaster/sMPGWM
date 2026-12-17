using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

public sealed class PlayerSpawnPolicyTests
{
    [Test]
    public void SpawnGridWrapsAfterTheLastColumnAndRejectsNegativeIndices()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlayerSpawnPolicy.Position(-1));
        Assert.That(PlayerSpawnPolicy.Position(0), Is.EqualTo(new Vector2(PlayerSpawnPolicy.MinColumnX, 360)));
        Assert.That(PlayerSpawnPolicy.Position(3), Is.EqualTo(new Vector2(PlayerSpawnPolicy.MaxColumnX, 360)));
        Assert.That(PlayerSpawnPolicy.Position(4), Is.EqualTo(new Vector2(640, 500)));
        Assert.That(PlayerSpawnPolicy.Position(1000), Is.EqualTo(new Vector2(640, 35360)));
    }
}
