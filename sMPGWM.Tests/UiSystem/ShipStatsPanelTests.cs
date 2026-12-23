using sMPGWM.Scripts.StatSystem;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
[Category("Godot")]
public sealed class ShipStatsPanelTests
{
    [Test]
    public void StatsTabReusesCellsAndRefreshesTheTooltipAcrossEffectAndVisibilityChanges()
    {
        var definitions = GameplayDefinitions.Current;
        var ship = new ShipController { Definition = definitions.Ships.GetById("fighter_m") };
        var tabs = GD.Load<PackedScene>("res://scenes/ui/base/equipment_container.tscn").Instantiate<EquipmentContainer>();
        try
        {
            ship.ConfigureEquipment(new ItemStore(), true);
            new StartLoadout().Equip(ship, ship.CreateInventory());
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(tabs);
            var panel = tabs.Stats;
            panel.Bind(ship);
            Assert.That(tabs.GetTabTitle(4), Is.EqualTo("Stats"));
            Assert.That(panel.IsProcessing(), Is.False);
            tabs.CurrentTab = 4;
            Assert.That(panel.IsProcessing(), Is.True);
            Assert.That(panel.HorizontalScrollMode, Is.EqualTo(ScrollContainer.ScrollMode.Disabled));
            var sections = panel.GetNode<VBoxContainer>("Sections");
            Assert.That(sections.GetChildCount(), Is.GreaterThanOrEqualTo(4));
            var overview = new ShipStatOverview();
            overview.Refresh(ship.Definition, ship.ShipRuntime, ship.EquipmentController.EquipmentSnapshot, ship.ShipInputState);
            var row = 0;
            GridContainer CheckSection(int index, string title, params string[] stats)
            {
                var section = sections.GetChild(index);
                var heading = section.GetNode<Label>("Heading");
                Assert.That(heading.IsVisibleInTree(), Is.True);
                Assert.That(heading.Text, Is.EqualTo(title));
                var grid = section.GetNode<GridContainer>("Grid");
                Assert.That(grid.Columns, Is.EqualTo(3));
                Assert.That(grid.GetChildCount(), Is.EqualTo(stats.Length));
                for (var i = 0; i < stats.Length; i++)
                {
                    var expected = overview.Rows[row++];
                    Assert.That(expected.Id, Is.EqualTo(stats[i]));
                    var cell = grid.GetChild<ShipStatEntry>(i);
                    Assert.That(cell.GetNode<Label>("Content/Caption").Text, Is.EqualTo(expected.Label));
                    Assert.That(cell.GetNode<Label>("Content/Value").Text, Is.EqualTo(expected.Value));
                }
                return grid;
            }

            var shipStats = CheckSection(0, "Ship", "health", "speed", "acceleration", "rotation_speed", "mass", "radar_range",
                "mass_class", "next_mass_class", "mass_to_next_class");
            Assert.That(shipStats.GetChild(5).GetNode<Label>("Content/Value").Text, Is.EqualTo("3850"));
            Assert.That(shipStats.GetChild(6).GetNode<Label>("Content/Value").Text, Is.EqualTo("Medium"));
            Assert.That(shipStats.GetChild<ShipStatEntry>(6).GetTooltip(), Does.Contain("Heavy starts at 540"));
            Assert.That(shipStats.GetChild(8).GetNode<Label>("Content/Value").Text, Is.EqualTo("19"));
            var defense = CheckSection(1, "Defense", "armor", "shield", "shield_regeneration_per_second",
                "shield_recovery_per_second", "energy_per_shield_point", "shield_down_time");
            Assert.That(defense.GetChild(3).GetNode<Label>("Content/Value").Text, Is.EqualTo("12/s"));
            var energy = CheckSection(2, "Energy", "energy_storage", "energy_production", "energy_consumption");
            var consumption = energy.GetChild<ShipStatEntry>(2).GetTooltip();
            Assert.That(consumption, Does.Contain("Idle").And.Contain("Afterburner").And.Contain("Both groups"));
            CheckSection(3, "Fixtures", "tool_slots");

            var entry = defense.GetChild<ShipStatEntry>(1);
            var value = entry.GetNode<Label>("Content/Value");
            var original = value.Text;
            var tooltip = entry.GetTooltip();
            Assert.That(tooltip, Is.Not.Empty);
            var boost = new SupportedBehaviour(definitions.Behaviours.GetById("shieldCapacityBoost"), 1800) { Modifiers = [new(ShipStat.ShieldCapacity, StatModifierOperation.Flat, 50)] };
            var openTooltip = (RichTextLabel)entry._MakeCustomTooltip(tooltip);
            tabs.GetParent().AddChild(openTooltip);
            try
            {
                Assert.That(ship.ShipRuntime.ApplyBehaviour(boost, 0, 1, out _), Is.True);
                panel._Process(0);
                Assert.That(defense.GetChild(1), Is.SameAs(entry));
                Assert.That(value.Text, Is.Not.EqualTo(original));
                Assert.That(openTooltip.GetParsedText(), Does.Contain(boost.Definition.DisplayName).And.Contain("30 s"));
                Assert.That(ship.ShipRuntime.Expire(60), Is.False);
                entry._Process(0);
                Assert.That(openTooltip.GetParsedText(), Does.Contain("29 s"));
            }
            finally { openTooltip.Free(); }
            tabs.CurrentTab = 0;
            Assert.That(panel.IsProcessing(), Is.False);
            Assert.That(ship.ShipRuntime.Expire(1800), Is.True);
            tabs.CurrentTab = 4;
            Assert.That(value.Text, Is.EqualTo(original));
            Assert.That(entry.GetTooltip(), Is.EqualTo(tooltip));
            panel.Bind(null);
            Assert.That(sections.Visible, Is.False);
            Assert.That(panel.IsProcessing(), Is.False);
        }
        finally
        {
            tabs.Free();
            ship.Free();
        }
    }
}
