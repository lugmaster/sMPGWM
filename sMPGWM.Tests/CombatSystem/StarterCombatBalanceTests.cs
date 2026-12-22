using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests.CombatSystem;

public sealed class StarterCombatBalanceTests
{
    private GameplayCatalogues _data = null!;

    [OneTimeSetUp]
    public void LoadCatalogue() => _data = GameplayTestData.Load();

    [Test]
    public void FighterEngagesInsideLaserRangeButOutsideVulcanRange()
    {
        var fighter = _data.Ships.GetById("alien_fighter").Enemy!;
        var vulcan = (WeaponItemDefinition)_data.Items.GetById("vulcan_mk1");
        var laser = (WeaponItemDefinition)_data.Items.GetById("laser_mk1");
        Assert.That(vulcan.Range, Is.GreaterThan(fighter.Weapon.Range).And.LessThan(fighter.EngagementRange));
        Assert.That(laser.Range, Is.GreaterThan(fighter.EngagementRange).And.LessThan(fighter.RetreatRange));
    }

    [TestCase(180)]
    [TestCase(260)]
    [TestCase(340)]
    public void CenteredVulcanSpreadFitsAHeadOnFighter(int distance)
    {
        var muzzles = _data.Ships.GetById(PlayerStartupData.Create().ShipId).Presentation.WeaponFixturePoints;
        var hull = _data.Ships.GetById("alien_fighter").Presentation.ColliderPoints;
        var weapon = (WeaponItemDefinition)_data.Items.GetById("vulcan_mk1");
        var halfSpread = weapon.SpreadDegrees * Math.PI / 360;
        foreach (var muzzle in muzzles)
        {
            // A head-on fighter faces left. Its continuous silhouette must span the whole firing cone.
            var minimum = double.PositiveInfinity;
            var maximum = double.NegativeInfinity;
            foreach (var vertex in hull)
            {
                var angle = Math.Atan2(-vertex.Y - muzzle.Y, distance - vertex.X - muzzle.X);
                minimum = Math.Min(minimum, angle);
                maximum = Math.Max(maximum, angle);
            }
            Assert.That(minimum, Is.LessThan(-halfSpread));
            Assert.That(maximum, Is.GreaterThan(halfSpread));
        }
    }

    [Test]
    public void OneUninterruptedMagazineKillsAFullyChargedFighter()
    {
        var weapon = (WeaponItemDefinition)_data.Items.GetById("vulcan_mk1");
        var magazine = ((AmmunitionSupplyDefinition)weapon.Supply).AmmoCapacity;
        var fight = Fight(1);
        Assert.That(fight.Survivors, Is.Zero);
        Assert.That(fight.Shots, Is.InRange(magazine - 5, magazine));
    }

    [Test]
    public void TwoFightersLeaveMostOfTheHullEvenWithOneMissInFour()
    {
        var fight = Fight(2, missEvery: 4, blockDelay: SimulationTiming.StepsPerSecond / 4);
        Assert.That(fight.Survivors, Is.Zero);
        Assert.That(fight.HullFraction, Is.GreaterThan(.75));
    }

    [Test]
    public void ThreeFightersRequireAccurateFireAndTimelyBlocks()
    {
        var perfect = Fight(3);
        Assert.That(perfect.Survivors, Is.Zero);
        Assert.That(perfect.HullFraction, Is.GreaterThan(0).And.LessThan(.35));
        Assert.That(Fight(3, missEvery: 20).HullFraction, Is.Zero);
        Assert.That(Fight(3, blockDelay: SimulationTiming.StepsPerSecond / 2).HullFraction, Is.Zero);
    }

    [Test]
    public void FourFightersOverwhelmEvenPerfectFire()
    {
        var fight = Fight(4);
        Assert.That(fight.HullFraction, Is.Zero);
        Assert.That(fight.Survivors, Is.GreaterThanOrEqualTo(2));
    }

