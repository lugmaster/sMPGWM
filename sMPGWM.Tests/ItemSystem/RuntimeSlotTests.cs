using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class RuntimeSlotTests
{
    private const string Infection = "psionic_runtime_infection";
    private const string Dispel = "psionic_runtime_remove_disrupted";
    private const string Amplifier = "psionic_amplifier";

    [Test]
    public void FullCargoSwapIsAtomicAndOnlyCastingSlotIsLocked()
    {
        var items = GameplayTestData.Load().Items;
        var store = new ItemStore();
        var cargo = store.CreateContainer(1);
        var equipment = store.CreateContainer(1);
        ItemEntity Create(string id) => new(ItemEntityId.Create(), items.GetById(id), 1);
        var module = Create(Amplifier);
        module.RuntimeSlots[0] = Create(Infection);
        module.RuntimeSlots[0]!.CooldownDeadlineTicks[0] = 180;
        module.RuntimeSlots[1] = Create(Dispel);
        module.RuntimeSlots[2] = Create("psionic_runtime_remove_infection");
        var replacement = Create("psionic_runtime_psionic_drain");
        Assert.That(store.Confirm(cargo, [replacement], 1, equipment, [module], 1), Is.True);
        TransferResult Change(int slot, long tick, ItemEntityId? item, long revision) =>
            store.TransferRuntime(new(cargo.Id, 0), new(equipment.Id, 0), item, module.Id, slot, revision, revision, tick, true);
        Assert.That(Change(0, 179, replacement.Id, 1), Is.EqualTo(TransferResult.IncompatiblePlacement));
        Assert.That(Change(1, 179, null, 1), Is.EqualTo(TransferResult.StaleEntity));
        Assert.That(store.GetItem(module.Id), Is.SameAs(module));
        Assert.That(Change(1, 179, replacement.Id, 1), Is.EqualTo(TransferResult.Success));
        Assert.That(cargo.Slots[0], Is.EqualTo(module.RuntimeSlots[1]!.Id));
        Assert.That(store.GetItem(module.Id).TryGetAbility("removeDisrupted", out _, out _), Is.False);
        Assert.That(store.GetItem(module.Id).TryGetAbility("psionic_drain", out var installed, out _), Is.True);
        Assert.That(installed!.Id, Is.EqualTo(replacement.Id));
        Assert.That(Change(0, 180, cargo.Slots[0], 1), Is.EqualTo(TransferResult.StaleRevision));
        Assert.That(Change(0, 180, cargo.Slots[0], 2), Is.EqualTo(TransferResult.Success));
        Assert.That(cargo.Slots[0], Is.EqualTo(module.RuntimeSlots[0]!.Id));
        Assert.That(store.GetItem(cargo.Slots[0]!.Value).CooldownDeadlineTicks[0], Is.EqualTo(180));
        Assert.That(store.GetItem(module.Id).TryGetAbility("infection", out _, out _), Is.False);
    }

    [Test]
    public void InstalledIdentityCannotAlsoOccupyInventoryOrAnotherModule()
    {
        var items = GameplayTestData.Load().Items;
        var store = new ItemStore();
        var cargo = store.CreateContainer(1);
        var equipment = store.CreateContainer(1);
        var first = new ItemEntity(ItemEntityId.Create(), items.GetById(Amplifier), 1);
        var second = new ItemEntity(ItemEntityId.Create(), items.GetById(Amplifier), 1);
        var runtime = new ItemEntity(ItemEntityId.Create(), items.GetById(Infection), 1);
        first.RuntimeSlots[0] = second.RuntimeSlots[2] = runtime;
        Assert.That(store.Confirm(cargo, [runtime], 1, equipment, [first], 1), Is.False);
        Assert.That(store.Confirm(cargo, [second], 1, equipment, [first], 1), Is.False);
        Assert.That(store.Confirm([new(equipment, [first], 1)]), Is.True);
        Assert.That(store.Confirm([new(cargo, [runtime], 1)]), Is.False);
        var snapshot = store.Capture(equipment);
        runtime.CooldownDeadlineTicks[0] = 300;
        Assert.That(snapshot.Slots[0]!.RuntimeSlots[0]!.CooldownDeadlineTicks[0], Is.Zero);
        var changed = first.Copy();
        changed.RuntimeSlots[0] = null;
        Assert.That(store.Confirm([new(equipment, [changed], 1)]), Is.False);
    }

    [Test]
    public void ReplicaCannotResetRuntimeTimerOrChangeDefinitionDuringTransfer()
    {
        var items = GameplayTestData.Load().Items;
        var store = new ItemStore();
        var cargo = store.CreateContainer(1);
        var equipment = store.CreateContainer(1);
        var module = new ItemEntity(ItemEntityId.Create(), items.GetById(Amplifier), 1);
        var runtime = new ItemEntity(ItemEntityId.Create(), items.GetById(Infection), 1);
        module.RuntimeSlots[0] = runtime;
        runtime.CooldownDeadlineTicks[0] = 200;
        Assert.That(store.Confirm(cargo, [null], 1, equipment, [module], 1), Is.True);
        var removed = module.Copy();
        removed.RuntimeSlots[0] = null;
        var changed = new ItemEntity(runtime.Id, items.GetById(Dispel), 1);
        Assert.That(store.Confirm(cargo, [changed], 2, equipment, [removed], 2), Is.False);
        Assert.That(equipment.Revision, Is.EqualTo(1));
        var stale = new ItemEntity(runtime.Id, items.GetById(Infection), 1);
        Assert.That(store.Confirm(cargo, [stale], 2, equipment, [removed], 2), Is.True);
        Assert.That(store.GetItem(runtime.Id).CooldownDeadlineTicks[0], Is.EqualTo(200));
        var reinstalled = module.Copy();
        reinstalled.RuntimeSlots[0]!.CooldownDeadlineTicks[0] = 0;
        Assert.That(store.Confirm(cargo, [null], 3, equipment, [reinstalled], 3), Is.True);
        Assert.That(store.GetItem(module.Id).RuntimeSlots[0]!.CooldownDeadlineTicks[0], Is.EqualTo(200));
    }

    [Test]
    public void UnfamiliarRuntimeAndDroneLoadWithTheirOwnCostsAndLocalizedCategory()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "item_category_definitions.yml")
                GameplayTestData.Find((JArray)document["Categories"]!, "drone")["DisplayName"] = "Drohnen";
            if (file is not ("psionic_runtime.yml" or "consumable.yml")) return;
            var rows = (JArray)document["Items"]!;
            var runtime = file == "psionic_runtime.yml";
            var copy = (JObject)GameplayTestData.Find(rows, runtime ? Infection : "repair_drone").DeepClone();
            copy["Id"] = runtime ? "unfamiliar_runtime" : "unfamiliar_drone";
            var entry = copy["Abilities"]![0]!;
            entry["CooldownMs"] = 1500;
            entry["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 9 });
            rows.Add(copy);
        });
        var drone = data.Items.GetById("unfamiliar_drone");
        Assert.That(ItemHotbarPolicy.IsConsumable(drone), Is.True);
        Assert.That(drone.Abilities[0].EnergyCost, Is.EqualTo(9));
        Assert.That(drone.Abilities[0].CooldownTicks, Is.EqualTo(90));
        var module = new ItemEntity(ItemEntityId.Create(), data.Items.GetById(Amplifier), 1);
        var variant = data.Items.GetById("unfamiliar_runtime");
        Assert.That(module.CanInstall(1, variant), Is.True);
        module.RuntimeSlots[1] = new ItemEntity(ItemEntityId.Create(), variant, 1);
        Assert.That(module.CanInstall(0, data.Items.GetById(Infection)), Is.False);
        Assert.That(module.GetAbility(0).EnergyCost, Is.EqualTo(9));
    }

    [TestCase(Infection, Dispel, true)]
    [TestCase(Infection, Infection, false)]
    [TestCase(Infection, "repair_drone", false)]
    [TestCase(Infection, "missing_runtime", false)]
    public void LoadoutSupportsEmptyPositionsAndRejectsBadRuntimeReferences(string first, string last, bool valid)
    {
        GameplayCatalogues Load() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var row = GameplayTestData.Find((JArray)document["Loadouts"]!, "starter");
            ((JArray)row["Equipment"]!).Add(new JObject
            {
                ["Slot"] = "hightech_slot_1", ["ItemId"] = Amplifier,
                ["RuntimeIds"] = new JArray(first, JValue.CreateNull(), last)
            });
            row["SelectedAbilities"] = new JArray(new JObject
                { ["Kind"] = "Equipment", ["Key"] = "hightech_slot_1", ["AbilityId"] = "infection" });
        });
        if (valid)
        {
            var data = Load();
            var loadout = data.Loadouts.GetById("starter");
            LoadoutDefinitionValidator.ValidateAbilities(loadout, data);
            Assert.That(loadout.Equipment[^1].RuntimeIds, Is.EqualTo(new string?[] { first, null, last }));
        }
        else Assert.Catch<ArgumentException>(() => Load());
    }
}
