using System.Reflection;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;
using PlayerController = sMPGWM.Scripts.PlayerControllerSystem.PlayerController;
using StatBar = sMPGWM.Scripts.UtilitySystem.UiComponents.StatBar;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class PlayerStatsPanelTests
{
    [Test]
    public void FractionalBarChangesKeepProgressWithoutAllocatingIdenticalLabels()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var bar = HudProvider.CreateStatBar();
        root.AddChild(bar);
        try
        {
            var progress = bar.GetNode<ProgressBar>("%ProgressBar");
            var label = bar.GetNode<Label>("%ValueLabel");
            progress.Step = 0;
            bar.Setup(10.1, 100);
            for (var i = 0; i < 100; i++) bar.Setup(10.1 + i % 20 * .01, 100);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) bar.Setup(10.1 + i % 20 * .01, 100);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
            Assert.That(label.Text, Is.EqualTo("10/100"));
            Assert.That(progress.Value, Is.EqualTo(10.29).Within(1e-9));
            bar.Setup(10.5, 100.5);
            Assert.That(label.Text, Is.EqualTo("11/101"));
        }
        finally { bar.Free(); }
    }

    [Test]
    public void ChangingBarLabelsAllocateOnlyTheirFormattedText()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var bar = HudProvider.CreateStatBar();
        root.AddChild(bar);
        try
        {
            for (var i = 0; i < 100; i++) bar.Setup(100 + i % 100, 1000);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) bar.Setup(100 + i % 100, 1000);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            before = GC.GetAllocatedBytesForCurrentThread();
            var formattedLength = 0;
            for (var i = 0; i < 1000; i++) formattedLength += $"{100d + i % 100:0}/{1000d:0}".Length;
            var textAllocated = GC.GetAllocatedBytesForCurrentThread() - before;
            TestContext.Out.WriteLine($"Changing HUD labels: {allocated} bytes/1000; string formatting control: {textAllocated} bytes/1000.");
            Assert.That(formattedLength, Is.EqualTo(8000));
            Assert.That(allocated, Is.EqualTo(textAllocated));
            Assert.That(bar.GetNode<Label>("%ValueLabel").Text, Is.EqualTo("199/1000"));
        }
        finally { bar.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ShieldTracksBindingMutationReplicationReplacementAndDisposal(bool bindBeforeReady)
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var parent = new Node2D();
        root.AddChild(parent);
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        parent.AddChild(canvas);
        using var items = new ShipItemTestContext();
        using var transfers = new InventoryEquipmentTransferService(items.InventoryController, items.EquipmentController);
        using var runtime = new AbilityRuntime(GameplayTestData.Load());
        var player = new PlayerController();
        player.Initialize(canvas, transfers, _ => { }, parent);
        parent.AddChild(player);
        var world = new GameWorld();
        parent.AddChild(world);
        var network = new NetworkManager { GameWorld = world, AbilityRuntime = runtime };
        var panel = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_stats_panel.tscn").Instantiate<PlayerStatsPanel>();
        try
        {
            world.BindLocalPeer(1);
            world.ApproveSpawn(1, new("fighter"));
            var owner = world.Players[1];
            owner.Account = new sMPGWM.Scripts.EconomySystem.CurrencyAccount(1, 9007199254740993);
            var ship = owner.ControlledShip!;
            ship.ShipRuntime.ApplyTestStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 3000, 0, 0, 0) { HealthCapacity = ship.Definition.Health }, 0);
            ship.ShipRuntime.InitializeResources();
            ship.ShipRuntime.SetShieldCurrent(28);
            if (bindBeforeReady) panel.Bind(network);
            parent.AddChild(panel);
            if (!bindBeforeReady) panel.Bind(network);
            Assert.That(panel.GetNode<Label>("%GridContainer/Currency/Value").Text, Is.EqualTo("9007199254740993"));
            var bar = panel.GetNode<StatBar>("%BarContainer/ShieldBar");
            var value = bar.GetNode<Label>("%ValueLabel");
            var progress = bar.GetNode<ProgressBar>("%ProgressBar");
            var healthBar = panel.GetNode<StatBar>("%BarContainer/HealthBar");
            var healthValue = healthBar.GetNode<Label>("%ValueLabel");
            var healthProgress = healthBar.GetNode<ProgressBar>("%ProgressBar");
            Assert.That(panel.GetNode<Container>("%BarContainer").GetChildCount(), Is.EqualTo(3));
            Assert.That(panel.GetNode<Container>("%GridContainer").GetChildCount(), Is.EqualTo(5));
            Assert.That(healthBar.Title, Is.EqualTo("Health"));
            Assert.That(healthValue.Text, Is.EqualTo("150/150"));
            Assert.That(healthProgress.Value, Is.EqualTo(150));
            Assert.That(healthProgress.MaxValue, Is.EqualTo(150));
            Assert.That(bar.Title, Is.EqualTo("Shield"));
            Assert.That(value.Text, Is.EqualTo("28/100"));
            Assert.That(progress.Value, Is.EqualTo(28));
            Assert.That(progress.MaxValue, Is.EqualTo(100));

            ship.ShipRuntime.SetShieldCurrent(18);
            ship.ShipRuntime.SetHealthCurrent(82);
            panel._Process(1d / 60);
            Assert.That(value.Text, Is.EqualTo("18/100"));
            Assert.That(healthValue.Text, Is.EqualTo("82/150"));
            Assert.That(runtime.Execute(ship.ShipRuntime, runtime.GameplayCatalogues.Effects.GetById("shieldCapacityBoost"),
                1, runtime.NextIdentity(), ship.EntityId, 0), Is.EqualTo(AbilityActivationResult.Accepted));
            ship.ShipRuntime.PublishChanges();
            panel._Process(1d / 60);
            Assert.That(value.Text, Is.EqualTo("18/150"));
            Assert.That(healthValue.Text, Is.EqualTo("82/150"));
            Assert.That(progress.MaxValue, Is.EqualTo(150));

            var authoritative = ShipRuntimeFixture.WithShield(100, 40);
            authoritative.Confirm(20, 125, Array.Empty<BehaviourInstance>(), 0, Array.Empty<string>(), authoritative.ResolvedShipStats with { ShieldCapacity = 160, HealthCapacity = 150 }, 0, false, true, 0, 0, 1, false, 100, authoritative.InstalledShipConfiguration);
            var entityNames = (SessionEntityRegistry)typeof(NetworkManager).GetField("_entityRegistry", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(network)!;
            entityNames.Register(1, ship.EntityId);
            var stateRow = GameplaySnapshotCodec.Encode(ship.EntityId, authoritative.CaptureForSync());
            stateRow[0] = 1;
            var snapshot = new Godot.Collections.Array { stateRow };
            var apply = typeof(NetworkManager).GetMethod("ApplyGameplay", BindingFlags.Instance | BindingFlags.NonPublic)!;
            using var missing = new Godot.Collections.Array();
            Assert.That(apply.Invoke(network, new object[] { missing, true }), Is.False);
            using var unknown = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), authoritative.CaptureForSync()) };
            Assert.That(apply.Invoke(network, new object[] { unknown, true }), Is.False);
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(18));
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(82));
            Assert.That(apply.Invoke(network, new object[] { snapshot, true }), Is.True);
            Assert.That(apply.Invoke(network, new object[] { snapshot, false }), Is.True);
            panel._Process(1d / 60);
            Assert.That(value.Text, Is.EqualTo("125/160"));
            Assert.That(healthValue.Text, Is.EqualTo("100/150"));
            Assert.That(healthProgress.Value, Is.EqualTo(100));
            Assert.That(healthProgress.MaxValue, Is.EqualTo(150));
            Assert.That(progress.Value, Is.EqualTo(125));
            Assert.That(progress.MaxValue, Is.EqualTo(160));
            var displayedText = value.Text;
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 120; i++) panel._Process(1d / 60);
            var idleBytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.That(value.Text, Is.EqualTo(displayedText));
            TestContext.Out.WriteLine($"Unchanged stats HUD: 120 frames, {idleBytes} managed bytes");
            Assert.That(idleBytes, Is.Zero);

            panel.Bind(null);
            Assert.That(panel.GetNode<Label>("%GridContainer/Currency/Value").Text, Is.EqualTo("..."));
            Assert.That(healthValue.Text, Is.EqualTo("0/0"));
            Assert.That(value.Text, Is.EqualTo("0/0"));
            ship.ShipRuntime.SetShieldCurrent(9);
            ship.ShipRuntime.SetHealthCurrent(35);
            panel._Process(1d / 60);
            Assert.That(value.Text, Is.EqualTo("0/0"));
            panel.Bind(network);
            Assert.That(value.Text, Is.EqualTo("9/160"));
            Assert.That(healthValue.Text, Is.EqualTo("35/150"));
            parent.RemoveChild(panel);
            Assert.That(healthValue.Text, Is.EqualTo("0/0"));
            Assert.That(value.Text, Is.EqualTo("0/0"));
            parent.AddChild(panel);
            Assert.That(healthValue.Text, Is.EqualTo("0/0"));
            panel._Process(1d / 60);
            Assert.That(value.Text, Is.EqualTo("0/0"));
            panel.Bind(network);
            owner.AssignShip(null);
            panel._Process(1d / 60);
            Assert.That(panel.GetNode<Label>("%GridContainer/Currency/Value").Text, Is.EqualTo("9007199254740993"));
            Assert.That(value.Text, Is.EqualTo("0/0"));
            Assert.That(progress.Value, Is.Zero);
            Assert.That(progress.MaxValue, Is.Zero);
            Assert.That(healthValue.Text, Is.EqualTo("0/0"));
            Assert.That(healthProgress.Value, Is.Zero);
            Assert.That(healthProgress.MaxValue, Is.Zero);
            panel.Free();
            ship.ShipRuntime.SetShieldCurrent(11);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(panel)) panel.Free();
            player.Shutdown();
            network.Free();
            parent.Free();
        }
    }
}

