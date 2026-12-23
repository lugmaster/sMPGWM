using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.ItemSystem;

public static class ItemDefinitionParser
{
    private static readonly string[] CommonFields =
        ["Id", "DisplayName", "CategoryId", "Description", "Icon", "CanStack", "StackLimit", "Mass", "Tier", "Abilities", "RuntimeSlots", "BehaviourGrants"];
    private static readonly string[] CategoryFields = ["Id", "DisplayName", "Description", "Icon", "CanStack", "StackLimit",
        "TabCategoryId", "EquipmentCategoryId"];
    private static readonly string[] DirectDropFields = ["DropPresentationId"];
    private static readonly string[] CategorizedDropFields = ["Subcategories"];
    private static readonly string[] SubcategoryFields = ["Id", "DropPresentationId"];
    private static readonly string[] DropPresentationFields = ["Id", "TexturePath", "Tint"];
    private static readonly string[] TabFields = ["Id", "DisplayName", "Description", "Icon"];
    private static readonly string[] IngredientFields = ["BaseValue", "OfferedModifierIds", "SubcategoryId"];
    private static readonly string[] ResourceFields = ["BaseValue", "SubcategoryId"];
    private static readonly string[] EngineFields = ["Speed", "AfterBurnerSpeed", "RotationSpeed", "Acceleration",
        "AfterBurnerAcceleration", "EnergyConsumption", "AfterBurnerEnergyConsumption"];
    private static readonly string[] HullFields = ["Armor"];
    private static readonly string[] ShieldFields = ["ShieldCapacity", "ShieldRegenerationPerSecond", "ShieldRecoveryPerSecond",
        "EnergyPerShieldPoint", "DownTime", "EnergyConsumption"];
    private static readonly string[] ReactorFields = ["EnergyProduction"];
    private static readonly string[] BatteryFields = ["EnergyStorage", "EnergyConsumption"];
    private static readonly string[] RadarScannerFields = ["Range", "EnergyConsumption"];
    private static readonly string[] HightechFields = ["Archetype", "EnergyConsumption", "ArmorFlat", "ArmorFraction",
        "EnergyStorageFlat", "EnergyStorageFraction", "EnergyProductionFlat", "EnergyProductionFraction", "HeavyWeaponUpgrade"];
    private static readonly string[] ToolFixtureFields = ["ToolSlots"];
    private static readonly string[] ConsumableFields = ["EffectColor"];
    private static readonly string[] DroneFields = [.. ConsumableFields, "Targets", "AffectedTargets"];
    private static readonly string[] ToolFields = ["ActiveIcon", "Archetype", "DeliveryType", "Targets", "PresentationId", "Range", "EnergyConsumption", "EnergyPerSec", "PulseInterval"];
    private static readonly string[] MiningFields = [.. ToolFields, "Impact", "EfficiencyPercent"];
    private static readonly string[] RepairingFields = [.. ToolFields, "Repaired"];
    private static readonly string[] WeaponFields = ["Archetype", "DeliveryType", "Targets", "AffectedTargets", "ProjectileId", "PresentationId", "DamageSource", "Damage", "AttackSpeed", "Range", "SpreadDegrees", "EnergyConsumption", "Supply"];
    private static readonly string[] TurretFields = [.. WeaponFields, "TurretPresentationId"];
    private static readonly string[] AmmunitionFields = ["Mode", "AmmoCapacity", "ReloadDuration"];
    private static readonly string[] EnergyFields = ["Mode", "EnergyPerShot"];
    private static readonly string[] GrantFields = ["BehaviourId", "While", "Lifetime"];

    internal static ItemDropPresentationDefinition ParseDropPresentation(JToken row)
    {
        CheckFields((JObject)row, DropPresentationFields);
        var path = RequiredString(row, "TexturePath");
        if (!DropTextureLoader.IsValidPath(path))
            throw new ArgumentException($"TexturePath: invalid pickup PNG path '{path}'.");
        return new(Identifier(row["Id"], "Id"), path,
            row["Tint"] == null ? null : GameplayDefinitionParser.Tint(row, "Tint"));
    }

