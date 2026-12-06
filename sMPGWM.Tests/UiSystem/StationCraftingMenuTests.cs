using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationCraftingMenuTests
{
    public static async Task<int> RenderPreview(string reportPath)
    {
        var result = new System.Xml.Linq.XElement("test-case", new System.Xml.Linq.XAttribute("name", "CraftingMenuAndCollectionFitRenderedWindow"));
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport { Size = new Vector2I(1280, 720), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var exit = 1;
        try
        {
            sMPGWM.Scripts.AsteroidSystem.AsteroidPreparation.PrepareAsync(() => Task.CompletedTask, (_, _) => { }).GetAwaiter().GetResult();
            tree.Root.GetNode("Tests").AddChild(viewport);
            var center = new CenterContainer();
            viewport.AddChild(center);
            center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            using var fixture = new Fixture(center);
            fixture.ProduceOne();
            fixture.GiveGas(25);
            fixture.Reopen();
            fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 5;
            fixture.Craft.EmitSignal(Button.SignalName.Pressed);
            fixture.Step();
            for (var index = 0; index < 5; index++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var rect = fixture.Menu.GetGlobalRect();
            Assert.That(rect.Position.X, Is.GreaterThanOrEqualTo(0));
            Assert.That(rect.Position.Y, Is.GreaterThanOrEqualTo(0));
            Assert.That(rect.End.X, Is.LessThanOrEqualTo(1280));
            Assert.That(rect.End.Y, Is.LessThanOrEqualTo(720));
            var slider = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
            var totals = fixture.Crafting.GetNode<Label>("%Totals");
            Assert.That(slider.Size.X / totals.Size.X, Is.InRange(1.8f, 2.2f));
            var directory = System.Environment.GetEnvironmentVariable("SMPGWM_CRAFTING_CAPTURE")!;
            using (var image = viewport.GetTexture().GetImage()) image.SavePng(Path.Combine(directory, "crafting-menu.png"));
            fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 1;
            for (var index = 0; index < 3; index++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            rect = fixture.Menu.GetGlobalRect();
            Assert.That(rect.End.X, Is.LessThanOrEqualTo(1280));
            Assert.That(rect.End.Y, Is.LessThanOrEqualTo(720));
            using (var image = viewport.GetTexture().GetImage()) image.SavePng(Path.Combine(directory, "crafting-inventory.png"));
            result.SetAttributeValue("result", "Passed");
            exit = 0;
        }
        catch (Exception exception)
        {
            result.SetAttributeValue("result", "Failed");
            result.Add(new System.Xml.Linq.XElement("failure", exception.ToString()));
        }
        finally
        {
            viewport.Free();
            sMPGWM.Scripts.AsteroidSystem.AsteroidPreparation.Shutdown();
        }
        var report = new System.Xml.Linq.XElement("test-suite", new System.Xml.Linq.XAttribute("passed", exit == 0 ? 1 : 0),
            new System.Xml.Linq.XAttribute("failed", exit == 0 ? 0 : 1), new System.Xml.Linq.XAttribute("skipped", 0), result);
        File.WriteAllText(reportPath, report.ToString());
        return exit;
    }

    [Test]
    public void RecipeSelectionUsesStationAllowlistAndInventoryLimitIndependentOfCredits()
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Menu.Trading.Visible, Is.False);
        Assert.That(fixture.Menu.Crafting.Visible, Is.True);
        var recipes = fixture.Crafting.GetNode<Tree>("%Recipes");
        var group = recipes.GetRoot().GetFirstChild();
        var count = 0;
        for (var entry = group.GetFirstChild(); entry != null; entry = entry.GetNext()) count++;
        Assert.That(count, Is.EqualTo(22));
        Assert.That(group.GetText(0), Is.EqualTo(GameplayDefinitions.Current.ItemCategories.GetById("material").DisplayName));
        fixture.GiveGas(7);
        var slider = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
        Assert.That(slider.MaxValue, Is.EqualTo(fixture.Gas));
        slider.Value = 3;
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe");
        Assert.That(fixture.Crafting.GetNode<Label>("%Totals").Text, Does.Contain((recipe.CraftingFee * 3).ToString()));
        var component = fixture.Crafting.GetNode<HFlowContainer>("%InputComponents").GetChild<IconWithLabel>(0);
        Assert.That(component.LabelBelow, Is.True);
        Assert.That(component.GetNode<Label>("Value").Text, Is.EqualTo($"3 / {fixture.Gas}"));
        var account = fixture.Context.GameWorld.LocalParticipant!.Account!;
        account.Install(0, account.Revision + 1);
        account.Publish();
        Assert.That(slider.MaxValue, Is.EqualTo(fixture.Gas));
        Assert.That(fixture.Craft.Disabled, Is.True);
        Assert.That(fixture.Craft.TooltipText, Does.Contain("Insufficient credits"));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void SearchKeepsUnavailableRecipesSelectableAndRestoresTheirAvailability()
    {
        using var fixture = new Fixture();
        var store = fixture.Inventory.ItemStore;
        var removed = store.CreateContainer(fixture.Inventory.InventorySnapshot.Capacity);
        foreach (var item in fixture.Inventory.InventorySnapshot.Slots)
            if (item?.DefinitionId == "mixed_gases") Assert.That(store.CollectItem(item.Id, removed), Is.EqualTo(item.Count));
        store.DestroyContainer(removed);
        var recipes = fixture.Crafting.GetNode<Tree>("%Recipes");
        var group = recipes.GetRoot().GetFirstChild();
        var hydrogen = group.GetFirstChild();
        var search = fixture.Crafting.GetNode<LineEdit>("%RecipeSearch");
        search.Text = "  HYDROGEN  ";
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        Assert.That(group.Visible, Is.True);
        Assert.That(hydrogen.Visible, Is.True);
        Assert.That(hydrogen.IsSelectable(0), Is.True);
        Assert.That(hydrogen.GetCustomColor(0), Is.EqualTo(Colors.Gray));
        for (var entry = hydrogen.GetNext(); entry != null; entry = entry.GetNext())
            Assert.That(entry.Visible, Is.False);
        hydrogen.Select(0);
        Assert.That(fixture.Craft.Disabled, Is.True);
        var input = fixture.Crafting.GetNode<HFlowContainer>("%InputComponents").GetChild<IconWithLabel>(0);
        Assert.That(input.GetNode<Label>("Value").Text, Is.EqualTo("1 / 0"));
        fixture.GiveGas(1);
        Assert.That(hydrogen.GetCustomColor(0), Is.Not.EqualTo(Colors.Gray));
        Assert.That(fixture.Craft.Disabled, Is.False);
        search.Text = "no recipe has this name";
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        Assert.That(group.Visible, Is.False);
        search.Text = "";
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        Assert.That(group.Visible, Is.True);
        for (var entry = hydrogen; entry != null; entry = entry.GetNext()) Assert.That(entry.Visible, Is.True);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void RecipeSelectionReusesPreparedControlsAndShowsFullItemTooltips()
    {
        using var fixture = new Fixture();
        var recipes = fixture.Crafting.GetNode<Tree>("%Recipes");
        var first = recipes.GetRoot().GetFirstChild().GetFirstChild();
        var inputs = fixture.Crafting.GetNode<HFlowContainer>("%InputComponents");
        var input = inputs.GetChild<IconWithLabel>(0);
        var output = fixture.Crafting.GetNode<VBoxContainer>("%Output").GetChild<IconWithLabel>(1);
        var inputId = input.GetInstanceId();
        var outputId = output.GetInstanceId();
        var childCount = inputs.GetChildCount();
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe");
        Assert.That(input.MouseFilter, Is.EqualTo(Control.MouseFilterEnum.Stop));
        Assert.That(input.TooltipText, Does.Contain(recipe.ComponentDefinitions[0].DisplayName));
        Assert.That(input.TooltipText, Does.Contain("Mass"));
        Assert.That(output.TooltipText, Does.Contain(recipe.OutputDefinition.DisplayName));
        Assert.That(output.MouseFilter, Is.EqualTo(Control.MouseFilterEnum.Stop));
        first.GetNext().Select(0);
        Assert.That(inputs.GetChild(0).GetInstanceId(), Is.EqualTo(inputId));
        Assert.That(inputs.GetChildCount(), Is.EqualTo(childCount));
        Assert.That(output.GetInstanceId(), Is.EqualTo(outputId));
        Assert.That(output.TooltipText, Does.Contain(GameplayDefinitions.Current.Items.GetById("oxygen").DisplayName));
        first.Select(0);
        Assert.That(output.TooltipText, Does.Contain(recipe.OutputDefinition.DisplayName));
        Assert.That(input.IsQueuedForDeletion(), Is.False);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void CraftAndCancelWaitForHostAndLeaveCurrentExecutionRunning()
    {
        using var fixture = new Fixture();
        fixture.GiveGas(6);
        fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 3;
        var gas = fixture.Gas;
        fixture.Craft.EmitSignal(Button.SignalName.Pressed);
        Assert.That(fixture.Network.CraftingPending, Is.True);
        Assert.That(fixture.Gas, Is.EqualTo(gas));
        fixture.Step();
        Assert.That(fixture.Gas, Is.EqualTo(gas - 3));
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(3));
        Assert.That(fixture.Cancel.Disabled, Is.False);
        fixture.Cancel.EmitSignal(Button.SignalName.Pressed);
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(3));
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(1));
        Assert.That(fixture.Gas, Is.EqualTo(gas - 1));
        Assert.That(fixture.Cancel.Disabled, Is.True);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void ProductionBarShowsCurrentRunTimeAndCountIncludingActiveExecution()
    {
        using var fixture = new Fixture();
        var progress = fixture.Crafting.GetNode<ProgressBar>("%ProductionProgress");
        var status = fixture.Crafting.GetNode<Label>("%ProductionStatus");
        Assert.That(progress.Value, Is.Zero);
        Assert.That(status.Text, Is.EqualTo("No production running."));
        Assert.That(status.GetParent(), Is.SameAs(progress));
        Assert.That(status.HorizontalAlignment, Is.EqualTo(HorizontalAlignment.Center));
        Assert.That(status.VerticalAlignment, Is.EqualTo(VerticalAlignment.Center));
        Assert.That(progress.ShowPercentage, Is.False);

        fixture.GiveGas(5);
        fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 5;
        fixture.Craft.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        var recipe = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe");
        var duration = (long)Math.Ceiling(recipe.ProductionTime * CraftingService.TicksPerSecond);
        Assert.That(progress.MaxValue, Is.EqualTo(duration));
        Assert.That(progress.Value, Is.EqualTo(duration));
        Assert.That(status.Text, Is.EqualTo("5 (2.0 s)"));
        Assert.That(progress.TooltipText, Does.Contain(recipe.OutputDefinition.DisplayName));

        fixture.StepTo(fixture.Queue.ActiveDeadlineTick);
        fixture.Reopen();
        Assert.That(status.Text, Is.EqualTo("4 (2.0 s)"));
        Assert.That(progress.Value, Is.EqualTo(duration));
        fixture.StepTo(fixture.Queue.ActiveDeadlineTick - duration / 2);
        fixture.Reopen();
        Assert.That(status.Text, Is.EqualTo("4 (1.0 s)"));
        Assert.That(progress.Value, Is.EqualTo(duration / 2));
        Assert.That(progress.MaxValue, Is.EqualTo(duration), "The bar represents one execution, not the entire queued batch.");

        fixture.Cancel.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(status.Text, Is.EqualTo("1 (1.0 s)"));
        Assert.That(progress.Value, Is.EqualTo(duration / 2 - 1));
        Assert.That(fixture.Cancel.Disabled, Is.True);
        fixture.StepTo(fixture.Queue.ActiveDeadlineTick);
        fixture.Reopen();
        Assert.That(progress.Value, Is.Zero);
        Assert.That(status.Text, Is.EqualTo("No production running."));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void CompletedOutputCanBePickedUpByControlClickAfterReopening()
    {
        using var fixture = new Fixture();
        fixture.ProduceOne();
        fixture.Menu.Unbind();
        fixture.Reopen();
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 1;
        var cell = fixture.OutputCell();
        var before = fixture.OutputQuantity;
        Click(cell, control: true);
        Assert.That(fixture.Network.CraftingPending, Is.True);
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied.Count, Is.EqualTo(1));
        fixture.Step();
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(fixture.OutputQuantity, Is.EqualTo(before + 1));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void DragPickupAndTabChangesUseOnlyCurrentCollectionState()
    {
        using var fixture = new Fixture();
        fixture.ProduceOne();
        var tabs = fixture.Crafting.GetNode<TabBar>("%Tabs");
        tabs.CurrentTab = 1;
        var cell = fixture.OutputCell();
        Click(cell);
        using var drag = cell._GetDragData(Vector2.Zero);
        var cargo = fixture.Crafting.GetNode<InventoryContainer>("%Inventory/PlayerInventory/InventoryContainer");
        var target = StationBoardingMenuTests.Empty(cargo, 4);
        Assert.That(target._CanDropData(Vector2.Zero, drag), Is.True);
        tabs.CurrentTab = 0;
        Assert.That(target._CanDropData(Vector2.Zero, drag), Is.False);
        tabs.CurrentTab = 1;
        Click(cell);
        using var next = cell._GetDragData(Vector2.Zero);
        target._DropData(Vector2.Zero, next);
        fixture.Step();
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(((ItemCellBinding)target.Binding!).Entity?.DefinitionId, Is.EqualTo("hydrogen"));
        fixture.Menu.Unbind();
        Assert.That(cell.DragRequested, Is.Null);
        Assert.That(target.DropValidated, Is.Null);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void IconLabelFlagSupportsLeftAndBelowWithTheSameScene()
    {
        var component = GD.Load<PackedScene>("res://scenes/ui/base/icon_with_label.tscn").Instantiate<IconWithLabel>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(component);
        try
        {
            Assert.That(component.Vertical, Is.False);
            Assert.That(component.GetChild(0).Name.ToString(), Is.EqualTo("Value"));
            component.LabelBelow = true;
            Assert.That(component.Vertical, Is.True);
            Assert.That(component.GetChild(0).Name.ToString(), Is.EqualTo("Icon"));
            component.LabelBelow = false;
            Assert.That(component.GetChild(0).Name.ToString(), Is.EqualTo("Value"));
        }
        finally { component.Free(); }
    }

    private static void Click(ClickableIcon cell, bool control = false)
    {
        using var input = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, CtrlPressed = control };
        cell._GuiInput(input);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly TestSessionContext Context = new();
        internal NetworkManager Network => Context.GameSession.NetworkManager;
        internal InventoryController Inventory => Context.GameWorld.LocalParticipant!.ControlledShip!.InventoryController;
        internal StationBoardingMenu Menu { get; }
        internal StationCraftingMenu Crafting => Menu.Crafting;
        internal Button Craft => Crafting.GetNode<Button>("%Craft");
        internal Button Cancel => Crafting.GetNode<Button>("%Cancel");
        internal CraftingQueueState Queue => Context.GameWorld.Crafting.GetOrCreate(_station.Id, Context.GameWorld.LocalParticipant!.Account!);
        private readonly SpaceStationInstance _station;
        private long _tick;
        internal long OutputQuantity
        {
            get
            {
                long count = 0;
                foreach (var item in Inventory.InventorySnapshot.Slots) if (item?.DefinitionId == "hydrogen") count += item.Count;
                return count;
            }
        }
        internal long Gas
        {
            get
            {
                long count = 0;
                foreach (var item in Inventory.InventorySnapshot.Slots) if (item?.DefinitionId == "mixed_gases") count += item.Count;
                return count;
            }
        }

        internal Fixture(Node? parent = null)
        {
            var world = Context.GameWorld;
            world.EnrollPlayer(1, "test:crafting-ui");
            world.ApproveSpawn(1, PlayerStartupData.Create());
            SpaceStationInstance? station = null;
            foreach (var candidate in world.SpaceStations)
                if (candidate.Definition.Id == "refinery_station") { station = candidate; break; }
            _station = station ?? throw new AssertionException("Generated world has no refinery station.");
            var ship = world.LocalParticipant!.ControlledShip!;
            ship.GlobalPosition = _station.Position;
            Assert.That(Network.RequestStationPermission(_station.Id), Is.True);
            ship.GlobalPosition = _station.Position + _station.Definition.HubPoints[ship.Docking.HubIndex];
            Assert.That(Network.RequestStationLanding(), Is.True);
            _tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
            world.StepStationDocking(new(_tick));
            Menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn").Instantiate<StationBoardingMenu>();
            (parent ?? ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests")).AddChild(Menu);
            Reopen();
            Assert.That(Network.CurrentCrafting, Is.Not.Null);
        }

        internal void Reopen() => Menu.Bind(Inventory, _station.Definition.DisplayName, Network, _station.Id);
        internal void GiveGas(int amount) => Assert.That(Inventory.ItemStore.CreateItems(Inventory.ItemContainer, "mixed_gases", amount), Is.EqualTo(InventoryResult.Success));
        internal void Step() => Network.GameplaySimulation.Step(++_tick, _ => true, (_, _, _) => { });
        internal void StepTo(long tick)
        {
            _tick = tick - 1;
            Step();
        }
        internal void ProduceOne()
        {
            GiveGas(1);
            Crafting.GetNode<HSlider>("%AmountSlider").Value = 1;
            Craft.EmitSignal(Button.SignalName.Pressed);
            Step();
            StepTo(Queue.ActiveDeadlineTick);
            Assert.That(Queue.Collection.InventorySnapshot.Occupied.Count, Is.EqualTo(1));
            Reopen();
        }
        internal ClickableIcon OutputCell()
        {
            var inventory = Crafting.GetNode<InventoryContainer>("%Inventory/StationInventory/InventoryContainer");
            foreach (var cell in inventory.Cells) if (cell.Binding is ItemCellBinding { Entity: not null }) return cell;
            throw new AssertionException("Missing completed item.");
        }
        public void Dispose() { Menu.Free(); Context.Dispose(); }
    }
}
