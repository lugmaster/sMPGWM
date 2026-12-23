using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests.EquipmentSystem;

public sealed class EquipmentPowerBalanceTests
{
    private GameplayCatalogues _data = null!;

    [OneTimeSetUp]
    public void LoadCatalogue() => _data = GameplayTestData.Load();

    [Test]
    public void ShieldGeneratorsTradeAbilitiesAtEqualMassAndPower()
    {
        for (var tier = 1; tier <= 5; tier++)
        {
            var blocker = (ShieldGeneratorItemDefinition)Find("shield_generator", tier, "shieldBlock");
            var deflector = (ShieldGeneratorItemDefinition)Find("shield_generator", tier, "shieldRecharge");
            Assert.That(blocker.Abilities, Has.Length.EqualTo(1));
            Assert.That(deflector.Abilities, Has.Length.EqualTo(1));
            Assert.That(blocker.Abilities[0].CooldownMs, Is.Zero);
            Assert.That(blocker.Abilities[0].Costs, Is.Empty);
            Assert.That(blocker.Mass, Is.EqualTo(deflector.Mass));
            Assert.That(blocker.EnergyConsumption, Is.EqualTo(deflector.EnergyConsumption));
            Assert.That(blocker.ShieldCapacity, Is.EqualTo(deflector.ShieldCapacity));
            Assert.That(deflector.ShieldRegenerationPerSecond, Is.EqualTo(tier == 1 ? 4 : blocker.ShieldRegenerationPerSecond));
            Assert.That(deflector.ShieldRecoveryPerSecond, Is.EqualTo(tier == 1 ? 12 : deflector.ShieldRegenerationPerSecond * 2));
            Assert.That(blocker.ShieldRecoveryPerSecond, Is.EqualTo(blocker.ShieldRegenerationPerSecond * 2));
            Assert.That(blocker.ShieldRegenerationPerSecond, Is.EqualTo(new[] { 5, 7, 9, 12, 16 }[tier - 1]));
            Assert.That(blocker.DownTime, Is.EqualTo(deflector.DownTime));
        }
    }

    [Test]
    public void HighTechModuleUpgradesIncreasePassiveDemand()
    {
        foreach (var item in _data.Items.All)
        {
            if (item is not HightechItemDefinition upgrade || upgrade.Tier is not int tier || tier <= 1) continue;
            var previous = Find("hightech_slot", tier - 1, archetype: upgrade.Archetype);
            Assert.That(upgrade.EnergyConsumption, Is.GreaterThan(EquipmentStatCalculator.PassiveDemand(previous)), upgrade.Id);
        }
    }

    [Test]
    public void FullLoadoutGainsHeadroomWithTheFirstEngineUpgradeAndSupportsTwoUpgradesFromTierTwo()
    {
        var ship = _data.Ships.GetById("fighter_m");
        var slots = EquipmentSlotDefinition.Defaults;
        var equipment = new ItemEntity?[slots.Count];
        var upgrades = new List<double>();
        for (var tier = 1; tier <= 5; tier++)
        {
            upgrades.Clear();
            var activeDemand = 0d;
            for (var i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                if (slot.AcceptedCategory == "hightech_slot") continue;
                var categoryId = slot.Key switch
                {
                    "hull" => "heavy_hull",
                    "weapon_1" => "medium_weapon",
                    "weapon_2" => "light_weapon",
                    _ => slot.AcceptedCategory
                };
                var item = Find(categoryId, tier);
                equipment[i] = new ItemEntity(ItemEntityId.FromNetwork(i + 1), item, 1);
                if (item is ToolItemDefinition tool) activeDemand += tool.EnergyPerSec;
                if (item is WeaponItemDefinition weapon) activeDemand += PeakWeaponDraw(slot.Key, tier, weapon);
                if (tier == 5 || item is ReactorItemDefinition or HullItemDefinition or ToolFixtureItemDefinition) continue;
                var next = Find(categoryId, tier + 1);
                var extra = EquipmentStatCalculator.PassiveDemand(next) - EquipmentStatCalculator.PassiveDemand(item);
                if (tier == 1 && item is EngineItemDefinition) continue;
                Assert.That(extra, Is.Positive, next.Id);
                upgrades.Add(extra);
            }

            var stats = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, equipment, slots);
            var surplus = stats.EnergyProduction - stats.EnergyConsumption;
            Assert.That(surplus, Is.EqualTo(tier == 1 ? 3 : 40), $"Tier {tier}");
            if (tier == 5) continue;
            upgrades.Sort();
            if (tier == 1)
            {
                Assert.That(stats.GetEnergyConsumption(true) + activeDemand, Is.GreaterThan(stats.EnergyProduction));
                Assert.That(upgrades[0], Is.GreaterThan(surplus));
                var engine = Array.FindIndex(equipment, item => item?.ItemDefinition is EngineItemDefinition);
                equipment[engine] = new ItemEntity(ItemEntityId.FromNetwork(engine + 1), Find("engine", 2), 1);
                var upgraded = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, equipment, slots);
                Assert.That(stats.EnergyConsumption - upgraded.EnergyConsumption, Is.EqualTo(74));
                Assert.That(upgraded.GetEnergyConsumption(true) + activeDemand, Is.LessThan(upgraded.EnergyProduction));
                Assert.That(upgraded.EnergyConsumption + upgrades[^1], Is.LessThanOrEqualTo(upgraded.EnergyProduction));
                continue;
            }
            Assert.That(upgrades[^1] + upgrades[^2], Is.LessThanOrEqualTo(surplus), $"Tier {tier}");
            Assert.That(upgrades[0] + upgrades[1] + upgrades[2], Is.GreaterThan(surplus), $"Tier {tier}");
        }
    }

    private double PeakWeaponDraw(string slot, int tier, WeaponItemDefinition equipped)
    {
        var peak = 0d;
        foreach (var item in _data.Items.All)
        {
            if (item is not WeaponItemDefinition weapon || weapon.Tier != tier) continue;
            Assert.That(weapon.EnergyConsumption, Is.EqualTo(equipped.EnergyConsumption), weapon.Id);
            if (weapon.Supply is EnergySupplyDefinition supply && WeaponSlotPolicy.Accepts(slot, weapon.CategoryId, false))
                peak = Math.Max(peak, weapon.AttackSpeed * supply.EnergyPerShot);
        }
        return peak;
    }

    private ItemDefinition Find(string categoryId, int tier, string? ability = null, string? archetype = null)
    {
        foreach (var item in _data.Items.All)
        {
            if (item.CategoryId != categoryId || item.Tier != tier) continue;
            if (archetype != null && (item as HightechItemDefinition)?.Archetype != archetype) continue;
            if (ability == null || item.Abilities.Length > 0 && item.Abilities[0].AbilityId == ability) return item;
        }
        throw new AssertionException($"Missing tier {tier} {categoryId} {ability}");
    }
}