    internal static ItemCategoryDefinition ParseCategory(JToken row, Func<string, IconDefinition> resolveIcon,
        DefinitionSet<ItemDropPresentationDefinition> drops)
    {
        var id = RequiredString(row, "Id");
        FieldsFor(id);
        var hasSubcategories = id is "resource" or "shard" or "stardust";
        CheckFields((JObject)row, CategoryFields, hasSubcategories ? CategorizedDropFields : DirectDropFields);
        var (canStack, limit) = ResolveStacking(row, false, 1);
        if (id == "turret" && (row["TabCategoryId"] != null || canStack))
            throw new ArgumentException("Turrets cannot stack or have a TabCategoryId.");
        return new ItemCategoryDefinition(id, RequiredString(row, "DisplayName"),
            resolveIcon(row["Icon"] is null ? "IconsOne.Software.WarningSignCircleQuestionMarkHelp" : IconKey(row)))
        {
            DropPresentation = hasSubcategories ? null : GameplayDefinitionParser.RequiredReference(row, "DropPresentationId", drops),
            Subcategories = hasSubcategories ? ReadSubcategories(row, drops) : null,
            Description = RequiredString(row, "Description"),
            TabCategoryId = id == "turret" ? null : RequiredString(row, "TabCategoryId"),
            EquipmentCategoryId = row["EquipmentCategoryId"] is null ? null : RequiredString(row, "EquipmentCategoryId"),
            CanStack = canStack,
            StackLimit = limit
        };
    }

    internal static ItemTabDefinition ParseTab(JToken row, Func<string, IconDefinition> resolveIcon)
    {
        CheckFields((JObject)row, TabFields);
        return new ItemTabDefinition(RequiredString(row, "Id"), RequiredString(row, "DisplayName"),
            RequiredString(row, "Description"), resolveIcon(IconKey(row)));
    }

