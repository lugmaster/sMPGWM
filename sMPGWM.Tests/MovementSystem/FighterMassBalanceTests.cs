using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests.MovementSystem;

public sealed class FighterMassBalanceTests
{
    private static readonly string[] WeaponSizes = ["light_weapon", "medium_weapon", "heavy_weapon"];
    private GameplayCatalogues _data = null!;

    [OneTimeSetUp]
    public void LoadCatalogue() => _data = GameplayTestData.Load();

    [Test]
    public void WeaponsOfTheSameSizeAndTierHaveEqualMass()
    {
        foreach (var size in WeaponSizes)
        for (var tier = 1; tier <= 5; tier++)
        {
            double? mass = null;
            foreach (var item in _data.Items.All)
            {
                if (item.CategoryId != size || item.Tier != tier) continue;
                mass ??= item.Mass;
                Assert.That(item.Mass, Is.EqualTo(mass.Value), item.Id);
            }
            Assert.That(mass, Is.Not.Null, $"Missing {size} at tier {tier}");
        }
    }

    [TestCase("light_hull", false, "light", "very_light")]
    [TestCase("medium_hull", false, "medium", "light")]
    [TestCase("heavy_hull", false, "heavy", "medium")]
    [TestCase("heavy_hull", true, "very_heavy", "heavy")]
    public void EveryWeaponPairUsesTheEquippedMassForHandling(string hull, bool reinforced, string tierOne, string tierFive)
    {
        var fighter = _data.Ships.GetById("fighter_m");
        var slots = EquipmentSlotDefinition.Defaults;
        var pairs = 0;
        foreach (var first in WeaponSizes)
        foreach (var second in WeaponSizes)
        {
            if (!WeaponSlotPolicy.Accepts("weapon_1", first, reinforced) ||
                !WeaponSlotPolicy.Accepts("weapon_2", second, reinforced)) continue;
            pairs++;
            for (var tier = 1; tier <= 5; tier++)
            {
                var equipment = new ItemEntity?[slots.Count];
                for (var i = 0; i < slots.Count; i++)
                {
                    var slot = slots[i];
                    if (!reinforced && slot.AcceptedCategory == "hightech_slot") continue;
                    var categoryId = slot.Key switch
                    {
                        "hull" => hull,
                        "weapon_1" => first,
                        "weapon_2" => second,
                        _ => slot.AcceptedCategory
                    };
                    var item = FindItem(slot.Key, categoryId, tier);
                    Assert.That(slot.Accepts(item.CategoryId), Is.True, $"{item.Id} in {slot.Key}");
                    equipment[i] = new ItemEntity(ItemEntityId.Create(), item, 1);
                }

                Assert.That(WeaponSlotPolicy.Used(equipment), Is.EqualTo(WeaponSlotPolicy.MaxSlots));
                Assert.That(WeaponSlotPolicy.HasHeavyUpgrade(equipment), Is.EqualTo(reinforced));
                Assert.That(ToolSlotPolicy.Used(equipment), Is.EqualTo(2));
                Assert.That(ToolSlotPolicy.Capacity(equipment), Is.GreaterThanOrEqualTo(2));
                var fullClass = CheckMass("scanner and both tools");
                if (tier == 1) Assert.That(fullClass, Is.EqualTo(tierOne));
                if (tier == 5) Assert.That(fullClass, Is.EqualTo(tierFive));
                for (var i = 0; i < slots.Count; i++)
                    if (slots[i].IsToolSlot) equipment[i] = null;
                CheckMass("scanner only");
                for (var i = 0; i < slots.Count; i++)
                    if (slots[i].Key == "radar_scanner") equipment[i] = null;
                CheckMass("no scanner or tools");

                string CheckMass(string accessories)
                {
                    var expected = fighter.Mass;
                    foreach (var item in equipment)
                        if (item != null) expected += item.ItemDefinition.Mass;
                    var stats = EquipmentStatCalculator.Calculate(fighter.StatModifiers, fighter.Mass, equipment, slots);
                    Assert.That(stats.Mass, Is.EqualTo(expected), $"Tier {tier}, {first} + {second}, {accessories}");
                    return _data.MassClasses.Resolve((float)stats.Mass).Id;
                }
            }
        }
        Assert.That(pairs, Is.EqualTo(reinforced ? 6 : 2));
    }

    private ItemDefinition FindItem(string slot, string categoryId, int tier)
    {
        foreach (var item in _data.Items.All)
        {
            if (item.CategoryId != categoryId || item.Tier != tier) continue;
            if (slot == "hightech_slot_1" && item is not HightechItemDefinition { Archetype: "ArmorReinforcement" }) continue;
            if (slot == "hightech_slot_2" && item is not HightechItemDefinition { Archetype: "HeavyWeaponUpgrade" }) continue;
            return item;
        }
        throw new AssertionException($"Missing tier {tier} {categoryId} for {slot}");
    }
}
