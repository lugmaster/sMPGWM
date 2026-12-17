using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.ProjectileSystem;

[Category("Godot")]
public sealed class ProjectileBlastTests
{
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
        Assert.That(ProjectileBlast.Apply(world, Vector2.Zero, 100, shooter.EntityId, 1, direct, 0, damage, 0, new ShipController[10], out _), Is.True);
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
        var contact = ProjectileBlast.Apply(world, ship.GlobalPosition, 1, "other", 2, null, 0, DamageRequest.Neutral(10), 0, new ShipController[10], out _);
        Assert.That(contact, Is.False);
        Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(shield - 10));
    }
}
