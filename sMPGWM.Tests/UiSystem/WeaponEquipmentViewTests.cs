using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class WeaponEquipmentViewTests
{
    [Test]
    public void MixedWeaponsDisableOnlyTheOtherWeaponsGroup()
    {
        using var context = new TestSessionContext();
        using var equipment = new EquipmentController();
        var first = equipment.FindSlot("weapon_1");
        var second = equipment.FindSlot("weapon_2");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, first, "laser_mk1");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, second, "vulcan_mk1");
        var view = CreateView();
        try
        {
            view.RenderGroups(equipment.Definitions, equipment.EquipmentSnapshot, context.GameSession.NetworkManager);
            var groups = view.GetNode<VBoxContainer>("Weapons/Groups");
            var firstRow = groups.GetChild(1);
            var secondRow = groups.GetChild(2);
            Assert.That(firstRow.GetNode<CheckButton>("FirstButton").Disabled, Is.False);
            Assert.That(firstRow.GetNode<CheckButton>("SecondButton").Disabled, Is.True);
            Assert.That(secondRow.GetNode<CheckButton>("FirstButton").Disabled, Is.True);
            Assert.That(secondRow.GetNode<CheckButton>("SecondButton").Disabled, Is.False);
            ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, second);
            ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, second, "laser_mk2");
            view.RenderGroups(equipment.Definitions, equipment.EquipmentSnapshot, context.GameSession.NetworkManager);
            Assert.That(secondRow.GetNode<CheckButton>("FirstButton").Disabled, Is.False);
            Assert.That(firstRow.GetNode<CheckButton>("FirstButton").TooltipText, Does.Contain("+10%"));
        }
        finally { view.Free(); }
    }

    [Test]
    public void WeaponTabReflectsIndependentHostPermissionsAndPower()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        world.EnrollPlayer(1, "test:weapon-menu");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var owner = world.LocalParticipant!;
        var runtime = owner.ControlledShip!.ShipRuntime;
        var network = context.GameSession.NetworkManager;
        var view = CreateView();
        try
        {
            view.BindWeaponSettings(network);
            var neutral = view.GetNode<CheckBox>("Weapons/Permissions/AttackNeutral");
            var allied = view.GetNode<CheckBox>("Weapons/Permissions/AttackAllied");
            var power = view.GetNode<Label>("Weapons/WeaponPower");
            Assert.That(view.HasNode("Tools/Permissions"), Is.False);
            Assert.That(neutral.ButtonPressed || allied.ButtonPressed, Is.False);
            Assert.That(neutral.Disabled || allied.Disabled, Is.False);
            Assert.That(power.Text, Is.EqualTo("Weapon systems on"));
            neutral.ButtonPressed = true;
            owner.ApplyWeaponRequests(1);
            Assert.That(runtime.AttackPermissions, Is.EqualTo(TargetCategories.Neutral));
            Assert.That(neutral.ButtonPressed, Is.True);
            Assert.That(allied.ButtonPressed, Is.False);
            allied.ButtonPressed = true;
            neutral.ButtonPressed = false;
            owner.ApplyWeaponRequests(2);
            Assert.That(runtime.AttackPermissions, Is.EqualTo(TargetCategories.Allied));
            Assert.That(neutral.ButtonPressed, Is.False);
            Assert.That(allied.ButtonPressed, Is.True);
            Assert.That(runtime.TryToggleWeaponSystems(3), Is.True);
            Assert.That(power.Text, Is.EqualTo("Weapon systems off"));
            view.BindWeaponSettings(null);
            Assert.That(neutral.Disabled && allied.Disabled, Is.True);
        }
        finally { view.Free(); }
    }

    [Test]
    public void EmptyShipHasTwoVisiblePermanentMountsAndTwoAdjacentHightechSlots()
    {
        using var equipment = new EquipmentController();
        var view = CreateView();
        try
        {
            view.Render(equipment.Definitions, equipment.EquipmentSnapshot, new ItemVisuals());
            var grid = view.GetNode<GridContainer>("Weapons/Slots/SlotGrid");
            Assert.That(grid.Columns, Is.EqualTo(2));
            Assert.That(grid.GetChildCount(), Is.EqualTo(2));
            Assert.That(view.GetNode<Label>("Weapons/Capacity/Value").Text, Is.EqualTo("2/2"));
            var ship = view.GetNode<GridContainer>("Ship");
            Assert.That(ship.GetChildCount(), Is.EqualTo(9));
            for (var i = 0; i < 2; i++)
            {
                var key = $"hightech_slot_{i + 1}";
                var module = view.Cells[equipment.FindSlot(key)];
                Assert.That(ship.GetChild(i).IsAncestorOf(module), Is.True);
                Assert.That(((ItemCellBinding)module.Binding!).SlotKey, Is.EqualTo(key));
                var weapon = view.Cells[equipment.FindSlot($"weapon_{i + 1}")];
                Assert.That(weapon.Visible, Is.True);
                Assert.That(((ItemCellBinding)weapon.Binding!).Entity, Is.Null);
            }
            Assert.That(((ItemCellBinding)view.Cells[equipment.FindSlot("radar_scanner")].Binding!).Location.EquipmentSlotKey, Is.EqualTo("radar_scanner"));
        }
        finally { view.Free(); }
    }

    [Test]
    public void UpgradedSecondMountKeepsItsBindingWhenTheFirstWeaponIsRemoved()
    {
        using var equipment = new EquipmentController();
        var view = CreateView();
        try
        {
            var slots = new ItemEntity?[equipment.Definitions.Count];
            var items = GameplayDefinitions.Current.Items;
            var first = equipment.FindSlot("weapon_1");
            var second = equipment.FindSlot("weapon_2");
            slots[equipment.FindSlot("hightech_slot_1")] = new(ItemEntityId.Create(), items.GetById("heavy_weapon_upgrade"), 1);
            slots[first] = new(ItemEntityId.Create(), items.GetById("plasma_mk1"), 1);
            slots[second] = new(ItemEntityId.Create(), items.GetById("hercules_mk1"), 1);
            var visuals = new ItemVisuals();
            view.Render(equipment.Definitions, new EquipmentSnapshot(1, slots), visuals);
            var counter = view.GetNode<Label>("Weapons/Capacity/Value");
            Assert.That(counter.Text, Is.EqualTo("0/2"));
            var heavy = view.Cells[second];
            slots[first] = null;
            view.Render(equipment.Definitions, new EquipmentSnapshot(2, slots), visuals);
            Assert.That(counter.Text, Is.EqualTo("1/2"));
            Assert.That(view.Cells[second], Is.SameAs(heavy));
            Assert.That(heavy.Visible, Is.True);
            var occupied = (ItemCellBinding)heavy.Binding!;
            Assert.That(occupied.SlotKey, Is.EqualTo("weapon_2"));
            Assert.That(occupied.Entity, Is.SameAs(slots[second]));
            Assert.That(occupied.Revision, Is.EqualTo(2));
            var empty = (ItemCellBinding)view.Cells[first].Binding!;
            Assert.That(empty.SlotKey, Is.EqualTo("weapon_1"));
            Assert.That(empty.Entity, Is.Null);
            Array.Clear(slots);
            view.Render(equipment.Definitions, new EquipmentSnapshot(3, slots), visuals);
            Assert.That(heavy.Visible, Is.True);
            Assert.That(counter.Text, Is.EqualTo("2/2"));
        }
        finally { view.Free(); }
    }

    private static EquipmentContainer CreateView()
    {
        var view = GD.Load<PackedScene>("res://scenes/ui/base/equipment_container.tscn").Instantiate<EquipmentContainer>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(view);
        return view;
    }
}
