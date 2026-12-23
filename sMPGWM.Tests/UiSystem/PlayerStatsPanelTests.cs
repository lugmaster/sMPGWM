using System.Reflection;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;
using PlayerController = sMPGWM.Scripts.PlayerControllerSystem.PlayerController;
using StatBar = sMPGWM.Scripts.UtilitySystem.UiComponents.StatBar;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class PlayerStatsPanelTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void EmptyShieldCountsDownThenBrieflyShowsActualRecharge(bool disrupted)
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, new("fighter"));
        var state = world.LocalParticipant!.ControlledShip!.ShipRuntime;
        state.ApplyTestStats(new(0, 0, 0, 0, 0, 0, 0, 100, 10, 20, 3400, 1, 0, 0)
            { HealthCapacity = state.Health.Capacity }, 0);
        state.InitializeResources();
        state.SetShieldCurrent(100);
        var network = new NetworkManager { GameWorld = world };
        var panel = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_stats_panel.tscn").Instantiate<PlayerStatsPanel>();
        world.AddChild(panel);
        try
        {
            panel.Bind(network);
            var shield = panel.GetNode<StatBar>("%BarContainer/ShieldBar");
            var value = shield.GetNode<Label>("%ValueLabel");
            var progress = shield.GetNode<ProgressBar>("%ProgressBar");
            var background = progress.GetThemeStylebox("background");
            state.SetShieldCurrent(0);
            panel._Process(0);
            var warning = (StyleBoxFlat)progress.GetThemeStylebox("background");
            Assert.That(warning.BorderWidthTop, Is.Positive);
            Assert.That(warning.BorderColor.R, Is.GreaterThan(warning.BorderColor.G));
            Assert.That(panel.GetNode<ProgressBar>("%BarContainer/HealthBar/ProgressBar").GetThemeStylebox("background"),
                Is.SameAs(background));
            Assert.That(value.Text, Is.EqualTo("Downtime(3,4s)"));
            var deadline = state.ShieldDowntimeDeadline;
            state.AdvanceResources(deadline - 1);
            panel._Process(0);
            Assert.That(value.Text, Is.EqualTo("Downtime(0,1s)"));
            Assert.That(progress.GetThemeStylebox("background"), Is.SameAs(warning));

            var start = deadline;
            if (disrupted)
            {
                var condition = GameplayDefinitions.Current.Conditions.GetById("disrupted");
                state.SetCondition(condition, true);
                state.AdvanceResources(deadline);
                panel._Process(0);
                Assert.That(value.Text, Is.EqualTo("0/100"));
                Assert.That(progress.GetThemeStylebox("background"), Is.SameAs(background));
                start += 2 * SimulationTiming.StepsPerSecond;
                state.SetCondition(condition, false);
            }
            for (var i = 0; i < SimulationTiming.StepsPerSecond; i++)
            {
                state.AdvanceResources(start + i);
                panel._Process(0);
                Assert.That(value.Text, Is.EqualTo("Recharging"));
            }
            Assert.That(progress.GetThemeStylebox("background"), Is.SameAs(background));
            Assert.That(progress.Value, Is.EqualTo(20).Within(.01));
            Assert.That(shield.GetTooltip(), Does.Contain("Regeneration   20/s").And.Contain("Energy per point   0"));
            state.AdvanceResources(start + SimulationTiming.StepsPerSecond);
            panel._Process(0);
            Assert.That(value.Text, Is.EqualTo("20/100"));
            state.SetShieldCurrent(0);
            panel._Process(0);
            Assert.That(progress.GetThemeStylebox("background"), Is.SameAs(warning));
            state.ApplyTestStats(state.BaseStats with { EnergyConsumption = 1 }, 0);
            state.AdvanceResources(state.ShieldDowntimeDeadline);
            panel._Process(0);
            Assert.That(value.Text, Is.EqualTo("0/100"));
            Assert.That(shield.GetTooltip(), Does.Contain("Waiting for an energy surplus"));
            state.ApplyTestStats(state.BaseStats with { EnergyConsumption = 0 }, 0);
            state.AdvanceResources(state.AuthoritativeTick + 1);
            panel._Process(0);
            Assert.That(shield.GetTooltip(), Does.Contain("Regeneration   10/s").And.Not.Contain("Recovery"));
            panel.Bind(null);
            Assert.That(progress.GetThemeStylebox("background"), Is.SameAs(background));
            Assert.That(value.Text, Is.EqualTo("0/0"));
        }
        finally
        {
            panel.Free();
            network.Free();
        }
    }

    [Test]
    public void HoverDetailsTrackFlightArmorRechargeAndNetEnergy()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, new("fighter"));
        var ship = world.LocalParticipant!.ControlledShip!;
        var state = ship.ShipRuntime;
        state.ApplyTestStats(new(200, 320, 1, 50, 80, 10, 100, 100, 20, 40, 3000, 25, 20, 100)
            { HealthCapacity = ship.Definition.Health, AfterBurnerEnergyConsumption = 3, EnergyPerShieldPoint = 1 },
            state.InstalledShipConfiguration.BatteryIdentity);
        state.InitializeResources();
        state.SetShieldCurrent(100);
        ship.Velocity = new Vector2(30, 40);
        var network = new NetworkManager { GameWorld = world };
        var panel = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_stats_panel.tscn").Instantiate<PlayerStatsPanel>();
        world.AddChild(panel);
        try
        {
            panel.Bind(network);
            var shield = panel.GetNode<StatBar>("%BarContainer/ShieldBar");
            var energy = panel.GetNode<StatBar>("%BarContainer/EnergyBar");
            var grid = panel.GetNode<GridContainer>("%GridContainer");
            var speed = grid.GetChild<IconWithLabel>(0);
            var armor = grid.GetChild<IconWithLabel>(1);
            var balance = grid.GetChild<IconWithLabel>(2);
            Assert.That(speed.GetTooltip(), Does.Contain("50 units/s").And.Contain("200 units/s").And.Contain("320 units/s (inactive)"));
            Assert.That(armor.GetNode<Label>("Value").Text, Is.EqualTo("50%"));
            Assert.That(armor.GetTooltip(), Does.Contain("100").And.Contain("50%").And.Contain("penetration"));
            Assert.That(energy.GetTooltip(), Does.Contain("+5/s"));
            Assert.That(balance.GetNode<Label>("Value").Text, Is.EqualTo("+5 /s"));
            var speedPopup = (Label)speed._MakeCustomTooltip(speed.GetTooltip());
            var shieldPopup = (Label)shield._MakeCustomTooltip(shield.GetTooltip());
            world.AddChild(speedPopup);
            world.AddChild(shieldPopup);

            state.SetAfterburner(true);
            ship.SetInput(new(Vector2.Right, 0, false, true, false, false));
            ship.Simulate(SimulationTiming.DeltaSeconds);
            Assert.That(state.SetShieldCurrent(0), Is.True);
            panel._Process(0);
            Assert.That(speedPopup.Text, Does.Contain("320 units/s (active)"));
            Assert.That(speedPopup.Text, Is.EqualTo(speed.GetTooltip()));
            Assert.That(energy.GetTooltip(), Does.Contain("+2/s"));
            Assert.That(balance.GetNode<Label>("Value").Text, Is.EqualTo("+2 /s"));
            Assert.That(shieldPopup.Text, Does.Contain("Regeneration   0/s").And.Contain("paused during downtime"));

            state.AdvanceResources(state.ShieldDowntimeDeadline);
            panel._Process(0);
            Assert.That(shieldPopup.Text, Does.Contain("Regeneration   40/s").And.Contain("Energy per point   0")
                .And.Contain("Current energy use   0/s").And.Contain("Recovery"));
            Assert.That(energy.GetTooltip(), Does.Contain("+2/s"));
            state.SetStationDocking(true, true, null);
            panel._Process(0);
            Assert.That(energy.GetTooltip(), Does.Contain("+25/s"));
            state.SetShieldCurrent(100);
            panel._Process(0);
            Assert.That(shieldPopup.Text, Does.Contain("Regeneration   20/s").And.Contain("Current energy use   0/s"));
            Assert.That(energy.GetTooltip(), Does.Contain("+25/s"));
            panel.Bind(null);
            Assert.That(speedPopup.Text, Does.Not.Contain("320"));
            Assert.That(shieldPopup.Text, Does.Contain("No shield generator"));
            Assert.That(armor.GetNode<Label>("Value").Text, Is.EqualTo("0%"));
        }
        finally
        {
            panel.Free();
            network.Free();
        }
    }

    [TestCase("plasma_mk1", "-15")]
    [TestCase("vulcan_mk1", "+5")]
    public void NetEnergyIncludesSustainedShotCostUntilFireIsReleased(string weapon, string firingRate)
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, new("fighter"));
        var ship = world.LocalParticipant!.ControlledShip!;
        var equipment = ship.EquipmentController;
        var slot = equipment.FindSlot("weapon_1");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, weapon);
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], []);
        var state = ship.ShipRuntime;
        state.ApplyTestStats(state.BaseStats with { EnergyProduction = 25, EnergyConsumption = 20 },
            state.InstalledShipConfiguration.BatteryIdentity);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var session = Guid.NewGuid();
        using var weapons = new WeaponSimulation(world, abilities) { Session = () => session, EntityIndex = _ => 1 };
        var network = new NetworkManager { GameWorld = world };
        var panel = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_stats_panel.tscn").Instantiate<PlayerStatsPanel>();
        world.AddChild(panel);
        try
        {
            ship.SetInput(new() { FireMask = 1, WeaponRevision = equipment.Revision });
            panel.Bind(network);
            var rate = panel.GetNode<GridContainer>("%GridContainer").GetChild<IconWithLabel>(2).GetNode<Label>("Value");
            var energy = panel.GetNode<StatBar>("%BarContainer/EnergyBar");
            Assert.That(rate.Text, Is.EqualTo("+5 /s"));

            // Plasma Mk1 draws 5 energy per shot at 4 shots per second.
            for (var tick = 0; tick < SimulationTiming.StepsPerSecond; tick++)
            {
                state.AdvanceResources(tick);
                weapons.Step(tick, _ => true);
                panel._Process(0);
                Assert.That(rate.Text, Is.EqualTo(firingRate + " /s"));
            }
            Assert.That(weapons.AcceptedCount, Is.GreaterThan(1));
            Assert.That(energy.GetTooltip(), Does.Contain(firingRate + "/s"));

            ship.SetInput(default);
            panel._Process(0);
            Assert.That(rate.Text, Is.EqualTo("+5 /s"));
            Assert.That(energy.GetTooltip(), Does.Contain("+5/s"));
        }
        finally
        {
            panel.Free();
            network.Free();
        }
    }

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
            var ship = owner.ControlledShip!;
            ship.ShipRuntime.ApplyTestStats(new(0, 0, 0, 0, 0, 0, 0, 100, 20, 40, 3000, 0, 0, 0) { HealthCapacity = ship.Definition.Health }, 0);
            ship.ShipRuntime.InitializeResources();
            ship.ShipRuntime.SetShieldCurrent(28);
            if (bindBeforeReady) panel.Bind(network);
            parent.AddChild(panel);
            if (!bindBeforeReady) panel.Bind(network);
            var bar = panel.GetNode<StatBar>("%BarContainer/ShieldBar");
            var value = bar.GetNode<Label>("%ValueLabel");
            var progress = bar.GetNode<ProgressBar>("%ProgressBar");
            var healthBar = panel.GetNode<StatBar>("%BarContainer/HealthBar");
            var healthValue = healthBar.GetNode<Label>("%ValueLabel");
            var healthProgress = healthBar.GetNode<ProgressBar>("%ProgressBar");
            Assert.That(panel.GetNode<Container>("%BarContainer").GetChildCount(), Is.EqualTo(3));
            var grid = panel.GetNode<GridContainer>("%GridContainer");
            Assert.That(grid.GetChildCount(), Is.EqualTo(3));
            Assert.That(grid.GetChild<Control>(2).GetTooltip(), Is.EqualTo("Energy per second\nEnergy produced minus ongoing consumption."));
            Assert.That(healthBar.GetTooltip(), Does.Contain("0 HP/s"));
            Assert.That(bar.GetTooltip(), Does.Contain("20/s"));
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
            Assert.That(bar.GetTooltip(), Does.Contain("20/s"));
            Assert.That(healthValue.Text, Is.EqualTo("82/150"));
            Assert.That(progress.MaxValue, Is.EqualTo(150));

            var authoritative = ShipRuntimeFixture.WithShield(100, 40);
            authoritative.Confirm(20, 125, Array.Empty<BehaviourInstance>(), 0, Array.Empty<string>(),
                authoritative.ResolvedShipStats with { ShieldCapacity = 160, HealthCapacity = 150, ShieldRegenerationPerSecond = 24 },
                0, false, true, 0, 0, 1, false, 100, authoritative.InstalledShipConfiguration);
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
            Assert.That(bar.GetTooltip(), Does.Contain("24/s"));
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
            Assert.That(idleBytes, Is.Zero);

            panel.Bind(null);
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