    internal static ItemDefinition ParseItem(JToken row,
        Func<string, ItemCategoryDefinition> resolveCategory, Func<string, IconDefinition> resolveIcon,
        WeaponCatalogues weapons, CatalogueSource? source = null)
    {
        var categoryId = RequiredString(row, "CategoryId");
        ItemCategoryDefinition category;
        try { category = resolveCategory(categoryId); }
        catch (KeyNotFoundException error)
        {
            throw new ArgumentException($"CategoryId: unknown category '{categoryId}'.", error);
        }
        if (source != null && !ItemCatalogueLoader.AcceptsCategory(source, categoryId))
            throw new ArgumentException($"CategoryId '{categoryId}' is incompatible with {source.FileName}.");
        CheckFields((JObject)row, CommonFields, FieldsFor(categoryId));
        string? subcategoryId = null;
        ItemDropPresentationDefinition drop;
        if (category.Subcategories is { } subcategories)
        {
            subcategoryId = Identifier(row["SubcategoryId"], "SubcategoryId");
            if (!subcategories.TryGetValue(subcategoryId, out var presentation))
                throw new ArgumentException($"Unknown SubcategoryId '{subcategoryId}' in category '{categoryId}'.");
            drop = presentation;
        }
        else drop = category.DropPresentation ?? throw new ArgumentException($"Category '{categoryId}' requires DropPresentationId.");
        var (canStack, limit) = ResolveStacking(row, category.CanStack, category.StackLimit);
        var id = RequiredString(row, "Id");
        var name = RequiredString(row, "DisplayName");
        var description = RequiredString(row, "Description");
        var icon = row["Icon"] is null || row["Icon"]!.Type == JTokenType.Null
            ? category.Icon!
            : resolveIcon(IconKey(row));
        var activeIcon = row["ActiveIcon"] == null ? null : resolveIcon(IconKey(row, "ActiveIcon"));
        var equipment = IsEquipmentCategory(categoryId);
        if (equipment && category.EquipmentCategoryId is null)
            throw new ArgumentException($"CategoryId: equipment category '{categoryId}' requires EquipmentCategoryId.");
        if (!equipment && (row["Tier"] != null || category.EquipmentCategoryId != null))
            throw new ArgumentException("Tier and EquipmentCategoryId are only supported on equipment.");
        if (equipment && row["Tier"]?.Type != JTokenType.Integer)
            throw new ArgumentException("Tier: expected an integer.");
        int? tier = equipment ? Integer(row, "Tier", 1, 5) : null;
        var mass = BoundedNumber(row, "Mass", float.MaxValue / 2);
        var abilities = GameplayDefinitionParser.Abilities(row["Abilities"]);
        if (equipment && canStack) throw new ArgumentException("Equipment cannot stack.");
        if (categoryId is "drone" or "kit" or "psionic_runtime")
        {
            if (abilities.Length != 1 || abilities[0].CooldownMs <= 0)
                throw new ArgumentException($"Item '{id}' requires one ability with a positive cooldown.");
            if (categoryId == "psionic_runtime")
            {
                var paid = false;
                foreach (var cost in abilities[0].Costs)
                    if (cost.StatId == "energy_storage" && cost.Amount > 0) paid = true;
                if (!paid || canStack)
                    throw new ArgumentException($"Runtime '{id}' requires a positive energy cost and cannot stack.");
            }
        }
        else if (!equipment && abilities.Length != 0)
            throw new ArgumentException($"Item '{id}' cannot provide abilities.");
        RuntimeSlotDefinition? runtimeSlots = null;
        if (row["RuntimeSlots"] != null)
        {
            if (!equipment || row["RuntimeSlots"] is not JObject slots)
                throw new ArgumentException($"Item '{id}' cannot define RuntimeSlots.");
            CheckFields(slots, ["Count", "CategoryId"], prefix: "RuntimeSlots.");
            var accepted = RequiredString(slots, "CategoryId");
            try
            {
                if (resolveCategory(accepted).Id != "psionic_runtime")
                    throw new ArgumentException($"Item '{id}' invalid RuntimeSlots.CategoryId '{accepted}'.");
            }
            catch (KeyNotFoundException error)
            {
                throw new ArgumentException($"Item '{id}' unknown RuntimeSlots.CategoryId '{accepted}'.", error);
            }
            runtimeSlots = new(Integer(slots, "Count", 1, RuntimeSlotDefinition.Maximum), accepted);
        }
        var grants = ReadGrants(row);
        ItemDefinition item = categoryId switch
        {
            "engine" => new EngineItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, Speed = BoundedNumber(row, "Speed", float.MaxValue), AfterBurnerSpeed = BoundedNumber(row, "AfterBurnerSpeed", float.MaxValue),
                RotationSpeed = BoundedNumber(row, "RotationSpeed", float.MaxValue), Acceleration = BoundedNumber(row, "Acceleration", float.MaxValue),
                AfterBurnerAcceleration = BoundedNumber(row, "AfterBurnerAcceleration", float.MaxValue),
                EnergyConsumption = Number(row, "EnergyConsumption"),
                AfterBurnerEnergyConsumption = Number(row, "AfterBurnerEnergyConsumption")
            },
            _ when HullItemDefinition.IsHullCategory(categoryId) =>
                new HullItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
                {
                    Mass = mass, Armor = Number(row, "Armor")
                },
            "shield_generator" => new ShieldGeneratorItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, ShieldCapacity = Number(row, "ShieldCapacity"),
                EnergyPerShieldPoint = Number(row, "EnergyPerShieldPoint"),
                ShieldRegenerationPerSecond = Number(row, "ShieldRegenerationPerSecond", positive: true),
                ShieldRecoveryPerSecond = Number(row, "ShieldRecoveryPerSecond", positive: true),
                DownTime = BoundedNumber(row, "DownTime", long.MaxValue / 60d), EnergyConsumption = Number(row, "EnergyConsumption")
            },
            "reactor" => new ReactorItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, EnergyProduction = Number(row, "EnergyProduction")
            },
            "battery" => new BatteryItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, EnergyStorage = Number(row, "EnergyStorage"), EnergyConsumption = Number(row, "EnergyConsumption")
            },
            "radar_scanner" => new RadarScannerItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, Range = Number(row, "Range"), EnergyConsumption = Number(row, "EnergyConsumption")
            },
            "hightech_slot" => new HightechItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Archetype = RequiredString(row, "Archetype"),
                Mass = mass, EnergyConsumption = Number(row, "EnergyConsumption"),
                ArmorFlat = OptionalNumber(row, "ArmorFlat"), ArmorFraction = OptionalNumber(row, "ArmorFraction"),
                EnergyStorageFlat = OptionalNumber(row, "EnergyStorageFlat"), EnergyStorageFraction = OptionalNumber(row, "EnergyStorageFraction"),
                EnergyProductionFlat = OptionalNumber(row, "EnergyProductionFlat"), EnergyProductionFraction = OptionalNumber(row, "EnergyProductionFraction"),
                HeavyWeaponUpgrade = row["HeavyWeaponUpgrade"]?.Type switch
                {
                    null => false,
                    JTokenType.Boolean => (bool)row["HeavyWeaponUpgrade"]!,
                    _ => throw new ArgumentException("HeavyWeaponUpgrade: expected a boolean.")
                }
            },
            "tool_fixture" => new ToolFixtureItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, ToolSlots = Integer(row, "ToolSlots", 0, 9)
            },
            "mining_lasers" => new MiningLaserItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                ActiveIcon = activeIcon,
                Targets = TargetCategoryParser.Read(row, "Targets"),
                Presentation = weapons.Presentations.Tool(RequiredString(row, "PresentationId")),
                Mass = mass, Range = Number(row, "Range", positive: true),
                EnergyConsumption = Number(row, "EnergyConsumption"),
                EnergyPerSec = Number(row, "EnergyPerSec"), PulseInterval = ReadPulseInterval(row, "MiningLaser"),
                Impact = Number(row, "Impact"), EfficiencyPercent = BoundedNumber(row, "EfficiencyPercent", 100)
            },
            "repairing_lasers" => new RepairingLaserItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                ActiveIcon = activeIcon,
                Targets = TargetCategoryParser.Read(row, "Targets"),
                Presentation = weapons.Presentations.Tool(RequiredString(row, "PresentationId")),
                Mass = mass, Range = Number(row, "Range", positive: true),
                EnergyConsumption = Number(row, "EnergyConsumption"),
                EnergyPerSec = Number(row, "EnergyPerSec"), PulseInterval = ReadPulseInterval(row, "RepairingLaser"),
                Repaired = Number(row, "Repaired")
            },
            "light_weapon" or "medium_weapon" or "heavy_weapon" or "turret" => ReadWeapon(),
            "shard" => new ShardItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, BaseValue = ReadBaseValue(row),
                OfferedModifierIds = EquipmentCatalogueLoader.Strings(row, "OfferedModifierIds")
            },
            "stardust" => new StardustItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, BaseValue = ReadBaseValue(row),
                OfferedModifierIds = EquipmentCatalogueLoader.Strings(row, "OfferedModifierIds")
            },
            "psionic_runtime" => new PsionicRuntimeItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon) { Mass = mass },
            "drone" or "kit" => new ConsumableItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass,
                EffectColor = GameplayDefinitionParser.Tint(row, "EffectColor"),
                Targets = categoryId == "kit" ? TargetCategories.Self : TargetCategoryParser.Read(row, "Targets"),
                AffectedTargets = row["AffectedTargets"] == null ? null : TargetCategoryParser.Read(row, "AffectedTargets", allowEmpty: true)
            },
            "resource" => new ResourceItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, BaseValue = ReadBaseValue(row)
            },
            "material" => new MaterialItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon) { Mass = mass },
            "product" => new ProductItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon) { Mass = mass },
            _ => throw new ArgumentException($"CategoryId: unsupported category '{categoryId}'.")
        };
        if (item is MiningLaserItemDefinition { Targets: not TargetCategories.Neutral })
            throw new ArgumentException("Targets: mining lasers require Neutral for asteroids.");
        if (item is ToolItemDefinition tool &&
            (!double.IsFinite(tool.EnergyConsumption + tool.EnergyPerSec) || tool.Range > float.MaxValue / 4 ||
             tool is RepairingLaserItemDefinition repair && !double.IsFinite(repair.Repaired * tool.PulseInterval)))
            throw new ArgumentException("Tool values exceed runtime numeric bounds.");
        return item with
        {
            Tier = tier, CategoryId = categoryId, SubcategoryId = subcategoryId, DropPresentation = drop,
            Abilities = abilities, RuntimeSlots = runtimeSlots, BehaviourGrants = grants
        };

        WeaponItemDefinition ReadWeapon()
        {
            var delivery = ReadDelivery(row);
            if (delivery == WeaponDeliveryType.Projectile && row["Range"] != null)
                throw new ArgumentException("Range: only valid for hitscan delivery. Projectile flight uses MaxLifetimeMs.");
            var (projectile, affectedTargets) = weapons.ReadProjectile(row, delivery);
            var source = weapons.DamageSource(RequiredString(row, "DamageSource"));
            var targets = TargetCategoryParser.Read(row, "Targets");
            var supply = ReadSupply(row);
            var turret = GameplayDefinitionParser.OptionalReference(row, "TurretPresentationId", weapons.TurretPresentations);
            if (categoryId == "turret" && (turret == null || canStack || delivery != WeaponDeliveryType.HitScan ||
                targets != TargetCategories.Enemy || supply is not EnergySupplyDefinition))
                throw new ArgumentException("Turrets require TurretPresentationId, Enemy targeting and energy-powered hitscan delivery.");
            return new WeaponItemDefinition(id, name, category.DisplayName, description, canStack, limit, icon)
            {
                Mass = mass, Archetype = RequiredString(row, "Archetype"), DeliveryType = delivery,
                SetBonusPercent = categoryId is "light_weapon" or "medium_weapon"
                    ? GameplayDefinitionParser.RequiredReference(row, "Archetype", weapons.Archetypes).SetBonusPercent : 0,
                Targets = targets, AffectedTargets = affectedTargets, TurretPresentation = turret,
                Projectile = projectile,
                Presentation = weapons.Presentation(RequiredString(row, "PresentationId"), delivery), DamageSource = source.Id,
                ShieldDamageMultiplier = source.ShieldDamageMultiplier, HullDamageMultiplier = source.HullDamageMultiplier,
                ArmorPenetrationPercent = source.ArmorPenetrationPercent,
                AllowArmorPenetrationModifiers = source.AllowArmorPenetrationModifiers,
                Damage = Number(row, "Damage"), AttackSpeed = Number(row, "AttackSpeed", positive: true),
                Range = projectile == null ? Number(row, "Range", positive: true) : double.PositiveInfinity,
                SpreadDegrees = ReadSpread(row),
                EnergyConsumption = Number(row, "EnergyConsumption"), Supply = supply
            };
        }
    }

    internal static bool IsEquipmentCategory(string categoryId) => HullItemDefinition.IsHullCategory(categoryId) || categoryId is
        "engine" or "shield_generator" or "reactor" or "battery" or "radar_scanner" or
        "hightech_slot" or "tool_fixture" or "mining_lasers" or "repairing_lasers" or
        "light_weapon" or "medium_weapon" or "heavy_weapon";

    private static string[] FieldsFor(string categoryId) => categoryId switch
    {
        "engine" => EngineFields,
        _ when HullItemDefinition.IsHullCategory(categoryId) => HullFields,
        "shield_generator" => ShieldFields,
        "reactor" => ReactorFields,
        "battery" => BatteryFields,
        "radar_scanner" => RadarScannerFields,
        "hightech_slot" => HightechFields,
        "tool_fixture" => ToolFixtureFields,
        "mining_lasers" => MiningFields,
        "repairing_lasers" => RepairingFields,
        "light_weapon" or "medium_weapon" or "heavy_weapon" => WeaponFields,
        "turret" => TurretFields,
        "resource" => ResourceFields,
        "shard" or "stardust" => IngredientFields,
        "drone" => DroneFields,
        "kit" => ConsumableFields,
        "psionic_runtime" or "material" or "product" => Array.Empty<string>(),
        _ => throw new ArgumentException($"CategoryId: unsupported category '{categoryId}'.")
    };

    private static IReadOnlyDictionary<string, ItemDropPresentationDefinition> ReadSubcategories(
        JToken row, DefinitionSet<ItemDropPresentationDefinition> drops)
    {
        if (row["Subcategories"] is not JArray { Count: > 0 } entries)
            throw new ArgumentException("Subcategories: expected a nonempty array.");
        var result = new Dictionary<string, ItemDropPresentationDefinition>(entries.Count, StringComparer.Ordinal);
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i] is not JObject entry)
                throw new ArgumentException($"Subcategories[{i}]: expected an object.");
            CheckFields(entry, SubcategoryFields, prefix: $"Subcategories[{i}].");
            var id = Identifier(entry["Id"], $"Subcategories[{i}].Id");
            var dropId = Identifier(entry["DropPresentationId"], $"Subcategories[{i}].DropPresentationId");
            if (!drops.TryGetById(dropId, out var presentation))
                throw new ArgumentException($"Subcategory '{id}': unknown DropPresentationId '{dropId}'.");
            if (!result.TryAdd(id, presentation))
                throw new ArgumentException($"Subcategories: duplicate Id '{id}'.");
        }
        return result.AsReadOnly();
    }

    private static long ReadBaseValue(JToken row)
    {
        var value = Number(row, "BaseValue", positive: true);
        if (value != Math.Truncate(value) || value > EconomySystem.ResourcePricing.MaxBaseValue)
            throw new ArgumentException("BaseValue: exceeds supported pricing bounds.");
        return checked((long)value);
    }

    private static double ReadPulseInterval(JToken row, string archetype)
    {
        if (RequiredString(row, "Archetype") != archetype || ReadDelivery(row) != WeaponDeliveryType.HitScan)
            throw new ArgumentException("Tool Archetype or DeliveryType is unsupported.");
        var interval = Number(row, "PulseInterval", positive: true);
        if (interval < 1d / 60 || interval > long.MaxValue / 60d / 2)
            throw new ArgumentException("PulseInterval exceeds the supported simulation range.");
        return interval;
    }

    private static void CheckFields(JObject row, string[] allowed, string[]? additional = null, string prefix = "")
    {
        foreach (var property in row.Properties())
        {
            if (Array.IndexOf(allowed, property.Name) >= 0 || additional != null && Array.IndexOf(additional, property.Name) >= 0) continue;
            throw new ArgumentException($"{prefix}{property.Name}: unexpected field in the current item schema.");
        }
    }

    private static string RequiredString(JToken row, string field)
    {
        if (row[field]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)row[field]))
            throw new ArgumentException($"{field}: required nonempty string.");
        return (string)row[field]!;
    }

    private static string IconKey(JToken row, string field = "Icon")
    {
        var key = RequiredString(row, field);
        if (!Regex.IsMatch(key, @"\AIcons(?:One|Two)\.[A-Za-z][A-Za-z0-9_]*\.[A-Za-z][A-Za-z0-9_]*\z"))
            throw new ArgumentException($"{field}: expected an IconsOne.Group.Name or IconsTwo.Group.Name icon key.");
        return key;
    }

    private static double BoundedNumber(JToken row, string field, double maximum)
    {
        var value = Number(row, field);
        if (value > maximum) throw new ArgumentException($"{field}: exceeds the runtime maximum {maximum}.");
        return value;
    }

    private static double OptionalNumber(JToken row, string field) => row[field] == null ? 0 : Number(row, field);

    private static double Number(JToken row, string field, bool positive = false)
    {
        if (row[field]?.Type is not (JTokenType.Integer or JTokenType.Float))
            throw new ArgumentException($"{field}: invalid value; expected a finite number.");
        var value = (double)row[field]!;
        if (!double.IsFinite(value) || (positive ? value <= 0 : value < 0))
            throw new ArgumentException($"{field}: invalid value; expected a finite {(positive ? "positive" : "nonnegative")} number.");
        return value;
    }

    private static int Integer(JToken row, string field, int minimum, int maximum)
    {
        var value = Number(row, field);
        if (value != Math.Truncate(value) || value < minimum || value > maximum)
            throw new ArgumentException($"{field}: invalid value; expected an integer between {minimum} and {maximum}.");
        return (int)value;
    }

    private static (bool CanStack, int StackLimit) ResolveStacking(JToken row, bool defaultCanStack, int defaultLimit)
    {
        if (row["CanStack"] != null && row["StackLimit"] != null)
            throw new ArgumentException("CanStack/StackLimit: specify only one stacking setting.");
        var canStack = defaultCanStack;
        var limit = defaultLimit;
        if (row["CanStack"] is { } toggle)
        {
            if (toggle.Type != JTokenType.Boolean) throw new ArgumentException("CanStack: expected a boolean.");
            canStack = (bool)toggle;
            limit = canStack ? int.MaxValue : 1;
        }
        else if (row["StackLimit"] != null)
        {
            canStack = true;
            limit = Integer(row, "StackLimit", 0, int.MaxValue - 1);
        }
        if (canStack ? limit < 2 : limit != 1)
            throw new ArgumentException("CanStack/StackLimit: resolved stacking configuration is inconsistent.");
        return (canStack, limit);
    }

    private static WeaponDeliveryType ReadDelivery(JToken row) => RequiredString(row, "DeliveryType") switch
    {
        "HitScan" => WeaponDeliveryType.HitScan,
        "Projectile" => WeaponDeliveryType.Projectile,
        var delivery => throw new ArgumentException($"DeliveryType: unsupported value '{delivery}'.")
    };

    private static double ReadSpread(JToken row)
    {
        if (row["SpreadDegrees"] is null) return 0;
        var spread = Number(row, "SpreadDegrees");
        if (spread > 180) throw new ArgumentException("SpreadDegrees: invalid value; expected 0..180.");
        return spread;
    }

    private static WeaponSupplyDefinition ReadSupply(JToken row)
    {
        if (row["Supply"] is not JObject supply) throw new ArgumentException("Supply: required object.");
        try
        {
            switch (RequiredString(supply, "Mode"))
            {
                case "Ammunition":
                    CheckFields(supply, AmmunitionFields);
                    return new AmmunitionSupplyDefinition(Integer(supply, "AmmoCapacity", 1, int.MaxValue),
                        Number(supply, "ReloadDuration", positive: true));
                case "Energy":
                    CheckFields(supply, EnergyFields);
                    return new EnergySupplyDefinition(Number(supply, "EnergyPerShot", positive: true));
                default:
                    throw new ArgumentException("Mode: expected Ammunition or Energy.");
            }
        }
        catch (ArgumentException error)
        {
            throw new ArgumentException($"Supply.{error.Message}", error);
        }
    }

    private static IReadOnlyList<ItemBehaviourGrant> ReadGrants(JToken row)
    {
        if (row["BehaviourGrants"] is null) return Array.Empty<ItemBehaviourGrant>();
        if (row["BehaviourGrants"] is not JArray grants || grants.Count == 0)
            throw new ArgumentException("BehaviourGrants: expected a nonempty array.");
        var result = new ItemBehaviourGrant[grants.Count];
        for (var i = 0; i < grants.Count; i++)
        {
            if (grants[i] is not JObject grant) throw new ArgumentException($"BehaviourGrants[{i}]: expected an object.");
            CheckFields(grant, GrantFields, prefix: $"BehaviourGrants[{i}].");
            var id = Identifier(grant["BehaviourId"], $"BehaviourGrants[{i}].BehaviourId");
            var whileMode = RequiredString(grant, "While") switch
            {
                "Carried" => BehaviourGrantWhile.Carried,
                "Equipped" => BehaviourGrantWhile.Equipped,
                _ => throw new ArgumentException($"BehaviourGrants[{i}].While: expected Carried or Equipped.")
            };
            if (RequiredString(grant, "Lifetime") != "WhileSourceActive")
                throw new ArgumentException($"BehaviourGrants[{i}].Lifetime: expected WhileSourceActive.");
            result[i] = new ItemBehaviourGrant(id, whileMode, BehaviourGrantLifetime.WhileSourceActive);
        }
        return Array.AsReadOnly(result);
    }

    private static string Identifier(JToken? token, string field)
    {
        if (token?.Type != JTokenType.String || string.IsNullOrEmpty((string?)token))
            throw new ArgumentException($"{field}: required identifier.");
        var id = (string)token!;
        if (id.Length > 64) throw new ArgumentException($"{field}: identifier exceeds 64 characters.");
        if (id[0] is < 'a' or > 'z') throw new ArgumentException($"{field}: invalid identifier '{id}'.");
        for (var i = 1; i < id.Length; i++)
            if (id[i] is not (>= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))
                throw new ArgumentException($"{field}: invalid identifier '{id}'.");
        return id;
    }
}
