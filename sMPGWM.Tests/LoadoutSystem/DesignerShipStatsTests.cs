using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests.LoadoutSystem;

public sealed class DesignerShipStatsTests
{
    [Test]
    public void DesignerFixturesMatchEveryBundledShipAndLoadout()
    {
        var data = GameplayTestData.Load();
        var definitions = EquipmentSlotDefinition.Defaults;
        var results = new JObject();
        foreach (var ship in data.Ships.All)
        {
            if (ship.Enemy != null) continue;
            var loadouts = new JObject();
            results.Add(ship.Id, loadouts);
            foreach (var loadout in data.Loadouts.All)
            {
                var equipment = new ItemEntity?[definitions.Count];
                foreach (var entry in loadout.Equipment)
                {
                    var slot = 0;
                    while (slot < definitions.Count && definitions[slot].Key != entry.Slot) slot++;
                    Assert.That(slot, Is.LessThan(definitions.Count), entry.Slot);
                    equipment[slot] = new ItemEntity(ItemEntityId.FromNetwork(slot + 1), data.Items.GetById(entry.ItemId), 1);
                }

                var stats = new StatsController();
                var inputs = EquipmentStatCalculator.Calculate(ship.StatModifiers, ship.Mass, equipment, definitions);
                stats.SetBaseStats(inputs with { HealthCapacity = ship.Health }, InstalledShipConfiguration.FromEquipment(equipment));
                var values = JObject.FromObject(stats.ResolvedShipStats);
                values.Remove(nameof(ResolvedShipStats.IsValid));
                values.Remove(nameof(ResolvedShipStats.ShieldFlatModifier));
                loadouts.Add(loadout.Id, values);
            }
        }

        const string filename = "ship_stats_expected.json";
        var fixture = Path.GetFullPath(Path.Combine(GameplayTestData.DirectoryPath, "../../../tools/game_data_designer/tests", filename));
        var json = results.ToString();
        if (File.Exists(fixture) && JToken.DeepEquals(JObject.Parse(File.ReadAllText(fixture)), JObject.Parse(json))) return;
        var actual = Path.Combine(TestContext.CurrentContext.WorkDirectory, filename);
        File.WriteAllText(actual, json + Environment.NewLine);
        Assert.Fail($"Bundled stats changed. Review {actual} against {fixture} and update the designer fixture.");
    }
}
