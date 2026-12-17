using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.Items;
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
            var directory = System.Environment.GetEnvironmentVariable("SMPGWM_CRAFTING_CAPTURE")!;
            {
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
                using (var image = viewport.GetTexture().GetImage()) image.SavePng(Path.Combine(directory, "crafting-menu.png"));
                fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 1;
                for (var index = 0; index < 3; index++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                rect = fixture.Menu.GetGlobalRect();
                Assert.That(rect.End.X, Is.LessThanOrEqualTo(1280));
                Assert.That(rect.End.Y, Is.LessThanOrEqualTo(720));
                using (var image = viewport.GetTexture().GetImage()) image.SavePng(Path.Combine(directory, "crafting-inventory.png"));
            }
            {
                using var fixture = new Fixture(center, "manufacturing_station");
                fixture.ClearCargo();
                fixture.Give("copper", 8);
                fixture.Give("silicon", 5);
                fixture.Select("replicator_engine_recipe");
                var checkbox = fixture.Crafting.GetNode<CheckBox>("%CraftSubcomponents");
                checkbox.ButtonPressed = true;
                fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 2;
                fixture.Craft.EmitSignal(Button.SignalName.Pressed);
                fixture.Step();
                fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 2;
                for (var index = 0; index < 5; index++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var rect = fixture.Menu.GetGlobalRect();
                Assert.That(rect.Position.X, Is.GreaterThanOrEqualTo(0));
                Assert.That(rect.Position.Y, Is.GreaterThanOrEqualTo(0));
                Assert.That(rect.End.X, Is.LessThanOrEqualTo(1280));
                Assert.That(rect.End.Y, Is.LessThanOrEqualTo(720));
                Assert.That(checkbox.IsVisibleInTree(), Is.True);
                Assert.That(VisibleQueueCount(fixture.Crafting.GetNode<HBoxContainer>("%QueueItems")), Is.EqualTo(2));
                Assert.That(fixture.Crafting.GetNode<Button>("%CancelAll").GetGlobalRect().Position.Y,
                    Is.GreaterThanOrEqualTo(fixture.Cancel.GetGlobalRect().End.Y));
                Assert.That(checkbox.GetGlobalRect().End.Y,
                    Is.LessThanOrEqualTo(fixture.Crafting.GetNode<HSlider>("%AmountSlider").GetGlobalRect().Position.Y));
                using var image = viewport.GetTexture().GetImage();
                image.SavePng(Path.Combine(directory, "crafting-subcomponents.png"));
            }
            {
                using var fixture = new Fixture(center, "armory_station");
                var upgrading = StationUpgradingMenuTests.PrepareCombinedUpgrade(fixture);
                for (var index = 0; index < 5; index++) await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var rect = upgrading.GetGlobalRect();
                Assert.That(rect.Position.X, Is.GreaterThanOrEqualTo(0));
                Assert.That(rect.Position.Y, Is.GreaterThanOrEqualTo(0));
                Assert.That(rect.End.X, Is.LessThanOrEqualTo(1280));
                Assert.That(rect.End.Y, Is.LessThanOrEqualTo(720));
                using var image = viewport.GetTexture().GetImage();
                image.SavePng(Path.Combine(directory, "armory-upgrading.png"));
            }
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
        fixture.Crafting._Process(0);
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
    public void SubcomponentAvailabilityAndNavigationUseOnlyThisStationsRecipes()
    {
        using var fixture = new Fixture(stationId: "manufacturing_station");
        fixture.ClearCargo();
        fixture.Give("copper", 4);
        fixture.Give("silicon", 3);
        var selected = fixture.Select("replicator_engine_recipe");
        var inputs = fixture.Crafting.GetNode<HFlowContainer>("%InputComponents");
        var copper = inputs.GetChild<IconWithLabel>(0);
        var conductor = inputs.GetChild<IconWithLabel>(1);
        var checkbox = fixture.Crafting.GetNode<CheckBox>("%CraftSubcomponents");
        Assert.That(checkbox.Visible, Is.True);
        Assert.That(checkbox.ButtonPressed, Is.False);
        Assert.That(conductor.GetNode<Label>("Value").Text, Is.EqualTo("1 / 0 (3)"));
        Assert.That(conductor.MouseDefaultCursorShape, Is.EqualTo(Control.CursorShape.PointingHand));
        Assert.That(conductor.GetNode<TextureRect>("Icon").MouseFilter, Is.EqualTo(Control.MouseFilterEnum.Ignore));
        Assert.That(conductor.GetNode<Label>("Value").MouseFilter, Is.EqualTo(Control.MouseFilterEnum.Ignore));
        Assert.That(copper.MouseDefaultCursorShape, Is.EqualTo(Control.CursorShape.Arrow));
        Assert.That(fixture.Craft.Disabled, Is.True);

        var search = fixture.Crafting.GetNode<LineEdit>("%RecipeSearch");
        search.Text = "replicator";
        search.EmitSignal(LineEdit.SignalName.TextChanged, search.Text);
        selected.GetParent().Collapsed = true;
        using var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left };
        copper.EmitSignal(Control.SignalName.GuiInput, click);
        Assert.That(fixture.Crafting.GetNode<Tree>("%Recipes").GetSelected(), Is.SameAs(selected));
        conductor.EmitSignal(Control.SignalName.GuiInput, click);
        var destination = fixture.Crafting.GetNode<Tree>("%Recipes").GetSelected();
        Assert.That(GameplayDefinitions.Current.CraftingRecipes.All[destination.GetMetadata(0).AsInt32()].Id,
            Is.EqualTo("silicon_conductor_recipe"));
        Assert.That(search.Text, Is.Empty);
        Assert.That(destination.Visible, Is.True);
        Assert.That(destination.GetParent().Collapsed, Is.False);
        Assert.That(checkbox.Visible, Is.False, "Copper and silicon are refined at a different station.");
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void CollectedComponentsAreAvailableWithoutEnablingSubcomponentCrafting()
    {
        using var fixture = new Fixture(stationId: "manufacturing_station");
        fixture.ClearCargo();
        fixture.Give("copper", 1);
        Assert.That(fixture.Inventory.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "silicon_conductor", 1),
            Is.EqualTo(InventoryResult.Success));
        fixture.Reopen();
        fixture.Select("replicator_engine_recipe");
        var conductor = fixture.Crafting.GetNode<HFlowContainer>("%InputComponents").GetChild<IconWithLabel>(1);
        Assert.That(conductor.GetNode<Label>("Value").Text, Is.EqualTo("1 / 1"));
        Assert.That(fixture.Crafting.GetNode<CheckBox>("%CraftSubcomponents").ButtonPressed, Is.False);
        Assert.That(fixture.Crafting.GetNode<HSlider>("%AmountSlider").MaxValue, Is.EqualTo(1));
        Assert.That(fixture.Craft.Disabled, Is.False);
        fixture.Craft.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(1));
        Assert.That(fixture.Queue.ActiveRecipeId, Is.EqualTo("replicator_engine_recipe"));
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void SubcomponentCheckboxUsesSharedMaterialsAndIncludesProductionCosts()
    {
        using var fixture = new Fixture(stationId: "manufacturing_station");
        fixture.ClearCargo();
        fixture.Give("copper", 4);
        Assert.That(fixture.Inventory.ItemStore.CreateItems(fixture.Queue.Collection.ItemContainer, "silicon", 3),
            Is.EqualTo(InventoryResult.Success));
        fixture.Reopen();
        fixture.Select("replicator_engine_recipe");
        var checkbox = fixture.Crafting.GetNode<CheckBox>("%CraftSubcomponents");
        var slider = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
        Assert.That(slider.MaxValue, Is.Zero);
        checkbox.ButtonPressed = true;
        Assert.That(slider.MaxValue, Is.EqualTo(2), "Each engine and its conductor share the available copper.");
        slider.Value = 2;
        Assert.That(fixture.Crafting.GetNode<Label>("%Totals").Text, Is.EqualTo("Fee: 96 credits\nTime: 8 s"));
        var materials = fixture.Crafting.GetNode<Label>("%BillOfMaterials").Text;
        Assert.That(materials, Does.Contain("4 x Copper"));
        Assert.That(materials, Does.Contain("2 x Silicon Conductor"));
        Assert.That(materials, Does.Contain("2 x Silicon\n").Or.EndsWith("2 x Silicon"));
        Assert.That(fixture.Craft.Disabled, Is.False);
        checkbox.ButtonPressed = false;
        Assert.That(fixture.Craft.Disabled, Is.True);
        checkbox.ButtonPressed = true;
        slider.Value = 2;
        fixture.Craft.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(4));
        Assert.That(fixture.Queue.ActiveRecipeId, Is.EqualTo("silicon_conductor_recipe"));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void QueueShowsDependenciesInOrderAndCancellationTargetsSelectedGroupOrEverything()
    {
        using var fixture = new Fixture(stationId: "manufacturing_station");
        fixture.ClearCargo();
        fixture.Give("copper", 4);
        fixture.Give("silicon", 2);
        fixture.Give("steel", 2);
        fixture.Select("replicator_engine_recipe");
        fixture.Crafting.GetNode<CheckBox>("%CraftSubcomponents").ButtonPressed = true;
        fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 2;
        fixture.Craft.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        var queue = fixture.Crafting.GetNode<HBoxContainer>("%QueueItems");
        Assert.That(VisibleQueueCount(queue), Is.EqualTo(2));
        Assert.That(queue.GetChild<IconWithLabel>(0).LabelBelow, Is.True);
        Assert.That(queue.GetChild<IconWithLabel>(0).GetChild(0).Name.ToString(), Is.EqualTo("Icon"));
        Assert.That(queue.GetChild<IconWithLabel>(0).GetNode<Label>("Value").HorizontalAlignment, Is.EqualTo(HorizontalAlignment.Center));
        Assert.That(queue.GetChild<IconWithLabel>(0).TooltipText, Does.Contain("Silicon Conductor x2"));
        Assert.That(queue.GetChild<IconWithLabel>(1).TooltipText, Does.Contain("Replicator Engine x2"));
        Assert.That(queue.GetChild<IconWithLabel>(0).GetNode<Label>("Value").Text, Is.EqualTo("x2"));
        fixture.Select("steel_chasis_recipe");
        Assert.That(fixture.Cancel.Disabled, Is.True);
        fixture.Craft.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(VisibleQueueCount(queue), Is.EqualTo(3));
        fixture.Select("replicator_engine_recipe");
        fixture.Cancel.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(1));
        Assert.That(fixture.Queue.ActiveRecipeId, Is.EqualTo("steel_chasis_recipe"));
        Assert.That(fixture.Cancel.Disabled, Is.True);
        Assert.That(queue.GetChild<IconWithLabel>(0).TooltipText, Does.Contain("Steel Chasis x1"));
        Assert.That(queue.GetChild<IconWithLabel>(1).Visible, Is.False);
        var cancelAll = fixture.Crafting.GetNode<Button>("%CancelAll");
        Assert.That(cancelAll.Disabled, Is.False);
        cancelAll.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(cancelAll.Disabled, Is.True);
        Assert.That(queue.GetChild<IconWithLabel>(0).Visible, Is.False);
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void BillOfMaterialsRemainsVisibleWhenRequiredInputsAreMissing()
    {
        using var fixture = new Fixture(stationId: "manufacturing_station");
        fixture.ClearCargo();
        fixture.Select("replicator_engine_recipe");
        fixture.Crafting.GetNode<CheckBox>("%CraftSubcomponents").ButtonPressed = true;
        var materials = fixture.Crafting.GetNode<Label>("%BillOfMaterials").Text;
        Assert.That(materials, Does.Contain("2 x Copper"));
        Assert.That(materials, Does.Contain("1 x Silicon Conductor"));
        Assert.That(materials, Does.Contain("1 x Silicon\n").Or.EndsWith("1 x Silicon"));
        Assert.That(fixture.Craft.Disabled, Is.True);
        Assert.That(fixture.Crafting.GetNodeOrNull<TextureRect>("%ItemIcon"), Is.Null);
        var component = fixture.Crafting.GetNode<HFlowContainer>("%InputComponents").GetChild<IconWithLabel>(0);
        Assert.That(component.GetNode<TextureRect>("Icon").CustomMinimumSize, Is.EqualTo(new Vector2(32, 32)));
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
    public void SelectedRecipeCancellationSurvivesProductionRefreshAndRepeatedMouseClicks()
    {
        var viewport = new SubViewport { Size = new Vector2I(1280, 720) };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        try
        {
            using var fixture = new Fixture(viewport);
            fixture.ClearCargo();
            fixture.GiveGas(25);
            fixture.Give("uranium_ore", 25);
            var amount = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
            fixture.Select("hydrogen_recipe");
            amount.Value = 25;
            fixture.Craft.EmitSignal(Button.SignalName.Pressed);
            fixture.Step();
            fixture.Select("uranium_recipe");
            amount.Value = 25;
            fixture.Craft.EmitSignal(Button.SignalName.Pressed);
            fixture.Step();
            Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(50));
            fixture.Select("oxygen_recipe");
            Assert.That(fixture.Cancel.Disabled, Is.True);
            fixture.Select("hydrogen_recipe");
            Assert.That(fixture.Cancel.Disabled, Is.False);
            Assert.That(fixture.Craft.Disabled, Is.True, "Reserved inputs must not disable cancellation.");

            var cancel = fixture.Cancel;
            cancel.Reparent(viewport);
            cancel.Position = new Vector2(100, 100);
            cancel.Size = new Vector2(200, 40);
            viewport.NotifyMouseEntered();
            var position = cancel.GetGlobalRect().GetCenter();
            using var motion = new InputEventMouseMotion { Position = position, GlobalPosition = position };
            viewport.PushInput(motion, true);
            using var down = new InputEventMouseButton
            {
                Position = position, GlobalPosition = position,
                ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left
            };
            using var up = new InputEventMouseButton
            {
                Position = position, GlobalPosition = position,
                ButtonIndex = MouseButton.Left, Pressed = false
            };
            viewport.PushInput(down, true);
            Assert.That(cancel.ButtonPressed, Is.True);
            fixture.Crafting._Process(0.25);
            Assert.That(cancel.ButtonPressed, Is.True, "Refreshing production must not reset an enabled button's press.");
            viewport.PushInput(up, true);
            Assert.That(fixture.Network.CraftingPending, Is.True);
            Assert.That(cancel.Disabled, Is.True);
            fixture.Step();
            Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(25));
            Assert.That(fixture.Queue.ActiveRecipeId, Is.EqualTo("uranium_recipe"));
            Assert.That(cancel.Disabled, Is.True);
            viewport.PushInput(down, true);
            viewport.PushInput(up, true);
            Assert.That(fixture.Network.CraftingPending, Is.False);
            fixture.Step();
            Assert.That(fixture.Queue.TotalExecutions, Is.EqualTo(25));
            fixture.Select("uranium_recipe");
            Assert.That(cancel.Disabled, Is.False);
            viewport.PushInput(down, true);
            viewport.PushInput(up, true);
            fixture.Step();
            Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
            Assert.That(cancel.Disabled, Is.True);
            Assert.That(fixture.Context.Failures, Is.Empty);
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void CraftAndCancelWaitForHostAndCancelSelectedActiveProduction()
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
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
        Assert.That(fixture.Gas, Is.EqualTo(gas));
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
        Assert.That(status.Text, Is.EqualTo("5 (0.4 s)"));
        Assert.That(progress.TooltipText, Does.Contain(recipe.OutputDefinition.DisplayName));

        fixture.StepTo(fixture.Queue.ActiveDeadlineTick);
        fixture.Reopen();
        Assert.That(status.Text, Is.EqualTo("4 (0.4 s)"));
        Assert.That(progress.Value, Is.EqualTo(duration));
        fixture.StepTo(fixture.Queue.ActiveDeadlineTick - duration / 2);
        fixture.Reopen();
        Assert.That(status.Text, Is.EqualTo("4 (0.2 s)"));
        Assert.That(progress.Value, Is.EqualTo(duration / 2));
        Assert.That(progress.MaxValue, Is.EqualTo(duration), "The bar represents one execution, not the entire queued batch.");

        fixture.Cancel.EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(progress.Value, Is.Zero);
        Assert.That(fixture.Cancel.Disabled, Is.True);
        Assert.That(fixture.Queue.TotalExecutions, Is.Zero);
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
    public void TakeAllButtonCollectsStationInventoryThroughHostRequest()
    {
        using var fixture = new Fixture();
        fixture.ProduceOne();
        var button = fixture.Crafting.GetNode<Button>("%TakeAll");
        Assert.That(button.Visible, Is.False);
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 1;
        Assert.That(button.Visible, Is.True);
        Assert.That(button.Disabled, Is.False);
        var before = fixture.OutputQuantity;
        button.EmitSignal(Button.SignalName.Pressed);
        Assert.That(fixture.Network.CraftingPending, Is.True);
        fixture.Step();
        Assert.That(fixture.Queue.Collection.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(fixture.OutputQuantity, Is.EqualTo(before + 1));
        Assert.That(fixture.Crafting.GetNode<Label>("%Feedback").Text, Is.EqualTo("Items collected."));
        Assert.That(fixture.Network.CraftingOutcome, Is.EqualTo(CraftingCommandOutcome.Succeeded));
        Assert.That(fixture.Network.CompletedCraftingAction, Is.EqualTo(CraftingAction.PickupAll));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void OccupiedIncompatibleCargoSlotRejectsCraftedItemsForClickAndDrag()
    {
        using var fixture = new Fixture();
        fixture.ProduceOne();
        fixture.GiveGas(1);
        fixture.Crafting.GetNode<TabBar>("%Tabs").CurrentTab = 1;
        var cargo = fixture.Crafting.GetNode<InventoryContainer>("%Inventory/PlayerInventory/InventoryContainer");
        ClickableIcon? occupied = null;
        foreach (var cell in cargo.Cells)
            if (cell.Binding is ItemCellBinding { Entity.DefinitionId: "mixed_gases" }) occupied = cell;
        Assert.That(occupied, Is.Not.Null);
        var source = fixture.OutputCell();
        Click(source);
        var pointer = fixture.Crafting.GetNode<ItemPointerOverlay>("Pointer");
        pointer.UpdateTarget(occupied);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
        Click(occupied!);
        Assert.That(fixture.Network.CraftingPending, Is.False);
        var empty = StationBoardingMenuTests.Empty(cargo);
        pointer.UpdateTarget(empty);
        Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
        using var drag = source._GetDragData(Vector2.Zero);
        Assert.That(occupied!._CanDropData(Vector2.Zero, drag), Is.False);
        Assert.That(empty._CanDropData(Vector2.Zero, drag), Is.True);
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

    private static int VisibleQueueCount(HBoxContainer queue)
    {
        var count = 0;
        foreach (var child in queue.GetChildren())
            if (child is IconWithLabel { Visible: true }) count++;
        return count;
    }

    [Test]
    public void PreviewOverflowDisablesCraftingWithoutEscapingTheUiCallback()
    {
        using var fixture = new Fixture();
        var original = GameplayDefinitions.Current.CraftingRecipes.GetById("hydrogen_recipe");
        var oversized = new CraftingRecipeDefinition(original.Id, original.DisplayName, original.Description,
            original.CategoryId, original.Output, [new CraftingComponentDefinition("mixed_gases", long.MaxValue)],
            original.ProductionTime, original.CraftingFee);
        var field = typeof(StationCraftingMenu).GetField("_recipe",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        field.SetValue(fixture.Crafting, oversized);
        var slider = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
        slider.MaxValue = 2;
        Assert.DoesNotThrow(() => slider.Value = 2);
        Assert.That(fixture.Craft.Disabled, Is.True);
        Assert.That(fixture.Crafting.GetNode<Label>("%Totals").Text, Is.EqualTo("Amount exceeds supported totals."));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void RepeatedFullSnapshotsWithUnchangedInventoryReuseThePlannedSelection()
    {
        using var fixture = new Fixture();
        fixture.GiveGas(3);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var baselineField = typeof(StationCraftingMenu).GetField("_plannedCollection", flags)!;
        var baseline = baselineField.GetValue(fixture.Crafting);
        var send = typeof(NetworkManager).GetMethod("SendCraftingState", flags)!;
        var slider = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
        slider.Value = 2;
        for (var index = 0; index < 3; index++)
        {
            var previous = fixture.Network.CurrentCrafting!.InventorySnapshot;
            send.Invoke(fixture.Network, [1, 0L, "", CraftingCommandOutcome.None]);
            Assert.That(fixture.Network.CurrentCrafting!.InventorySnapshot, Is.Not.SameAs(previous));
            fixture.Crafting._Process(0);
            Assert.That(baselineField.GetValue(fixture.Crafting), Is.SameAs(baseline));
            Assert.That(slider.Value, Is.EqualTo(2));
        }
        fixture.GiveGas(1);
        Assert.That(baselineField.GetValue(fixture.Crafting), Is.SameAs(fixture.Network.CurrentCrafting!.InventorySnapshot));
        Assert.That(slider.MaxValue, Is.EqualTo(fixture.Gas));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void InventoryNotificationsAreCoalescedUntilTheNextFrame()
    {
        using var fixture = new Fixture();
        var slider = fixture.Crafting.GetNode<HSlider>("%AmountSlider");
        var before = slider.MaxValue;
        for (var index = 0; index < 3; index++)
            Assert.That(fixture.Inventory.ItemStore.CreateItems(fixture.Inventory.ItemContainer, "mixed_gases", 1),
                Is.EqualTo(InventoryResult.Success));
        Assert.That(slider.MaxValue, Is.EqualTo(before));
        fixture.Crafting._Process(0);
        Assert.That(slider.MaxValue, Is.EqualTo(before + 3));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    [Test]
    public void LongQueuesReuseThePrewarmedWindowAndShowTheRemainingCount()
    {
        using var fixture = new Fixture();
        fixture.ClearCargo();
        fixture.GiveGas(20);
        var queue = fixture.Crafting.GetNode<HBoxContainer>("%QueueItems");
        var nodeCount = queue.GetChildCount();
        var first = queue.GetChild(0).GetInstanceId();
        for (var index = 0; index < 20; index++)
        {
            fixture.Crafting.GetNode<HSlider>("%AmountSlider").Value = 1;
            fixture.Craft.EmitSignal(Button.SignalName.Pressed);
            fixture.Step();
        }
        Assert.That(fixture.Network.CurrentCrafting!.Queue.Length, Is.EqualTo(20));
        Assert.That(queue.GetChildCount(), Is.EqualTo(nodeCount));
        Assert.That(queue.GetChild(0).GetInstanceId(), Is.EqualTo(first));
        Assert.That(VisibleQueueCount(queue), Is.EqualTo(8));
        Assert.That(queue.GetNode<Label>("RemainingQueue").Text, Is.EqualTo("+12 queued"));
        fixture.Crafting.GetNode<Button>("%CancelAll").EmitSignal(Button.SignalName.Pressed);
        fixture.Step();
        Assert.That(VisibleQueueCount(queue), Is.Zero);
        Assert.That(queue.GetNode<Label>("RemainingQueue").Visible, Is.False);
        Assert.That(queue.GetChildCount(), Is.EqualTo(nodeCount));
        Assert.That(fixture.Context.Failures, Is.Empty);
    }

    private static void Click(ClickableIcon cell, bool control = false)
    {
        using var input = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left, CtrlPressed = control };
        cell._GuiInput(input);
    }

    internal sealed class Fixture : IDisposable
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

        internal Fixture(Node? parent = null, string stationId = "refinery_station")
        {
            var world = Context.GameWorld;
            world.EnrollPlayer(1, "test:crafting-ui");
            world.ApproveSpawn(1, PlayerStartupData.Create());
            SpaceStationInstance? station = null;
            foreach (var candidate in world.SpaceStations)
                if (candidate.Definition.Id == stationId) { station = candidate; break; }
            _station = station ?? throw new AssertionException($"Generated world has no {stationId}.");
            var ship = world.LocalParticipant!.ControlledShip!;
            ship.GlobalPosition = _station.Position;
            Assert.That(Network.RequestStationPermission(_station.Id), Is.True);
            ship.GlobalPosition = _station.GetHubPosition(ship.Docking.HubIndex);
            Assert.That(Network.RequestStationLanding(), Is.True);
            _tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
            world.StepStationDocking(new(_tick));
            Menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn").Instantiate<StationBoardingMenu>();
            (parent ?? ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests")).AddChild(Menu);
            Reopen();
            Assert.That(Network.CurrentCrafting, Is.Not.Null);
        }

        internal void Reopen() => Menu.Bind(Inventory, _station.Definition.DisplayName, Network, _station.Id);
        internal TreeItem Select(string recipeId)
        {
            var recipes = Crafting.GetNode<Tree>("%Recipes");
            for (var group = recipes.GetRoot().GetFirstChild(); group != null; group = group.GetNext())
                for (var entry = group.GetFirstChild(); entry != null; entry = entry.GetNext())
                    if (GameplayDefinitions.Current.CraftingRecipes.All[entry.GetMetadata(0).AsInt32()].Id == recipeId)
                    {
                        entry.Select(0);
                        return entry;
                    }
            throw new AssertionException("Missing recipe " + recipeId);
        }
        internal void ClearCargo()
        {
            var store = Inventory.ItemStore;
            var removed = store.CreateContainer(Inventory.InventorySnapshot.Capacity);
            foreach (var item in Inventory.InventorySnapshot.Slots)
                if (item != null) Assert.That(store.CollectItem(item.Id, removed), Is.EqualTo(item.Count));
            store.DestroyContainer(removed);
            Crafting._Process(0);
        }
        internal void Give(string itemId, int amount)
        {
            Assert.That(Inventory.ItemStore.CreateItems(Inventory.ItemContainer, itemId, amount), Is.EqualTo(InventoryResult.Success));
            Crafting._Process(0);
        }
        internal void GiveGas(int amount) => Give("mixed_gases", amount);
        internal void Step()
        {
            Network.GameplaySimulation.Step(++_tick, _ => true, (_, _, _) => { });
            Crafting._Process(0);
        }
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