    private (int Survivors, double HullFraction, long Shots) Fight(int count, int missEvery = 0, int blockDelay = 0)
    {
        var ship = _data.Ships.GetById(PlayerStartupData.Create().ShipId);
        using var player = new ShipRuntime(ship);
        using var abilities = new AbilityRuntime(_data);
        var slots = EquipmentSlotDefinition.Defaults;
        var items = new ItemEntity?[slots.Count];
        ItemEntity? primary = null, shield = null;
        foreach (var entry in _data.Loadouts.GetById("starter").Equipment)
        {
            var item = new ItemEntity(ItemEntityId.Create(), _data.Items.GetById(entry.ItemId), 1);
            for (var i = 0; i < slots.Count; i++)
                if (slots[i].Key == entry.Slot) items[i] = item;
            if (entry.Slot == "weapon_1") primary = item;
            if (entry.Slot == "shield_generator") shield = item;
        }
        var stats = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, items, slots);
        player.ApplyConfiguration(stats with { HealthCapacity = ship.Health }, InstalledShipConfiguration.FromEquipment(items));
        player.InitializeResources();
        Assert.That(primary!.DefinitionId, Is.EqualTo("vulcan_mk1"));
        Assert.That(shield!.GetAbility(0).AbilityId, Is.EqualTo("shieldBlock"));
        var weapon = (WeaponItemDefinition)primary.ItemDefinition;
        var vulcan = new ShipWeaponController.Binding(primary, weapon, player.ResolveWeaponValues(weapon), primary.WeaponExecutionPlan!, 1);
        var enemy = _data.Ships.GetById("alien_fighter");
        var fighters = new ShipRuntime[count];
        var lasers = new ShipWeaponController.Binding[count];
        try
        {
            for (var i = 0; i < count; i++)
            {
                fighters[i] = new ShipRuntime(enemy);
                fighters[i].InitializeResources();
                fighters[i].SetEnemyCombat(true);
                lasers[i] = fighters[i].BindEnemyWeapon(enemy.Enemy!.Weapon);
            }

            // Fixed range, no dodging. Focus fire and block during reloads.
            const int reaction = SimulationTiming.StepsPerSecond / 4;
            var target = 0;
            for (var tick = 0; tick < 60 * SimulationTiming.StepsPerSecond; tick++)
            {
                if (tick == vulcan.State.ReloadDeadlineTick) player.StopShieldBlock();
                else if (vulcan.State.IsReloading && tick >= vulcan.State.ReloadStartTick + blockDelay &&
                    !player.IsBlocking && player.ShieldProtectionAvailable && player.Energy.Current == player.Energy.Capacity)
                {
                    var result = abilities.ActivateEntry(shield.GetAbility(0), new(player, player, 0), tick,
                        (long)shield.Id.Value, shield, 0);
                    Assert.That(result, Is.EqualTo(AbilityActivationResult.Accepted));
                }
                player.AdvanceResources(tick);
                var fired = Fire(player, vulcan, tick);
                for (var i = target; i < count; i++)
                {
                    fighters[i].AdvanceResources(tick);
                    if (tick >= reaction && Fire(fighters[i], lasers[i], tick))
                        player.ResolveDamage(lasers[i].Values.DamageRequest);
                }
                if (fired && (missEvery == 0 || vulcan.State.Sequence % missEvery != 0))
                    fighters[target].ResolveDamage(vulcan.Values.DamageRequest);
                if (!fighters[target].IsAlive) target++;
                if (!player.IsAlive || target == count)
                {
                    TestContext.Out.WriteLine($"Fighters {count}, miss interval {missEvery}, block delayed {blockDelay} ticks, " +
                        $"{vulcan.State.Sequence} shots, {player.Health.Current:0.#} hull, {count - target} enemies left");
                    return (count - target, player.Health.Current / player.Health.Capacity, vulcan.State.Sequence);
                }
            }
            throw new AssertionException("Starter fight did not finish in one minute.");
        }
        finally
        {
            foreach (var fighter in fighters) fighter?.Dispose();
        }
    }

    private static bool Fire(ShipRuntime ship, ShipWeaponController.Binding weapon, long tick)
    {
        weapon.State.CompleteReload(tick);
        return ship.PrepareShotAdmission(weapon, tick, true, out var admission) && ship.CommitShotAdmission(admission);
    }
}
