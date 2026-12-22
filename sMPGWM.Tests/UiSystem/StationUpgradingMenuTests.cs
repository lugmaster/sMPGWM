using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationUpgradingMenuTests
{
    [Test]
    public void FourIngredientsApplyTogetherAndSurviveStorageRestoration()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        var menu = PrepareCombinedUpgrade(fixture);
        var cargo = fixture.Inventory.ItemContainer;
        var store = fixture.Inventory.ItemStore;
        var target = cargo.Slots[0]!.Value;
        var revision = cargo.Revision;
        Press(Adjust(menu, "weapon_damage_increased_T1"));
        Press(Adjust(menu, "energy_consumption_decreased_T1"));
        Press(menu.GetNode<Button>("%Apply"));
        fixture.Step();
        Assert.That(cargo.Revision, Is.EqualTo(revision + 1));
        Assert.That(fixture.Inventory.InventorySnapshot.Occupied.Count, Is.EqualTo(1));
        var item = store.GetItem(target);
        Assert.That(item.Upgrades, Has.Count.EqualTo(4));
        var current = (WeaponItemDefinition)item.BaseDefinition;
        var weapon = (WeaponItemDefinition)item.ItemDefinition;
        Assert.That(weapon.Damage, Is.EqualTo((current.Damage + 7) * 1.06).Within(1e-10));
        Assert.That(weapon.AttackSpeed, Is.EqualTo(current.AttackSpeed + 0.5));
        Assert.That(weapon.EnergyConsumption, Is.EqualTo(current.EnergyConsumption * 0.97).Within(1e-10));
        var copy = new ItemStore();
        var restored = copy.CreateContainer(cargo.Capacity, cargo.GrowthChunk);
        copy.Restore([new(restored, store.Capture(cargo))]);
        Assert.That(copy.GetItem(target), Is.EqualTo(item));
        Assert.That(copy.GetItem(target).ItemDefinition, Is.EqualTo(weapon));
    }

    internal static StationUpgradingMenu PrepareCombinedUpgrade(StationCraftingMenuTests.Fixture fixture)
    {
        fixture.ClearCargo();
        fixture.Give("laser_mk5", 1);
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 2;
        var menu = fixture.Crafting.GetNode<StationUpgradingMenu>("%Upgrading");
        Pick(menu, menu.GetNode<Button>("%SelectTarget"));
        void Insert(string source, string quality, string group, int index)
        {
            var cargo = fixture.Inventory.ItemContainer;
            Assert.That(fixture.Inventory.ItemStore.CreateItems(cargo, source, 1, quality), Is.EqualTo(InventoryResult.Success));
            Pick(menu, menu.GetNode<GridContainer>(group).GetChild<ClickableIconWithLabel>(index).Cell);
        }
        Insert("pale_cyan_shard", "ordinary", "%ShardSlots", 0);
        Insert("pitch_violet_shard", "jagged", "%ShardSlots", 1);
        Insert("red_stardust", "faint", "%StardustSlots", 0);
        Insert("yellow_stardust", "impure", "%StardustSlots", 1);
        Press(Adjust(menu, "weapon_damage_flat_T1"));
        Press(Adjust(menu, "attack_speed_flat_T1"));
        Press(Adjust(menu, "weapon_damage_flat_T2"));
        Press(Adjust(menu, "energy_per_shot_flat_T1"));
        Press(Adjust(menu, "energy_per_shot_flat_T1"));
        Press(Adjust(menu, "weapon_damage_increased_T1"));
        Assert.That(menu.GetNode<Label>("%Allocation").Text, Does.Contain("6 / 8"));
        Assert.That(menu.GetNode<Button>("%Apply").Disabled, Is.True);
        return menu;
    }

    [Test]
    public void UpgradePreviewIsPreservedAcrossTabsButNeverSavedOrRestoredOnRebinding()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        var menu = PrepareUpgrade(fixture);
        var tabs = fixture.Crafting.GetNode<TabBar>("%Tabs");
        tabs.CurrentTab = 1;
        Assert.That(menu.Visible, Is.False);
        tabs.CurrentTab = 2;
        Assert.That(menu.GetNode<Label>("%Allocation").Text, Does.Contain("3 / 5"));

        var cargo = fixture.Inventory.ItemContainer;
        var saved = fixture.Inventory.ItemStore.Capture(cargo);
        var copy = new ItemStore();
        var restored = copy.CreateContainer(cargo.Capacity, cargo.GrowthChunk);
        copy.Restore([new(restored, saved)]);
        Assert.That(restored.Slots, Is.EqualTo(cargo.Slots));
        var item = copy.GetItem(cargo.Slots[0]!.Value);
        Assert.That(item.Upgrades, Is.Empty);
        Assert.That(item.ItemDefinition, Is.SameAs(item.BaseDefinition));
        Assert.That(copy.GetItem(cargo.Slots[1]!.Value).Quality!.Id, Is.EqualTo("pristine"));

        fixture.Reopen();
        Assert.That(tabs.CurrentTab, Is.Zero);
        tabs.CurrentTab = 2;
        Assert.That(menu.GetNode<Button>("%Apply").Disabled, Is.True);
        Assert.That(menu.GetNode<GridContainer>("%ShardSlots").GetChildCount(), Is.Zero);
    }

    [Test]
    public void SlotRemovalClearAndCargoChangesDoNotConsumeOrKeepStaleIngredients()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        var menu = PrepareUpgrade(fixture);
        var cargo = fixture.Inventory.ItemContainer;
        var revision = cargo.Revision;
        Press(Shard(menu));
        Assert.That(menu.GetNode<Label>("%Allocation").Text, Does.Contain("0 / 0"));
        Pick(menu, Shard(menu));
        Press(menu.GetNode<Button>("%Clear"));
        Assert.That(cargo.Revision, Is.EqualTo(revision));
        Pick(menu, menu.GetNode<Button>("%SelectTarget"));
        Pick(menu, Shard(menu));
        var store = fixture.Inventory.ItemStore;
        var elsewhere = store.CreateContainer(1);
        Assert.That(store.CollectItem(cargo.Slots[1]!.Value, elsewhere), Is.EqualTo(1));
        Assert.That(menu.GetNode<Label>("%Allocation").Text, Does.Contain("0 / 0"));
        Assert.That(menu.GetNode<Button>("%Apply").Disabled, Is.True);
        store.DestroyContainer(elsewhere);
    }

    [Test]
    public void RoundedMagazineBonusWarnsUntilAFlatUpgradeMakesItEffective()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        fixture.ClearCargo();
        fixture.Give("hercules_mk3", 1);
        var cargo = fixture.Inventory.ItemContainer;
        var store = fixture.Inventory.ItemStore;
        var target = cargo.Slots[0]!.Value;
        Assert.That(store.CreateItems(cargo, "orange_stardust", 1, "impure"), Is.EqualTo(InventoryResult.Success));
        Assert.That(store.CreateItems(cargo, "pale_cyan_shard", 1, "ordinary"), Is.EqualTo(InventoryResult.Success));
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 2;
        var menu = fixture.Crafting.GetNode<StationUpgradingMenu>("%Upgrading");
        Pick(menu, menu.GetNode<Button>("%SelectTarget"));
        Pick(menu, menu.GetNode<GridContainer>("%StardustSlots").GetChild<ClickableIconWithLabel>(0).Cell);
        Press(Adjust(menu, "ammo_capacity_increased_T1"));
        var status = menu.GetNode<Label>("%Remaining");
        Assert.That(status.Text, Does.Contain("No stats change yet"));
        Press(menu.GetNode<Button>("%Apply"));
        fixture.Step();
        Assert.That(store.GetItem(target).WeaponRuntimeState!.Capacity, Is.EqualTo(1));

        Pick(menu, Shard(menu));
        Press(Adjust(menu, "ammo_capacity_flat_T1"));
        Press(Adjust(menu, "ammo_capacity_flat_T1"));
        Press(Adjust(menu, "ammo_capacity_flat_T2"));
        Assert.That(status.Text, Does.Not.Contain("No stats change yet"));
        Press(menu.GetNode<Button>("%Apply"));
        fixture.Step();
        var weapon = store.GetItem(target).WeaponRuntimeState!;
        Assert.That(weapon.Capacity, Is.EqualTo(22));
        Assert.That(weapon.Rounds, Is.EqualTo(1));
    }

    [Test]
    public void RocketLauncherPreviewShowsUpdatedBlastRadiusAndGuidance()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        fixture.ClearCargo();
        fixture.Give("rocket_launcher_mk3", 1);
        var cargo = fixture.Inventory.ItemContainer;
        var store = fixture.Inventory.ItemStore;
        var target = cargo.Slots[0]!.Value;
        Assert.That(store.CreateItems(cargo, "pale_cyan_shard", 1, "ordinary"), Is.EqualTo(InventoryResult.Success));
        Assert.That(store.CreateItems(cargo, "orange_stardust", 1, "impure"), Is.EqualTo(InventoryResult.Success));
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 2;
        var menu = fixture.Crafting.GetNode<StationUpgradingMenu>("%Upgrading");
        Pick(menu, menu.GetNode<Button>("%SelectTarget"));
        Pick(menu, Shard(menu));
        Pick(menu, menu.GetNode<GridContainer>("%StardustSlots").GetChild<ClickableIconWithLabel>(0).Cell);
        Assert.That(menu.HasNode("%ModifierRows/armor_penetration_flat_T1"), Is.False);
        Assert.That(menu.HasNode("%ModifierRows/armor_penetration_flat_T2"), Is.False);
        Assert.That(menu.HasNode("%ModifierRows/shield_damage_flat_T1"), Is.True);
        Press(Adjust(menu, "blast_radius_flat_T1"));
        Press(Adjust(menu, "projectile_speed_flat_T1"));
        Press(Adjust(menu, "projectile_max_lifetime_flat_T2"));
        Press(Adjust(menu, "projectile_mobility_increased_T1"));
        Assert.That(menu.GetNode<Label>("%Summary").Text, Does.Contain("+3%  Projectile Mobility"));

        var grid = menu.GetNode<GridContainer>("%Stats");
        var rows = new Dictionary<string, (string Current, string Preview)>();
        for (var i = 0; i < grid.GetChildCount(); i += 3)
        {
            var heading = grid.GetChild<Label>(i);
            if (heading.Visible)
                rows.Add(heading.Text, (grid.GetChild<Label>(i + 1).Text, grid.GetChild<Label>(i + 2).Text));
        }
        Assert.That(rows, Does.Not.ContainKey("Range"));
        Assert.That(rows["Armor penetration"], Is.EqualTo(("0%", "0%")));
        Assert.That(rows["Projectile speed"], Is.EqualTo(("750/s", "800/s")));
        Assert.That(rows["Max lifetime"], Is.EqualTo(("3000 ms", "3200 ms")));
        Assert.That(rows["Blast radius"], Is.EqualTo(("100", "105")));
        Assert.That(rows["Turn rate"], Is.EqualTo(("90°/s", "92.7°/s")));
        Assert.That(rows["Lock break angle"], Is.EqualTo(("60°", "61.8°")));
        Press(menu.GetNode<Button>("%Apply"));
        fixture.Step();
        var weapon = (WeaponItemDefinition)store.GetItem(target).ItemDefinition;
        Assert.That(weapon.Projectile!.BlastRadius, Is.EqualTo(105));
        Assert.That(weapon.Projectile.Flight.Guidance!.TurnRateDegreesPerSecond, Is.EqualTo(92.7f));
        Assert.That(weapon.Projectile.Flight.Guidance.BreakAngleDegrees, Is.EqualTo(61.8f));
    }

    [Test]
    public void PlasmaShieldUpgradePreviewMatchesTheAppliedWeaponAndKeepsHullDamage()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        fixture.ClearCargo();
        fixture.Give("plasma_mk2", 1);
        var cargo = fixture.Inventory.ItemContainer;
        var store = fixture.Inventory.ItemStore;
        var target = cargo.Slots[0]!.Value;
        Assert.That(store.CreateItems(cargo, "pale_cyan_shard", 1, "fractured"), Is.EqualTo(InventoryResult.Success));
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 2;
        var menu = fixture.Crafting.GetNode<StationUpgradingMenu>("%Upgrading");
        Pick(menu, menu.GetNode<Button>("%SelectTarget"));
        Pick(menu, Shard(menu));
        Press(Adjust(menu, "shield_damage_flat_T1"));
        Assert.That(menu.GetNode<Label>("%Summary").Text, Does.Contain("+2 pp  Shield Damage"));

        var grid = menu.GetNode<GridContainer>("%Stats");
        Assert.That(grid.GetChild<Label>(6).Text, Is.EqualTo("Shield damage"));
        Assert.That(grid.GetChild<Label>(7).Text, Is.EqualTo("125%"));
        Assert.That(grid.GetChild<Label>(8).Text, Is.EqualTo("127%"));
        Assert.That(grid.GetChild<Label>(9).Text, Is.EqualTo("Hull damage"));
        Assert.That(grid.GetChild<Label>(11).Text, Is.EqualTo("75%"));
        Press(menu.GetNode<Button>("%Apply"));
        fixture.Step();
        var weapon = (WeaponItemDefinition)store.GetItem(target).ItemDefinition;
        Assert.That(weapon.ShieldDamageMultiplier, Is.EqualTo(1.27));
        Assert.That(weapon.HullDamageMultiplier, Is.EqualTo(.75));
    }

    [Test]
    public void LivePreviewAndAppliedItemAgreeAndTheInstalledSlotCannotBeReused()
    {
        using var fixture = new StationCraftingMenuTests.Fixture(stationId: "armory_station");
        var menu = PrepareUpgrade(fixture);
        var apply = menu.GetNode<Button>("%Apply");
        Assert.That(apply.Disabled, Is.True);
        Press(Adjust(menu, "weapon_damage_flat_T2", "Minus"));
        Assert.That(menu.GetNode<Label>("%Summary").Text, Does.Contain("+4  Weapon Damage"));
        Press(Adjust(menu, "weapon_damage_flat_T2"));
        Press(Adjust(menu, "attack_speed_flat_T2"));
        Press(Adjust(menu, "ammo_capacity_flat_T2"));
        Assert.That(Adjust(menu, "weapon_damage_flat_T2").Disabled, Is.True);
        Assert.That(apply.Disabled, Is.False);
        var grid = menu.GetNode<GridContainer>("%Stats");
        Assert.That(grid.GetChild<Label>(5).Text, Is.EqualTo("12.5"));
        var cargo = fixture.Inventory.ItemContainer;
        var target = cargo.Slots[0]!.Value;
        Press(apply);
        Assert.That(apply.Disabled, Is.True);
        Assert.That(fixture.Network.UpgradePending, Is.True);
        fixture.Step();
        var upgraded = fixture.Inventory.ItemStore.GetItem(target);
        var weapon = (WeaponItemDefinition)upgraded.ItemDefinition;
        Assert.That(weapon.Damage, Is.EqualTo(12.5));
        Assert.That(weapon.AttackSpeed, Is.EqualTo(21));
        Assert.That(upgraded.WeaponRuntimeState!.Capacity, Is.EqualTo(90));
        Assert.That(cargo.Slots[1], Is.Null);
        Assert.That(Shard(menu).Disabled, Is.True);
        Assert.That(Shard(menu).TooltipText, Does.Contain("Pristine").And.Contain("Adds 5"));
        Assert.That(menu.GetNode<Label>("%Remaining").Text, Is.EqualTo("Upgrades applied."));
        Assert.That(apply.Disabled, Is.True);
    }

    private static StationUpgradingMenu PrepareUpgrade(StationCraftingMenuTests.Fixture fixture)
    {
        fixture.ClearCargo();
        fixture.Give("vulcan_mk2", 1);
        Assert.That(fixture.Inventory.ItemStore.CreateItems(fixture.Inventory.ItemContainer, "pale_cyan_shard", 1, "pristine"),
            Is.EqualTo(InventoryResult.Success));
        var tabs = fixture.Crafting.GetNode<TabBar>("%Tabs");
        Assert.That(tabs.GetTabTitle(2), Is.EqualTo("Upgrading"));
        tabs.CurrentTab = 2;
        var menu = fixture.Crafting.GetNode<StationUpgradingMenu>("%Upgrading");
        Assert.That(menu.Visible, Is.True);
        Pick(menu, menu.GetNode<Button>("%SelectTarget"));
        Pick(menu, Shard(menu));
        Press(Adjust(menu, "weapon_damage_flat_T1"));
        Press(Adjust(menu, "weapon_damage_flat_T1"));
        Assert.That(Adjust(menu, "attack_speed_flat_T1").Disabled, Is.True);
        Press(Adjust(menu, "weapon_damage_flat_T2"));
        Assert.That(menu.GetNode<Label>("%Summary").Text, Does.Contain("+9  Weapon Damage"));
        return menu;
    }

    private static Button Adjust(StationUpgradingMenu menu, string name, string action = "Plus") =>
        menu.GetNode<Button>($"%ModifierRows/{name}/{action}");

    private static ClickableIcon Shard(StationUpgradingMenu menu) =>
        menu.GetNode<GridContainer>("%ShardSlots").GetChild<ClickableIconWithLabel>(0).Cell;

    private static void Pick(StationUpgradingMenu menu, Button button)
    {
        Press(button);
        var picker = menu.GetNode<PopupMenu>("%Picker");
        Assert.That(picker.ItemCount, Is.EqualTo(1));
        picker.Hide();
        picker.EmitSignal(PopupMenu.SignalName.IdPressed, 0L);
    }

    private static void Press(Button button)
    {
        Assert.That(button.Disabled, Is.False);
        button.EmitSignal(Button.SignalName.Pressed);
    }
}
