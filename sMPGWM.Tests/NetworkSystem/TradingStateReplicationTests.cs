using System.Reflection;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class TradingStateReplicationTests
{
    [Test]
    public void AggregatePublishesFinalCargoWalletAndTraderTogetherAndIgnoresDelayedState()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        Assert.That(fixture.Network.CurrentTrader, Is.Not.Null);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        var observed = 0;
        fixture.TargetPlayer.InventoryController!.Changed += _ =>
        {
            observed++;
            Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(960));
            Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(98));
        };
        using (var trade = fixture.State(1, 1, 960, 1, 98, 5040)) fixture.Apply(trade);
        Assert.That(observed, Is.GreaterThan(0));
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot.Occupied[0].Entity.Count, Is.EqualTo(2));
        using (var renewed = fixture.State(2, 1, 960, 1, 98, 5040)) fixture.Apply(renewed);
        using (var delayed = fixture.State(1, 1, 960, 1, 98, 5040)) fixture.Apply(delayed);
        Assert.That(fixture.Network.CurrentTrader!.Token, Is.EqualTo(2));
    }

    [Test]
    public void ConflictingOrIncompleteAggregateCannotInstallWalletOrTraderChanges()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        using (var conflict = fixture.State(1, 0, 900, 1, 99, 5020)) fixture.Apply(conflict);
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000));
        Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(100));
        using (var malformed = fixture.State(1, 1, 900, 1, 99, 5020))
        {
            malformed[10].AsGodotArray()[7] = new Array();
            fixture.Apply(malformed);
        }
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(1000));
        Assert.That(fixture.Network.CurrentTrader.Revision, Is.Zero);
        Assert.That(fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        using (var unknownItem = fixture.State(1, 1, 900, 1, 99, 5020))
        {
            unknownItem[10].AsGodotArray()[7].AsGodotArray()[0].AsGodotArray()[1] = int.MaxValue;
            fixture.Apply(unknownItem);
        }
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(1000));
        Assert.That(fixture.Network.CurrentTrader.Revision, Is.Zero);
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot.Occupied, Is.Empty);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly GameWorld Source = new() { AuthoritativeItems = true };
        internal readonly GameWorld Target = new();
        internal readonly NetworkManager Network;
        internal PlayerSession SourcePlayer => Source.Players[2];
        internal PlayerSession TargetPlayer => Target.Players[2];
        private readonly int _definition;

        internal Fixture()
        {
            var record = new ShipSpawnRecord(2, Guid.NewGuid().ToString("N"), "fighter", Vector2.Zero, 0, Vector2.Zero);
            Source.Spawn(record); Target.Spawn(record); Target.BindLocalPeer(2);
            TargetPlayer.Account = new CurrencyAccount(1, 1000);
            var station = new SpaceStationInstance(1, 0, 0, Vector2.Zero,
                GameplayDefinitions.Current.SpaceStations.GetById("trading_station"), 0);
            var docking = new StationDockingState(1, 1, 1, 0, StationDockingPhase.Docked, 3000, 0,
                Vector2.Zero, TargetPlayer.ControlGeneration);
            TargetPlayer.ControlledShip!.InstallDockingState(docking, station);
            Network = new NetworkManager { GameWorld = Target };
            var map = (Dictionary<int, string>)typeof(NetworkManager).GetField("_weaponEntityNames",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Network)!;
            map.Add(1, record.EntityId);
            for (var i = 0; i < GameplayDefinitions.Current.Items.All.Count; i++)
                if (GameplayDefinitions.Current.Items.All[i].Id == "iron_ore") { _definition = i; break; }
        }

        internal Array State(long token, long revision, long wallet, long walletRevision, long stock, long traderBalance)
        {
            var items = TradeStateCodec.EncodeItems(SourcePlayer, 1);
            return new Array { 1L, token, revision, traderBalance, 100L, new Array { _definition },
                new Array { stock }, 1L, wallet, walletRevision, items };
        }

        internal void Apply(Array state) => typeof(NetworkManager).GetMethod("ApplyTradingState",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Network, [0L, "", state, false]);

        public void Dispose()
        {
            Network.Free(); Source.Clear(); Target.Clear(); Source.Free(); Target.Free();
        }
    }
}
