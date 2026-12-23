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
    public void VulcanAndLaserOutrangeTheFighterWithinItsPursuitRadius()
    {
        var fighter = _data.Ships.GetById("alien_fighter").Enemy!;
        var vulcan = (WeaponItemDefinition)_data.Items.GetById("vulcan_mk1");
        var laser = (WeaponItemDefinition)_data.Items.GetById("laser_mk1");
        Assert.That(fighter.EngagementRange, Is.LessThan(fighter.Weapon.Range));
        Assert.That(vulcan.Range, Is.GreaterThan(fighter.Weapon.Range).And.LessThan(fighter.RetreatRange));
        Assert.That(laser.Range, Is.EqualTo(vulcan.Range));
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
        Assert.That(fight.Shots, Is.GreaterThan(magazine / 2).And.LessThanOrEqualTo(magazine * 3 / 5));
    }

    [Test]
    public void TwoFightersLeaveTheHullIntactEvenWithOneMissInFour()
    {
        var fight = Fight(2, missEvery: 4, rechargeDelay: SimulationTiming.StepsPerSecond / 4);
        Assert.That(fight.Survivors, Is.Zero);
        Assert.That(fight.HullFraction, Is.EqualTo(1));
    }

    [Test]
    public void ThreeFightersLeaveTheHullIntactWithAccurateFire()
    {
        var perfect = Fight(3);
        Assert.That(perfect.Survivors, Is.Zero);
        Assert.That(perfect.HullFraction, Is.EqualTo(1));
    }

    [Test]
    public void FourFightersDamageTheHullAndDelayedRechargeMakesItWorse()
    {
        var fight = Fight(4);
        Assert.That(fight.Survivors, Is.Zero);
        Assert.That(fight.HullFraction, Is.InRange(.6, .8));
        Assert.That(Fight(4, rechargeDelay: SimulationTiming.StepsPerSecond).HullFraction, Is.LessThan(.25));
    }

    [Test]
    public void FiveFightersRequireAccurateFire()
    {
        var fight = Fight(5);
        Assert.That(fight.Survivors, Is.Zero);
        Assert.That(fight.HullFraction, Is.GreaterThan(0).And.LessThan(.25));
        Assert.That(Fight(5, missEvery: 4).HullFraction, Is.Zero);
    }

    [Test]
    public void SixFightersOverwhelmEvenPerfectFire()
    {
        var fight = Fight(6);
        Assert.That(fight.HullFraction, Is.Zero);
        Assert.That(fight.Survivors, Is.GreaterThanOrEqualTo(2));
    }

    private (int Survivors, double HullFraction, long Shots) Fight(int count, int missEvery = 0, int rechargeDelay = 0)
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
        var recharge = shield!.GetAbility(0);
        Assert.That(recharge.AbilityId, Is.EqualTo("shieldRecharge"));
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

            // Fixed range, no dodging. Recharge when the shield falls to half capacity.
            const int reaction = SimulationTiming.StepsPerSecond / 4;
            var target = 0;
            var readyTicks = 0;
            var recharges = 0;
            for (var tick = 0; tick < 60 * SimulationTiming.StepsPerSecond; tick++)
            {
                if (!player.ShieldProtectionAvailable || player.Shield.Current > player.Shield.Capacity * .5 ||
                    tick < shield.CooldownDeadlineTicks[0] || player.Energy.Current < recharge.EnergyCost)
                    readyTicks = 0;
                else if (readyTicks++ >= rechargeDelay)
                {
                    var result = abilities.ActivateEntry(recharge, new(player, player, 0), tick,
                        (long)shield.Id.Value, shield, 0);
                    Assert.That(result, Is.EqualTo(AbilityActivationResult.Accepted));
                    recharges++;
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
                    TestContext.Out.WriteLine($"Fighters {count}, miss interval {missEvery}, {recharges} recharges delayed {rechargeDelay} ticks, " +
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
