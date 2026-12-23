using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.ShipSystem;

internal static class ShipDefinitionParser
{
    internal static ShipDefinition Parse(JToken row, DefinitionSet<ShipPresentationDefinition> presentations,
        WeaponCatalogues? enemyWeapons = null, DefinitionSet<ItemDefinition>? items = null)
    {
        var enemy = enemyWeapons != null;
        if (row is not JObject) throw new ArgumentException("Ship definition must be an object.");
        var name = row["Name"]?.Type == JTokenType.String ? (string)row["Name"]! : "";
        void Require(bool condition, string field)
        {
            if (!condition) throw new ArgumentException($"Ship '{name}': invalid {field}.");
        }
        string Text(string field)
        {
            var token = row[field];
            Require(token?.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string?)token), field);
            return (string)token!;
        }
        double Number(JToken? token, string field, bool fitsFloat = true)
        {
            Require(token?.Type is JTokenType.Integer or JTokenType.Float, field);
            var value = (double)token!;
            Require(double.IsFinite(value) && (!fitsFloat || value >= -float.MaxValue && value <= float.MaxValue), field);
            return value;
        }
        foreach (var property in ((JObject)row).Properties())
            Require(property.Name switch
            {
                "Name" or "Description" or "PresentationId" or "Health" or "Mass" or "Mechanical" => true,
                "StatModifiers" or "TurretIds" => !enemy,
                "BrakeRelativeToTarget" => enemy && property.Value.Type == JTokenType.Boolean,
                "Tier" or "engage_range" or "retreat_range" or "Speed" or "RotationSpeed" or "Acceleration" or "Armor" or "ShieldCapacity" or
                    "ShieldRegenerationPerSecond" or "ShieldRecoveryPerSecond" or "EnergyPerShieldPoint" or "DownTime" or "Weapon" or "Turrets" or
                    "Drops" or "Abilities" or "EnergyStorage" or "EnergyRegenerationPerSecond" => enemy,
                _ => false
            }, property.Name);
        name = Text("Name");
        Require(row["Mechanical"]?.Type == JTokenType.Boolean, "Mechanical");
        var description = Text("Description");
        var presentationId = Text("PresentationId");
        if (!presentations.TryGetById(presentationId, out var presentation))
            throw new ArgumentException($"Ship '{name}': unknown PresentationId '{presentationId}'.");
        var health = Number(row["Health"], "Health", false);
        Require(health > 0, "Health");
        var mass = Number(row["Mass"], "Mass");
        Require(mass >= 0 && mass <= float.MaxValue / 2, "Mass");
        if (enemyWeapons != null)
            return new ShipDefinition(name, description, presentation, new(), mass, health)
            {
                Mechanical = (bool)row["Mechanical"]!,
                Turrets = TurretLoadout.ParseEnemy(row, presentation.TurretPoints.Count, enemyWeapons),
                Enemy = ParseEnemy(row, health, mass, enemyWeapons)
            };
        var turrets = TurretLoadout.Parse(row, presentation.TurretPoints.Count, items);
        var turretDemand = 0d;
        foreach (var turret in turrets)
        {
            mass += turret.Mass;
            turretDemand += turret.EnergyConsumption;
        }
        Require(mass <= float.MaxValue / 2, "mounted mass");
        Require(double.IsFinite(turretDemand), "TurretIds energy consumption");
        Require(row["StatModifiers"] is JObject, "StatModifiers");
        var modifiers = (JObject)row["StatModifiers"]!;
        foreach (var property in modifiers.Properties())
            Require(property.Name is "ShieldCapacity" or "Speed" or "AfterBurnerSpeed" or "RotationSpeed" or
                "Acceleration" or "AfterBurnerAcceleration" or "Armor" or "ShieldRegenerationPerSecond" or "ShieldRecoveryPerSecond" or
                "EnergyPerShieldPoint" or "DownTime" or "EnergyProduction" or "EnergyStorage", "StatModifiers." + property.Name);
        double Modifier(string field) => modifiers.TryGetValue(field, out var value) ? Number(value, field) : 0;
        var stats = new ShipStatModifiersDefinition
        {
            TurretEnergyConsumption = turretDemand,
            ShieldCapacity = Modifier("ShieldCapacity"), Speed = Modifier("Speed"),
            AfterBurnerSpeed = Modifier("AfterBurnerSpeed"), RotationSpeed = Modifier("RotationSpeed"),
            Acceleration = Modifier("Acceleration"), AfterBurnerAcceleration = Modifier("AfterBurnerAcceleration"),
            Armor = Modifier("Armor"), ShieldRegenerationPerSecond = Modifier("ShieldRegenerationPerSecond"),
            ShieldRecoveryPerSecond = Modifier("ShieldRecoveryPerSecond"),
            EnergyPerShieldPoint = Modifier("EnergyPerShieldPoint"), DownTime = Modifier("DownTime"),
            EnergyProduction = Modifier("EnergyProduction"), EnergyStorage = Modifier("EnergyStorage")
        };
        return new ShipDefinition(name, description, presentation, stats, mass, health)
            { Mechanical = (bool)row["Mechanical"]!, Turrets = TurretLoadout.FromItems(turrets) };
    }

    private static EnemyDefinition ParseEnemy(JToken row, double health, double mass, WeaponCatalogues weapons)
    {
        if (row["Tier"] is not { Type: JTokenType.Integer } tier || (long)tier is < 1 or > 5)
            throw new ArgumentException("Enemy Tier must be an integer from 1 to 5.");
        var engagementRange = (float)Number(row, "engage_range");
        var retreatRange = (float)Number(row, "retreat_range");
        if (engagementRange <= 0 || !float.IsFinite(retreatRange) || retreatRange <= engagementRange)
            throw new ArgumentException("Enemy ranges must satisfy 0 < engage_range < retreat_range in pixels.");
        var speed = (float)Number(row, "Speed");
        var acceleration = (float)Number(row, "Acceleration");
        var stats = new ResolvedShipStats(speed, speed, (float)Number(row, "RotationSpeed"), acceleration, acceleration,
            mass, Number(row, "Armor"), Number(row, "ShieldCapacity"), Number(row, "ShieldRegenerationPerSecond"),
            Number(row, "ShieldRecoveryPerSecond"), Number(row, "DownTime"),
            Number(row, "EnergyRegenerationPerSecond"), 0, Number(row, "EnergyStorage"))
            { HealthCapacity = health, EnergyPerShieldPoint = Number(row, "EnergyPerShieldPoint") };
        if (!stats.IsValid || (stats.ShieldCapacity > 0 ? stats.ShieldRegenerationPerSecond == 0 || stats.ShieldRecoveryPerSecond == 0 :
                stats.ShieldRegenerationPerSecond != 0 || stats.ShieldRecoveryPerSecond != 0 || stats.EnergyPerShieldPoint != 0 || stats.DownTime != 0))
            throw new ArgumentException("Enemy stats or shield regeneration settings are invalid.");
        if (row["Weapon"] is not JObject weapon || row["Drops"] is not JArray drops || row["Abilities"] is not JArray abilities)
            throw new ArgumentException("Enemies require Weapon, Drops and Abilities.");
        var delivery = EnumValue<WeaponDeliveryType>(weapon, "DeliveryType");
        var (projectile, affectedTargets) = weapons.ReadProjectile(weapon, delivery);
        var source = weapons.DamageSource(Text(weapon, "DamageSource"));
        var attack = new EnemyWeaponDefinition(delivery,
            EnumValue<EnemyWeaponSupplyMode>(weapon, "SupplyMode"), weapons.Presentation(Text(weapon, "PresentationId"), delivery),
            source.Id, Number(weapon, "Damage"), Number(weapon, "AttackSpeed"),
            Number(weapon, "Range"), Number(weapon, "SpreadDegrees"), (int?)weapon["AmmoCapacity"] ?? 0,
            OptionalNumber(weapon, "ReloadDuration") ?? 0)
        {
            Targets = TargetCategoryParser.Read(weapon, "Targets"),
            AffectedTargets = affectedTargets,
            Projectile = projectile,
            EnergyPerShot = Number(weapon, "EnergyPerShot"),
            ArmorPenetrationPercent = source.ArmorPenetrationPercent,
            ShieldDamageMultiplier = source.ShieldDamageMultiplier,
            HullDamageMultiplier = source.HullDamageMultiplier
        };
        if (attack.EnergyPerShot < 0)
            throw new ArgumentException("Enemy Weapon.EnergyPerShot must be nonnegative.");
        try { WeaponValueResolver.Resolve(attack); }
        catch (InvalidOperationException error) { throw new ArgumentException(error.Message, error); }
        return new((int)tier, stats, Abilities(abilities),
            List(drops, drop => new EnemyDrop(Text(drop, "ItemId"), (int)drop["Quantity"]!)), attack)
        {
            EngagementRange = engagementRange,
            RetreatRange = retreatRange,
            BrakeRelativeToTarget = (bool?)row["BrakeRelativeToTarget"] ?? false
        };
    }
}
