using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class PlayerAccountTests
{
    [Test]
    public void SpentAccountSurvivesShipReplacementAndNewPeerReconnectWithoutAnotherGrant()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            var identity = world.ResolveLanAccount("", out var credential);
            world.EnrollPlayer(2, identity);
            Spawn(world, 2);
            var account = world.Players[2].Account!;
            Assert.That(account.Balance, Is.EqualTo(1000));
            var sink = world.CreateTraderAccount(0);
            Assert.That(new CurrencyTransferService(world.ItemStore).Transfer(account, sink, account.Balance), Is.True);
            Assert.That(account.Balance, Is.Zero);
            world.DestroyEntity(world.Players[2].ControlledShip!.EntityId);
            Assert.That(world.Players[2].Account, Is.SameAs(account));
            Assert.That(world.Players[2].ControlledShip, Is.Null);
            world.Despawn(2);
            var recovered = world.ResolveLanAccount(credential, out var repeatedCredential);
            Assert.That(repeatedCredential, Is.EqualTo(credential));
            world.Loadout = new DevelopmentLoadout();
            world.EnrollPlayer(7, recovered);
            Spawn(world, 7);
            Assert.Multiple(() =>
            {
                Assert.That(world.Players[7].Account, Is.SameAs(account));
                Assert.That(world.Players[7].Account!.Balance, Is.Zero);
                Assert.That(world.Players[7].Account!.Revision, Is.EqualTo(1));
            });
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void AccountsRejectDuplicateLiveBindingsAndConflictingPeerIdentity()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            var first = world.ResolveLanAccount("", out _);
            var second = world.ResolveLanAccount("", out _);
            world.EnrollPlayer(2, first);
            Assert.DoesNotThrow(() => world.EnrollPlayer(2, first));
            Assert.Throws<InvalidOperationException>(() => world.EnrollPlayer(3, first));
            Assert.Throws<InvalidOperationException>(() => world.EnrollPlayer(2, second));
            world.EnrollPlayer(3, second);
            Spawn(world, 2); Spawn(world, 3);
            Assert.That(world.Players[3].Account, Is.Not.SameAs(world.Players[2].Account));
            Assert.That(world.Players[3].Account!.RuntimeId, Is.Not.EqualTo(world.Players[2].Account!.RuntimeId));
            Assert.Throws<InvalidOperationException>(() => world.ResolveLanAccount(new string('F', 64), out _));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WorldEndDiscardsCredentialsAndAccountsAndNewWorldGrantsAgain()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        var other = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            var oldWorld = world.EconomyWorldIdentity;
            var identity = world.ResolveLanAccount("", out var credential);
            world.EnrollPlayer(2, identity);
            Spawn(world, 2);
            var oldAccount = world.Players[2].Account;
            Assert.Throws<InvalidOperationException>(() => other.ResolveLanAccount(credential, out _));
            world.Clear();
            Assert.That(world.EconomyWorldIdentity, Is.Not.EqualTo(oldWorld));
            Assert.Throws<InvalidOperationException>(() => world.ResolveLanAccount(credential, out _));
            var freshIdentity = world.ResolveLanAccount("", out _);
            world.EnrollPlayer(2, freshIdentity);
            Spawn(world, 2);
            Assert.That(world.Players[2].Account, Is.Not.SameAs(oldAccount));
            Assert.That(world.Players[2].Account!.Balance, Is.EqualTo(1000));
        }
        finally { world.Clear(); world.Free(); other.Clear(); other.Free(); }
    }

    private static void Spawn(GameWorld world, int peer) => world.Spawn(new ShipSpawnRecord(peer,
        Guid.NewGuid().ToString("N"), "fighter", new Vector2(peer * 1000, 0), 0, Vector2.Zero));
}
