using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Tests;

public sealed class WeaponSustainedDpsTests
{
    [Test]
    public void FractionalCadenceSurvivesShortReloadsAndRestartsAfterLongOnes()
    {
        // At 13 shots per second the gap alternates between four and five ticks.
        foreach (var reload in new[] { 4, 5 })
        {
            var state = new WeaponRuntimeState(new AmmunitionSupplyDefinition(3, reload * 1000d / 60));
            const int seconds = 10;
            for (var tick = 0; tick < seconds * 60; tick++)
            {
                state.CompleteReload(tick);
                state.TryAccept(tick, 13, true, reload);
            }
            var expected = reload == 4 ? 130 : 120;
            Assert.That(state.Sequence, Is.EqualTo(expected), $"Reload {reload} ticks");
            Assert.That(WeaponSustainedDps.Calculate(10, 13, 3, reload), Is.EqualTo(expected * 10d / seconds));
        }
    }

    [Test]
    public void PenetrationIsSignedAndCappedAfterCombiningContributionsWithoutChangingRawDps()
    {
        var stats = new StatsController();
        var weapon = (WeaponItemDefinition)GameplayTestData.Load().Items.GetById("hercules_mk1");
        var baseline = WeaponValueResolver.Resolve(weapon, stats);
        Assert.That(baseline.SustainedDps, Is.EqualTo(350));
        Assert.That(baseline.ShieldDamageMultiplier, Is.EqualTo(.8));
        var buff = new StatContributionSource(StatContributionKind.Player, 1);
        var debuff = new StatContributionSource(StatContributionKind.Effect, 2);
        var revision = stats.WeaponRevision;
        stats.SetSource(buff, [new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Flat, 100)]);
        Assert.That(stats.WeaponRevision, Is.GreaterThan(revision));
        Assert.That(WeaponValueResolver.Resolve(weapon, stats).ArmorPenetrationPercent, Is.EqualTo(100));
        stats.SetSource(debuff, [new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Flat, -20)]);
        var effective = WeaponValueResolver.Resolve(weapon, stats);
        Assert.That(effective.ArmorPenetrationPercent, Is.EqualTo(95));
        Assert.That(effective.SustainedDps, Is.EqualTo(baseline.SustainedDps));
        revision = stats.WeaponRevision;
        stats.RemoveSource(buff);
        Assert.That(stats.WeaponRevision, Is.GreaterThan(revision));
        Assert.That(WeaponValueResolver.Resolve(weapon, stats).ArmorPenetrationPercent, Is.EqualTo(-5));
        stats.SetEffectsEnabled(false);
        Assert.That(WeaponValueResolver.Resolve(weapon, stats), Is.EqualTo(baseline));
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.SetSource(buff,
            [new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Increased, .1)]));
    }

    [Test]
    public void ShieldDamagePointsRefreshWeaponsAndRejectInvalidMultipliersBeforeCommit()
    {
        var stats = new StatsController();
        var weapon = (WeaponItemDefinition)GameplayTestData.Load().Items.GetById("plasma_mk1");
        stats.SetWeaponEquipment([new ItemEntity(ItemEntityId.Create(), weapon, 1)]);
        var source = new StatContributionSource(StatContributionKind.Effect, 1);
        var revision = stats.WeaponRevision;
        stats.SetSource(source, [new(ShipStat.WeaponShieldDamage, StatModifierOperation.Flat, 5)]);
        Assert.That(stats.WeaponRevision, Is.GreaterThan(revision));
        var effective = WeaponValueResolver.Resolve(weapon, stats);
        Assert.That(effective.ShieldDamageMultiplier, Is.EqualTo(1.3));
        Assert.That(effective.HullDamageMultiplier, Is.EqualTo(.75));
        Assert.That(effective.SustainedDps, Is.EqualTo(weapon.Damage * weapon.AttackSpeed));
        revision = stats.WeaponRevision;
        Assert.Throws<InvalidOperationException>(() => stats.SetSource(source,
            [new(ShipStat.WeaponShieldDamage, StatModifierOperation.Flat, -125)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => stats.SetSource(source,
            [new(ShipStat.WeaponShieldDamage, StatModifierOperation.Increased, .25)]));
        Assert.That(stats.WeaponRevision, Is.EqualTo(revision));
        Assert.That(WeaponValueResolver.Resolve(weapon, stats), Is.EqualTo(effective));
        stats.RemoveSource(source);
        Assert.That(WeaponValueResolver.Resolve(weapon, stats).ShieldDamageMultiplier, Is.EqualTo(1.25));
    }

    [Test]
    public void SharedModifiersChangeValuesAndRevisionWithoutFollowingResourceChanges()
    {
        var stats = new StatsController();
        var weapon = Weapon();
        var baseline = WeaponValueResolver.Resolve(weapon, stats);
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        var revision = stats.WeaponRevision;
        stats.SetSource(source, [new(ShipStat.Armor, StatModifierOperation.Flat, 1)]);
        Assert.That(stats.WeaponRevision, Is.EqualTo(revision));
        stats.SetSource(source, [new(ShipStat.WeaponDamage, StatModifierOperation.Flat, 5),
            new(ShipStat.WeaponDamage, StatModifierOperation.Increased, .2),
            new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Increased, 1),
            new(ShipStat.WeaponReloadDuration, StatModifierOperation.Increased, -.5)]);
        var effective = WeaponValueResolver.Resolve(weapon, stats);
        Assert.That(effective.Damage, Is.EqualTo(18));
        Assert.That(effective.AttackSpeed, Is.EqualTo(30));
        Assert.That(effective.ReloadDurationTicks, Is.EqualTo(45));
        Assert.That(effective.MagazineCapacity, Is.EqualTo(60));
        Assert.That(effective.SustainedDps, Is.EqualTo(60d * 18 * 60 / 163));
        Assert.That(stats.WeaponRevision, Is.GreaterThan(revision));
        stats.RemoveSource(source);
        Assert.That(WeaponValueResolver.Resolve(weapon, stats), Is.EqualTo(baseline));
    }

    [Test]
    public void ZeroCadenceDisablesAndPositiveCadenceCapsAtSimulationRate()
    {
        var stats = new StatsController();
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        stats.SetSource(source, [new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Increased, -1)]);
        var values = WeaponValueResolver.Resolve(Weapon(), stats);
        var state = new WeaponRuntimeState(new EnergySupplyDefinition(1));
        Assert.That(state.TryAccept(0, values.AttackSpeed, true), Is.False);
        Assert.That(state.Sequence, Is.Zero);
        Assert.That(values.SustainedDps, Is.Zero);
        stats.SetSource(source, [new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Increased, 100)]);
        Assert.That(WeaponValueResolver.Resolve(Weapon(), stats).AttackSpeed, Is.EqualTo(60));
    }

    [Test]
    public void ActiveReloadRetainsItsDurationAcrossModifiersAndRestoration()
    {
        var state = new WeaponRuntimeState(new AmmunitionSupplyDefinition(2, 1500));
        state.TryAccept(0, 15, true, 45);
        state.TryAccept(4, 15, true, 45);
        Assert.That(state.ReloadDeadlineTick, Is.EqualTo(49));
        state.TryAccept(5, 30, true, 10);
        Assert.That(state.ReloadDeadlineTick, Is.EqualTo(49));
        var restored = state.Capture();
        Assert.That(restored.ActiveReloadDurationTicks, Is.EqualTo(45));
        restored.CompleteReload(49);
        restored.TryAccept(49, 30, true, 10);
        restored.TryAccept(51, 30, true, 10);
        Assert.That(restored.ReloadDeadlineTick, Is.EqualTo(61));
    }

    [Test]
    public void BehaviourApplicationRefreshAndExpiryInvalidateEffectiveValues()
    {
        var definitions = GameplayTestData.Load();
        var ability = definitions.AbilityDefinitions.GetById("shieldCapacityBoost");
        Assert.That(AbilityPreparer.Prepare(definitions, ability, out var plan), Is.Null);
        var behaviour = plan!.Behaviour! with
        {
            DurationTicks = 10,
            Modifiers = [new(ShipStat.WeaponDamage, StatModifierOperation.Increased, 1)]
        };
        using var runtime = new ShipRuntime(100);
        runtime.InitializeResources();
        var baseline = runtime.ResolveWeaponValues(Weapon());
        var revision = runtime.WeaponModifierRevision;
        Assert.That(runtime.ApplyBehaviour(behaviour, 0, 1, out _, ability: ability), Is.True);
        Assert.That(runtime.ResolveWeaponValues(Weapon()).Damage, Is.EqualTo(baseline.Damage * 2));
        Assert.That(runtime.WeaponModifierRevision, Is.GreaterThan(revision));
        revision = runtime.WeaponModifierRevision;
        runtime.ApplyBehaviour(behaviour, 5, 2, out _, ability: ability);
        Assert.That(runtime.WeaponModifierRevision, Is.EqualTo(revision));
        runtime.Expire(10);
        Assert.That(runtime.ResolveWeaponValues(Weapon()).Damage, Is.EqualTo(baseline.Damage * 2));
        runtime.Expire(15);
        Assert.That(runtime.ResolveWeaponValues(Weapon()), Is.EqualTo(baseline));
        Assert.That(runtime.WeaponModifierRevision, Is.GreaterThan(revision));
    }

    [Test]
    public void InvalidWeaponModifiersRejectBeforeSourceOrRevisionChanges()
    {
        var stats = new StatsController();
        var weapon = Weapon();
        stats.SetWeaponEquipment([new ItemEntity(ItemEntityId.FromNetwork(1), weapon, 1)]);
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        var revision = stats.WeaponRevision;
        var baseline = WeaponValueResolver.Resolve(weapon, stats);
        foreach (var stat in new[] { ShipStat.WeaponDamage, ShipStat.WeaponReloadDuration })
        {
            StatModifier[] invalid = [new(stat, StatModifierOperation.Increased, double.MaxValue)];
            Assert.Throws<InvalidOperationException>(() => stats.PreviewSource(source, invalid), stat.ToString());
            Assert.Throws<InvalidOperationException>(() => stats.SetSource(source, invalid), stat.ToString());
        }
        Assert.That(stats.WeaponRevision, Is.EqualTo(revision));
        Assert.That(WeaponValueResolver.Resolve(weapon, stats), Is.EqualTo(baseline));
        Assert.That(stats.CaptureSources(), Is.Empty);
    }

    [Test]
    public void PlasmaTiersSpendFiveEnergyPerShotAndCannotReloadOrFireWithoutEnoughEnergy()
    {
        var data = GameplayTestData.Load();
        var items = data.Items;
        var definition = data.Ships.GetById("fighter");
        for (var tier = 1; tier <= 5; tier++)
        {
            var weapon = (WeaponItemDefinition)items.GetById("plasma_mk" + tier);
            var item = new ItemEntity(ItemEntityId.FromNetwork(1), weapon, 1);
            using var runtime = new ShipRuntime(definition);
            var budget = weapon.AttackSpeed * 5 + 4;
            runtime.ApplyConfiguration(runtime.BaseStats with { EnergyStorage = budget, EnergyProduction = budget * 60 },
                new(false, false, false, true, true));
            runtime.InitializeResources();
            runtime.AdvanceResources(0);
            var values = runtime.ResolveWeaponValues(weapon);
            var binding = new ShipWeaponController.Binding(item, weapon, values, item.WeaponExecutionPlan!, 1);
            Assert.That(values.SustainedDps, Is.EqualTo(weapon.Damage * weapon.AttackSpeed));
            Assert.That(binding.EnergyPerShot, Is.EqualTo(5));
            for (var tick = 0; tick < 60; tick++)
            {
                if (!runtime.PrepareShotAdmission(binding, tick, true, out var admission)) continue;
                Assert.That(runtime.CommitShotAdmission(admission), Is.True);
            }
            Assert.That(binding.State.Sequence, Is.EqualTo(weapon.AttackSpeed));
            Assert.That(binding.State.TryStartReload(60), Is.False);
            Assert.That(binding.State.CanAccept(60, values.AttackSpeed), Is.True);
            Assert.That(runtime.PrepareShotAdmission(binding, 60, true, out _), Is.False);
            Assert.That(runtime.Energy.Current, Is.EqualTo(4).Within(1e-10));
        }
    }

    [Test]
    public void EnemyLaserMaintainsFullCadenceOnIntrinsicPowerWithoutReloads()
    {
        var ship = GameplayTestData.Load().Ships.GetById("alien_fighter");
        var enemy = ship.Enemy!;
        var weapon = enemy.Weapon;
        var stats = enemy.Stats with { EnergyProduction = weapon.EnergyPerShot * weapon.AttackSpeed };
        using var runtime = new ShipRuntime(ship with { Enemy = enemy with { Stats = stats } });
        runtime.InitializeResources();
        var binding = runtime.BindEnemyWeapon(weapon);
        Assert.That(weapon.SupplyMode, Is.EqualTo(EnemyWeaponSupplyMode.Energy));
        Assert.That(binding.EnergyPerShot, Is.EqualTo(weapon.EnergyPerShot).And.Positive);
        Assert.That(runtime.Energy.Capacity, Is.EqualTo(stats.EnergyStorage));
        Assert.That(runtime.Energy.Current, Is.EqualTo(stats.EnergyStorage));
        Assert.That(binding.Values.MagazineCapacity, Is.Zero);
        Assert.That(binding.Values.ReloadDurationTicks, Is.Zero);
        Assert.That(binding.Values.SustainedDps, Is.EqualTo(weapon.Damage * weapon.AttackSpeed).Within(1e-10));
        var shots = 0;
        for (var tick = 0; tick < 600; tick++)
        {
            runtime.AdvanceResources(tick);
            runtime.MaintainReloads(tick);
            if (!runtime.PrepareShotAdmission(binding, tick, true, out var admission)) continue;
            Assert.That(tick, Is.EqualTo(Math.Ceiling(shots * 60 / weapon.AttackSpeed)));
            Assert.That(runtime.CommitShotAdmission(admission), Is.True);
            Assert.That(binding.State.IsReloading, Is.False);
            shots++;
        }
        Assert.That(shots, Is.EqualTo(weapon.AttackSpeed * 10));
        Assert.That(binding.State.TryStartReload(600), Is.False);
        runtime.AdvanceResources(600);
        Assert.That(runtime.Energy.Current, Is.EqualTo(stats.EnergyStorage).Within(1e-9));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SabotagedEnemyCanSustainFireDuringFreeRecoveryButNotPaidRegeneration(bool recovery)
    {
        var data = GameplayTestData.Load();
        var ship = data.Ships.GetById("alien_fighter");
        var stats = ship.Enemy!.Stats with
            { EnergyProduction = 40, EnergyStorage = 20, ShieldRegenerationPerSecond = 4, ShieldRecoveryPerSecond = 9 };
        // The penalty leaves exactly 30 energy per second for firing unless shield recharge also draws power.
        var weapon = ship.Enemy.Weapon with { AttackSpeed = 15, EnergyPerShot = 2 };
        using var runtime = new ShipRuntime(ship with { Enemy = ship.Enemy with { Stats = stats, Weapon = weapon } });
        runtime.InitializeResources();
        runtime.SetEnemyCombat(true);
        runtime.ResolveDamage(recovery ? runtime.Shield.Current : runtime.Shield.Current / 2);
        Assert.That(runtime.TrySpendEnergy(12), Is.True);
        var start = runtime.ShieldDowntimeDeadline;
        var end = start + 150;
        runtime.CommitConfiguration(start);
        Assert.That(runtime.ShieldRegenerationPerSecond, Is.EqualTo(recovery ? 9 : 4));
        Assert.That(runtime.ShieldRechargeEnergyPerSecond, Is.EqualTo(recovery ? 0 : 4).Within(1e-9));
        var binding = runtime.BindEnemyWeapon(weapon);
        Assert.That(data.AbilityDefinitions.TryGetBehaviour("energyProductionPenalty", out var penalty), Is.True);
        Assert.That(runtime.ApplyBehaviour(penalty, start, 1, out _), Is.True);
        Assert.That(runtime.ResolvedShipStats.EnergyProduction, Is.EqualTo(30));
        var exhausted = false;
        for (var tick = start; tick < end; tick++)
        {
            runtime.CommitConfiguration(tick);
            runtime.AdvanceResources(tick);
            var sequence = binding.State.Sequence;
            var charge = runtime.Energy.Current;
            if (runtime.PrepareShotAdmission(binding, tick, true, out var admission))
                Assert.That(runtime.CommitShotAdmission(admission), Is.True);
            else if (charge < 2 && binding.State.CanAccept(tick, 15))
            {
                exhausted = true;
                Assert.That(binding.State.Sequence, Is.EqualTo(sequence));
                Assert.That(runtime.Energy.Current, Is.EqualTo(charge));
            }
        }
        Assert.That(exhausted, Is.EqualTo(!recovery));
        if (recovery)
        {
            Assert.That(binding.State.Sequence, Is.EqualTo(38));
            Assert.That(runtime.Shield.Current, Is.EqualTo(22.5).Within(1e-9));
        }
        else Assert.That(binding.State.Sequence, Is.LessThan(38));
        runtime.CommitConfiguration(end);
        Assert.That(runtime.ResolvedShipStats.EnergyProduction, Is.EqualTo(40));
        for (var tick = end; tick < end + 40; tick++) runtime.AdvanceResources(tick);
        Assert.That(runtime.Energy.Current, Is.EqualTo(20));
        Assert.That(runtime.PrepareShotAdmission(binding, end + 40, true, out _), Is.True);
    }

    [Test]
    public void EnemyMagazineSurvivesRestorationAndResetsOnRecycle()
    {
        var definitions = GameplayTestData.Load();
        var template = definitions.Ships.GetById("alien_fighter");
        var weapon = new EnemyWeaponDefinition(WeaponDeliveryType.HitScan, EnemyWeaponSupplyMode.Ammunition,
            definitions.WeaponPresentations.GetById("smg_standard"), "kinetic", 10, 15, 800, 6, AmmoCapacity: 2, ReloadDuration: 1500)
        { Targets = TargetCategories.Enemy };
        var ship = template with { Enemy = template.Enemy! with { Weapon = weapon } };
        using var runtime = new ShipRuntime(ship);
        runtime.InitializeResources();
        var binding = runtime.BindEnemyWeapon(weapon);
        Assert.That(binding.Values.SustainedDps, Is.EqualTo(1200d / 94).Within(1e-10));
        Assert.That(binding.EnergyPerShot, Is.Zero);
        Assert.That(runtime.PrepareShotAdmission(binding, 0, true, out var admission), Is.True);
        Assert.That(runtime.CommitShotAdmission(admission), Is.True);
        Assert.That(binding.State.Rounds, Is.EqualTo(weapon.AmmoCapacity - 1));
        Assert.That(runtime.PrepareShotAdmission(binding, 1, true, out _), Is.False);
        Assert.That(runtime.PrepareShotAdmission(binding, 4, true, out admission), Is.True);
        Assert.That(runtime.CommitShotAdmission(admission), Is.True);
        Assert.That(binding.State.ReloadDeadlineTick, Is.EqualTo(94));
        runtime.AdvanceResources(4);

        using var restored = new ShipRuntime(ship);
        restored.RestoreState(runtime.CaptureState(), definitions);
        var resumed = restored.BindEnemyWeapon(weapon);
        Assert.That(resumed.Id, Is.EqualTo(binding.Id));
        restored.MaintainReloads(93);
        Assert.That(restored.PrepareShotAdmission(resumed, 93, true, out _), Is.False);
        restored.MaintainReloads(94);
        Assert.That(restored.PrepareShotAdmission(resumed, 94, true, out admission), Is.True);
        Assert.That(restored.CommitShotAdmission(admission), Is.True);
        Assert.That(resumed.State.Sequence, Is.EqualTo(3));
        Assert.That(resumed.State.Rounds, Is.EqualTo(1));

        runtime.SetHealthCurrent(0);
        Assert.That(runtime.PrepareShotAdmission(binding, 10, true, out _), Is.False);
        runtime.Recycle();
        Assert.That(binding.State.Rounds, Is.EqualTo(weapon.AmmoCapacity));
        Assert.That(runtime.PrepareShotAdmission(binding, 11, true, out admission), Is.True);
        Assert.That(runtime.CommitShotAdmission(admission), Is.True);
        Assert.That(binding.State.Sequence, Is.EqualTo(3));
    }

    [Test]
    public void ShotAdmissionUsesEffectiveCadenceAndReloadWithoutResettingCooldown()
    {
        var definition = GameplayTestData.LoadShips().GetById("fighter");
        using var runtime = new ShipRuntime(definition);
        runtime.ApplyConfiguration(runtime.BaseStats, new(false, false, false, false, false));
        runtime.InitializeResources();
        var weapon = Weapon() with { Supply = new AmmunitionSupplyDefinition(2, 1500) };
        var item = new ItemEntity(ItemEntityId.FromNetwork(1), weapon, 1);
        var source = new StatContributionSource(StatContributionKind.Player, 1);
        var binding = new ShipWeaponController.Binding(item, weapon, runtime.ResolveWeaponValues(weapon), item.WeaponExecutionPlan!, 1);
        Assert.That(runtime.PrepareShotAdmission(binding, 0, true, out var admission), Is.True);
        Assert.That(runtime.CommitShotAdmission(admission), Is.True);
        runtime.SetStatModifiers(source, [new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Increased, 1),
            new(ShipStat.WeaponReloadDuration, StatModifierOperation.Increased, -.5)]);
        binding = binding with { Values = runtime.ResolveWeaponValues(weapon) };
        Assert.That(runtime.PrepareShotAdmission(binding, 2, true, out _), Is.False);
        Assert.That(runtime.PrepareShotAdmission(binding, 4, true, out admission), Is.True);
        Assert.That(runtime.CommitShotAdmission(admission), Is.True);
        Assert.That(item.WeaponRuntimeState!.NextEligibleTick, Is.EqualTo(6));
        Assert.That(item.WeaponRuntimeState.ReloadDeadlineTick, Is.EqualTo(49));
        runtime.RemoveStatModifiers(source);
        Assert.That(item.WeaponRuntimeState.ReloadDeadlineTick, Is.EqualTo(49));
    }

    private static WeaponItemDefinition Weapon() => new("test", "Test", "light_weapon", "", false, 1, null!)
    {
        CategoryId = "light_weapon", ItemKind = "light_weapon", Mass = 0, Damage = 10, AttackSpeed = 15, Range = 800,
        EnergyConsumption = 0, Archetype = "SMG", DeliveryType = WeaponDeliveryType.HitScan, Targets = TargetCategories.Enemy,
        Presentation = GameplayTestData.LoadPresentations().Weapon("smg_standard"),
        DamageSource = "kinetic", AllowArmorPenetrationModifiers = true, Supply = new AmmunitionSupplyDefinition(60, 1500)
    };
}

