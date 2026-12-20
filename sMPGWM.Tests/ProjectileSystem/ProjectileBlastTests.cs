using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ProjectileSystem;

[Category("Godot")]
public sealed class ProjectileBlastTests
{
    [Test]
    public void DirectImpactOnlyPassesALivingAllowedContactToImpactAbilities()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var target = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", Vector2.Zero, 0, Vector2.Zero));
        target.ShipRuntime.SetFaction(2);
        var buffer = new ShipController[1];
        var health = target.ShipRuntime.Health.Current;

        int Hit(TargetCategories targets, double damage)
        {
            ProjectileBlast.Apply(world, Vector2.Zero, 0, "shooter", 1, targets, TargetCategories.None,
                target, 0, DamageRequest.Neutral(damage), 1, buffer, out var count);
            return count;
        }

        Assert.That(Hit(TargetCategories.Allied, 10), Is.Zero);
        Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(health));
        Assert.That(Hit(TargetCategories.Enemy, 0), Is.EqualTo(1));
        Assert.That(buffer[0], Is.SameAs(target));
        Assert.That(Hit(TargetCategories.Enemy, 100000), Is.Zero);
        Assert.That(buffer[0], Is.Null);
        Assert.That(Hit(TargetCategories.Enemy, 0), Is.Zero);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MixedTargetProjectileOnlyIgnoresTheLaunchingHullWhenAimingAway(bool self)
    {
        var data = GameplayTestData.LoadWithProjectileAbility(edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            var ability = GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "launchShockwave");
            ability["Targets"] = new JArray("Self", "Enemy");
            ability["AffectedTargets"] = new JArray("Allied", "Neutral");
        });
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(data);
        abilities.Bind(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var target = self ? shooter : world.AgentSpawner.Spawn("alien_fighter", shooter.GlobalPosition + Vector2.Right * 300, 0, 2);
        var cast = new AbilityActivationContext(shooter.ShipRuntime, target.ShipRuntime,
            shooter.GlobalPosition.DistanceSquaredTo(target.GlobalPosition)) { Origin = shooter, Recipient = target };
        Assert.That(abilities.ActivateEntry(new("launchShockwave", 0, []), cast, 0, 1, null, 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        var flight = world.Projectiles.Active[0];
        Assert.That(flight.Targets, Is.EqualTo(TargetCategories.Self | TargetCategories.Enemy));
        Assert.That(flight.AffectedTargets, Is.EqualTo(TargetCategories.Allied | TargetCategories.Neutral));
        Assert.That(flight.IgnoreShooterUntilClear, Is.EqualTo(!self));
    }

    [Test]
    public void PurgeOnlyRemovesTheRuntimeStackWhenThreeSourcesFireTheSameRocket()
    {
        var data = GameplayTestData.LoadWithProjectileAbility((file, document) =>
        {
            if (file == "effect_definitions.yml")
                GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "launchShockwave")["ProjectileId"] = "hazardous_rocket";
            if (file == "psionic_runtime.yml")
                GameplayTestData.Find((JArray)document["Items"]!, "psionic_runtime_infection")["Abilities"]![0]!["AbilityId"] = "launchShockwave";
        });
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(data);
        abilities.Bind(world);
        var session = Guid.NewGuid();
        using var weapons = new WeaponSimulation(world, abilities) { Session = () => session, EntityIndex = _ => 1 };
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var target = world.Players[2].ControlledShip!;
        shooter.Teleport(new(10000, 10000), 0, Vector2.Zero);
        target.Teleport(shooter.GlobalPosition + Vector2.Right * 300, 0, Vector2.Zero);
        target.ShipRuntime.SetFaction(2);
        var equipment = shooter.EquipmentController;
        var slot = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(world.ItemStore, equipment.ItemContainer, slot);
        ItemFixture.Place(world.ItemStore, equipment.ItemContainer, slot, "hazardous_rocket_launcher_mk1");
        equipment.ApplyWeaponGroupDefinition(["weapon_2"], []);
        shooter.ShipRuntime.CommitConfiguration(0);
        for (var tick = 1; tick <= 100; tick++) shooter.ShipRuntime.AdvanceResources(tick);

        var cast = new AbilityActivationContext(shooter.ShipRuntime, target.ShipRuntime, 300 * 300)
            { Origin = shooter, Recipient = target };
        var provider = new ItemEntity(ItemEntityId.Create(), data.Items.GetById("psionic_runtime_infection"), 1);
        Assert.That(abilities.ActivateEntry(provider.GetAbility(0), cast, 100, (long)provider.Id.Value, provider, 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(abilities.ActivateEntry(new("launchShockwave", 0, []), cast, 100, 0, null, 0),
            Is.EqualTo(AbilityActivationResult.Accepted));
        shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, equipment.Revision));
        weapons.Step(100, _ => true);
        shooter.ClearInput();
        var saved = world.CaptureState(100, abilities.CaptureSequence());
        Assert.That(saved.Projectiles, Has.Count.EqualTo(3));
        Assert.That(saved.Projectiles[0].SourceId, Is.EqualTo(EffectSource.Runtime));
        Assert.That(saved.Projectiles[1].SourceId, Is.EqualTo(EffectSource.None));
        Assert.That(saved.Projectiles[2].SourceId, Is.EqualTo(EffectSource.Weapon));
        world.Projectiles.Restore(saved.Projectiles, saved.CompletedTick);

        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            PhysicsServer2D.ShapeSetData(shape, 40f);
            PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
            for (var tick = 101; tick <= 130; tick++) weapons.Step(tick, _ => true);
            var victim = target.ShipRuntime;
            Assert.That(victim.ActiveBehaviours, Has.Count.EqualTo(3));
            Assert.That(abilities.Cast("purge", new(victim, victim, 0), 131), Is.EqualTo(AbilityActivationResult.Accepted));
            Assert.That(victim.ActiveBehaviours, Has.Count.EqualTo(2));
            foreach (var stack in victim.ActiveBehaviours)
            {
                Assert.That(stack.DefinitionId, Is.EqualTo("infection"));
                Assert.That(stack.SourceId, Is.Not.EqualTo(EffectSource.Runtime));
            }
            Assert.That(victim.ActiveBehaviours[0].SourceId, Is.EqualTo(EffectSource.None));
            Assert.That(victim.ActiveBehaviours[1].SourceId, Is.EqualTo(EffectSource.Weapon));
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [Test]
    public void DirectAndCollateralMasksIndependentlyControlDamageAndEffectRecipients()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        ShipController Spawn(int faction)
        {
            var ship = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", Vector2.Zero, 0, Vector2.Zero));
            ship.ShipRuntime.SetFaction(faction);
            return ship;
        }
        var shooter = Spawn(1);
        var ally = Spawn(1);
        var neutral = Spawn(0);
        var direct = Spawn(2);
        var otherEnemy = Spawn(2);
        var buffer = new ShipController[5];
        ProjectileBlast.Apply(world, Vector2.Zero, 100, shooter.EntityId, 1, TargetCategories.Enemy,
            TargetCategories.Allied | TargetCategories.Neutral, direct, 0, DamageRequest.Neutral(10), 0, buffer, out var count);
        Assert.That(buffer[..count], Is.EquivalentTo(new[] { ally, neutral, direct }));
        foreach (var ship in new[] { direct, ally, neutral })
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(ship.ShipRuntime.Health.Capacity - 10));
        Assert.That(otherEnemy.ShipRuntime.Health.Current, Is.EqualTo(otherEnemy.ShipRuntime.Health.Capacity));
        Assert.That(shooter.ShipRuntime.Health.Current, Is.EqualTo(shooter.ShipRuntime.Health.Capacity));

        ProjectileBlast.Apply(world, Vector2.Zero, 100, shooter.EntityId, 1, TargetCategories.Neutral,
            TargetCategories.Self | TargetCategories.Enemy, direct, 0, DamageRequest.Neutral(0), 1, buffer, out count);
        Assert.That(buffer[..count], Is.EquivalentTo(new[] { shooter, otherEnemy }));
    }

    [Test]
    public void RadiusUpgradeExpandsPhysicalAndAbilityCoverageAndEmptyBlastSpendsNothing()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var caster = world.Players[1].ControlledShip!;
        for (var tick = 1; tick <= 100; tick++) caster.ShipRuntime.AdvanceResources(tick);
        var energy = caster.ShipRuntime.Energy.Current;
        var target = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", new(128, 0), Mathf.Pi, Vector2.Zero));
        target.ShipRuntime.SetFaction(2);
        var launcher = (WeaponItemDefinition)data.Items.GetById("hazardous_rocket_launcher_mk5");
        var shard = (IngredientItemDefinition)data.Items.GetById("pale_cyan_shard");
        var quality = EquipmentUpgradeRules.Qualities(shard, data).GetById("ordinary");
        var ingredient = new AppliedIngredient(shard, quality, [data.Modifiers.GetById("projectile_speed_flat"),
            data.Modifiers.GetById("projectile_max_lifetime_flat"), data.Modifiers.GetById("blast_radius_flat")]);
        Assert.That(EquipmentUpgradeRules.TryApply(launcher, [ingredient], out var upgraded, data), Is.True);
        var buffer = new ShipController[10];
        void Impact(ProjectileDefinition projectile)
        {
            ProjectileBlast.Apply(world, Vector2.Zero, projectile.BlastRadius, caster.EntityId, caster.ShipRuntime.FactionId,
                launcher.Targets, launcher.AffectedTargets,
                null, 0, DamageRequest.Neutral(10), 100, buffer, out var count);
            var entry = new AbilitySourceEntry(projectile.Abilities[0].AbilityId, 0, [new AbilityCost("energy_storage", 3)]);
            abilities.ActivateImpact(entry, caster.ShipRuntime, caster.EntityId, caster.ShipRuntime.FactionId, buffer.AsSpan(0, count), 100);
        }
        Impact(launcher.Projectile!);
        Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(target.ShipRuntime.Health.Capacity));
        Assert.That(target.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(caster.ShipRuntime.Energy.Current, Is.EqualTo(energy));
        Impact(((WeaponItemDefinition)upgraded).Projectile!);
        Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(target.ShipRuntime.Health.Capacity - 10));
        Assert.That(target.ShipRuntime.ActiveBehaviours[0].DefinitionId, Is.EqualTo("infection"));
        Assert.That(caster.ShipRuntime.Energy.Current, Is.EqualTo(energy - 3));
    }

    [Test]
    public void BlastHitsOverlappingHullsOnceAndRespectsLaunchFaction()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var direct = world.Players[2].ControlledShip!;
        shooter.GlobalPosition = direct.GlobalPosition = Vector2.Zero;
        shooter.ShipRuntime.SetFaction(3);
        direct.ShipRuntime.SetFaction(2);
        var shield = direct.ShipRuntime.Shield.Current;
        var shooterShield = shooter.ShipRuntime.Shield.Current;
        ShipRuntime Fighter(float x, int faction)
        {
            var ship = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter", new(x, 0), Mathf.Pi, Vector2.Zero));
            ship.ShipRuntime.SetFaction(faction);
            return ship.ShipRuntime;
        }
        var ally = Fighter(10, 1);
        var overlapping = Fighter(125, 2);
        var outside = Fighter(128, 2);
        var damage = new DamageRequest(20, .8, 1, 15);
        Assert.That(ProjectileBlast.Apply(world, Vector2.Zero, 100, shooter.EntityId, 1,
            TargetCategories.Enemy, TargetCategories.Enemy, direct, 0, damage, 0, new ShipController[10], out _), Is.True);
        Assert.That(direct.ShipRuntime.Shield.Current, Is.EqualTo(shield - 16));
        Assert.That(shooter.ShipRuntime.Shield.Current, Is.EqualTo(shooterShield));
        Assert.That(ally.Health.Current, Is.EqualTo(ally.Health.Capacity));
        Assert.That(overlapping.Health.Current, Is.EqualTo(overlapping.Health.Capacity - 20));
        Assert.That(outside.Health.Current, Is.EqualTo(outside.Health.Capacity));
    }

    [Test]
    public void WorldImpactInsideAHullDamagesItWithoutReportingDirectShieldContact()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new PlayerStartupData("fighter"));
        var ship = world.Players[1].ControlledShip!;
        var shield = ship.ShipRuntime.Shield.Current;
        var contact = ProjectileBlast.Apply(world, ship.GlobalPosition, 1, "other", 2,
            TargetCategories.Enemy, TargetCategories.Enemy, null, 0, DamageRequest.Neutral(10), 0, new ShipController[10], out _);
        Assert.That(contact, Is.False);
        Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(shield - 10));
    }
}
