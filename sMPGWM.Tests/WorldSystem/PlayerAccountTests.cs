using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class PlayerAccountTests
{
    private string _clientPath = null!;

    [SetUp]
    public void SetUp() => _clientPath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    [TearDown]
    public void TearDown() => File.Delete(_clientPath);

    private string Identity(GameWorld world) => LanReconnectCredentials.AccountKey(
        LanReconnectCredentials.ForWorld(_clientPath, Guid.ParseExact(world.EconomyWorldIdentity, "N")));

    [Test]
    public void SpentAccountSurvivesShipReplacementAndNewPeerReconnectWithoutAnotherGrant()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            world.EnrollPlayer(2, Identity(world));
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
            world.Loadout = new DevelopmentLoadout();
            world.EnrollPlayer(7, Identity(world));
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
    public void RestoredAccountRequiresTheSameClientIdentityEvenIfThePeerIdIsReused()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            var identity = Identity(world);
            world.EnrollPlayer(2, identity);
            Spawn(world, 2);
            var account = world.Players[2].Account!;
            var transfer = new CurrencyTransferService(world.ItemStore);
            Assert.That(transfer.Transfer(account, world.CreateTraderAccount(0), 123), Is.True);
            world.Despawn(2);
            var originalWorld = world.EconomyWorldIdentity;
            var saved = world.CaptureState(0, 0);
            world.Clear();
            world.RestoreState(saved);

            Assert.That(world.EconomyWorldIdentity, Is.EqualTo(originalWorld));
            world.EnrollPlayer(2, LanReconnectCredentials.AccountKey(Convert.FromHexString(identity[4..])));
            Spawn(world, 2);
            Assert.That(world.Players[2].Account!.RuntimeId, Is.Not.EqualTo(account.RuntimeId));
            Assert.That(world.Players[2].Account!.Balance, Is.EqualTo(1000));

            world.EnrollPlayer(7, Identity(world));
            Spawn(world, 7);
            var recovered = world.Players[7].Account!;
            Assert.That(recovered.RuntimeId, Is.EqualTo(account.RuntimeId));
            Assert.That(recovered.Balance, Is.EqualTo(877));
            Assert.That(recovered.Revision, Is.EqualTo(account.Revision));
            Assert.Throws<InvalidOperationException>(() => world.EnrollPlayer(8, identity));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void AccountsRejectDuplicateLiveBindingsAndConflictingPeerIdentity()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            var first = Identity(world);
            var second = LanReconnectCredentials.AccountKey(new byte[32]);
            world.EnrollPlayer(2, first);
            Assert.DoesNotThrow(() => world.EnrollPlayer(2, first));
            Assert.Throws<InvalidOperationException>(() => world.EnrollPlayer(3, first));
            Assert.Throws<InvalidOperationException>(() => world.EnrollPlayer(2, second));
            world.EnrollPlayer(3, second);
            Spawn(world, 2); Spawn(world, 3);
            Assert.That(world.Players[3].Account, Is.Not.SameAs(world.Players[2].Account));
            Assert.That(world.Players[3].Account!.RuntimeId, Is.Not.EqualTo(world.Players[2].Account!.RuntimeId));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void NewWorldAssignsANewAccountToTheSameLanClient()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            var oldWorld = world.EconomyWorldIdentity;
            var identity = Identity(world);
            world.EnrollPlayer(2, identity);
            Spawn(world, 2);
            var oldAccount = world.Players[2].Account;
            world.Clear();
            Assert.That(world.EconomyWorldIdentity, Is.Not.EqualTo(oldWorld));
            var freshIdentity = Identity(world);
            Assert.That(freshIdentity, Is.Not.EqualTo(identity));
            world.EnrollPlayer(2, freshIdentity);
            Spawn(world, 2);
            Assert.That(world.Players[2].Account, Is.Not.SameAs(oldAccount));
            Assert.That(world.Players[2].Account!.Balance, Is.EqualTo(1000));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static void Spawn(GameWorld world, int peer) => world.Spawn(new ShipSpawnRecord(peer,
        Guid.NewGuid().ToString("N"), "fighter", new Vector2(peer * 1000, 0), 0, Vector2.Zero));
}
