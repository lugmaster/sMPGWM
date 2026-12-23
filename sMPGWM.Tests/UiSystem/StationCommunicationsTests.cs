using Godot;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationCommunicationsTests
{
    [Test]
    public void ContactRequiresWeaponsOffAndClearanceSurvivesCancelAndAnOutOfRangeLanding()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var canvas = context.UiCanvas;
        world.EnrollPlayer(1, "test:communications");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.LocalParticipant!.ControlledShip!;
        var station = world.SpaceStations[0];
        ship.GlobalPosition = station.Position + Vector2.Right * 600;
        world.StepSpaceStations(new(0));
        var sensors = context.GameSession.PlayerController.ShipSensorController!;
        sensors.Bind(ship);
        var points = world.StationAssets!.Get(station.DefinitionIndex).Shapes[0].Points;
        var center = Vector2.Zero;
        foreach (var point in points) center += point;
        sensors.SelectAt(station.Position + center / points.Length);
        Assert.That(sensors.SelectedTarget?.Station, Is.SameAs(station));
        canvas.SetNavigationEnabled(true);
        canvas._Process(0);
        var view = canvas.GetNode<StationCommunications>("%PlayerHud/RadarAnchor/StationCommunications");
        var first = view.GetNode<Button>("%FirstOption");
        var second = view.GetNode<Button>("%SecondOption");
        var message = view.GetNode<Label>("%Dialogue");
        Press(Key.C);
        Assert.That(message.Text, Does.Contain("deactivate").And.Contain("weapon systems").And.Contain("Goodbye"));
        Assert.That(first.Visible, Is.False);
        Press(Key.Key1);
        Assert.That(ship.Docking.HasPermission, Is.False);
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.AuthoritativeTick), Is.True);
        canvas._Process(0);
        Assert.That(view.Visible, Is.False);
        Press(Key.C);
        Assert.That(first.Text, Is.EqualTo("[1] Ask Landing Permission"));
        Assert.That(second.Text, Is.EqualTo("[C] Cancel"));
        Press(Key.Key1);
        Assert.That(ship.Docking.StationId, Is.EqualTo(station.Id));
        Assert.That(first.Text, Is.EqualTo("[1] Land"));
        Press(Key.C);
        Assert.That(view.Visible, Is.False);
        Press(Key.C);
        Assert.That(first.Text, Is.EqualTo("[1] Land"));
        first.EmitSignal(Button.SignalName.Pressed);
        Assert.That(message.Text, Is.EqualTo("You need to get closer to landing area."));
        Assert.That(first.Disabled, Is.False);
        Assert.That(ship.Docking.ControlsLocked, Is.False);
        ship.GlobalPosition = station.GetHubPosition(ship.Docking.HubIndex);
        Press(Key.Key1);
        Assert.That(ship.Docking.Phase, Is.EqualTo(StationDockingPhase.Landing));
        Assert.That(view.Visible, Is.False);
        world.StepStationDocking(new(ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks));
        sensors.Bind(null);
        canvas._Process(0);
        Assert.That(view.Visible, Is.True);
        Assert.That(first.Text, Is.EqualTo("[1] Board"));
        Assert.That(second.Text, Is.EqualTo("[C] Cancel (Take Off)"));
        second.EmitSignal(Button.SignalName.Pressed);
        Assert.That(ship.Docking.ControlsLocked, Is.False);
        Assert.That(view.Visible, Is.False);

        void Press(Key key)
        {
            using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true };
            canvas.GetViewport().PushInput(input, true);
        }
    }

    [Test]
    public void PayingAFineRequiresAnExplicitChoiceAfterDenial()
    {
        var view = Create();
        try
        {
            var requests = 0;
            var payments = 0;
            view.PrimaryRequested += () =>
            {
                if (view.Dialogue == StationDialogue.PayFine) payments++;
                else requests++;
                view.SetPending();
            };
            view.Warn(7, "Trading Station", 125);
            view.SelectFirst();
            Assert.That(view.Visible, Is.False);
            Assert.That(payments, Is.Zero);
            view.Open(7, "Trading Station");
            view.SelectFirst();
            view.SetAnswer("Landing denied.", 125);
            Assert.That(view.GetNode<Button>("%FirstOption").Text, Does.Contain("Pay fine").And.Contain("125"));
            view.SelectFirst();
            view.SelectFirst();
            Assert.That(payments, Is.EqualTo(1));
            Assert.That(requests, Is.EqualTo(1));
            view.SetAnswer("Fine paid.");
            view.SelectFirst();
            Assert.That(payments, Is.EqualTo(1));
            Assert.That(requests, Is.EqualTo(2));
        }
        finally { view.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RetractionClosesAfterFiveSecondsOrDismissAndCannotCloseNewDialogue(bool dismiss)
    {
        var view = Create();
        try
        {
            var requests = 0;
            view.PrimaryRequested += () => requests++;
            view.Open(7, "Trading Station", StationDialogue.Retraction);
            Assert.That(view.GetNode<Label>("%Dialogue").Text, Is.EqualTo("Landing permission retracted"));
            Assert.That(view.GetNode<Button>("%FirstOption").Text, Does.Contain("Dismiss"));
            Assert.That(view.GetNode<Button>("%SecondOption").Visible, Is.False);
            view._Process(4.99);
            Assert.That(view.Visible, Is.True);
            if (dismiss) view.GetNode<Button>("%FirstOption").EmitSignal(BaseButton.SignalName.Pressed);
            else view._Process(.02);
            Assert.That(view.Visible, Is.False);
            Assert.That(requests, Is.Zero);
            view.Open(7, "Trading Station");
            view._Process(10);
            Assert.That(view.Visible, Is.True);
            Assert.That(view.GetNode<Button>("%SecondOption").Visible, Is.True);
            view.SelectFirst();
            Assert.That(requests, Is.EqualTo(1));
        }
        finally { view.Free(); }
    }

    [Test]
    public void PendingRequestBlocksDuplicatesAndDisplaysGranted()
    {
        var view = Create();
        try
        {
            var requests = 0;
            view.PrimaryRequested += () => { requests++; view.SetPending(); };
            view.Open(1, "Station");
            view.SelectFirst();
            view.SelectFirst();
            Assert.That(requests, Is.EqualTo(1));
            Assert.That(view.GetNode<Label>("%Dialogue").Text, Is.EqualTo("Asking for landing permission"));
            Assert.That(view.GetNode<Button>("%FirstOption").Disabled, Is.True);
            view.SetAnswer("Granted");
            Assert.That(view.GetNode<Label>("%Dialogue").Text, Does.EndWith("Granted"));
            view.SelectSecond();
            Assert.That(view.Visible, Is.False);
        }
        finally { view.Free(); }
    }

    [Test]
    public void DockedPromptsRefreshWithBothCommunicationsBindings()
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var changed = KeyBindingSettings.CreateCurrentBindings();
        var view = Create();
        try
        {
            view.Open(1, "Station", StationDialogue.Board);
            for (var index = 0; index < KeyBindingCatalog.Actions.Length; index++)
            {
                var action = KeyBindingCatalog.Actions[index];
                if (action.Action == "Communications") changed[index, 0] = new InputEventKey { PhysicalKeycode = Key.F7 };
                if (action.Action != "CommunicationsOption1") continue;
                changed[index, 0] = new InputEventKey { PhysicalKeycode = Key.F8 };
                changed[index, 1] = new InputEventKey { PhysicalKeycode = Key.F9 };
            }
            KeyBindingSettings.Apply(changed);
            Assert.That(view.GetNode<Button>("%FirstOption").Text, Is.EqualTo("[F8] Board"));
            Assert.That(view.GetNode<Button>("%SecondOption").Text, Is.EqualTo("[F7] Cancel (Take Off)"));
            Assert.That(InputMap.EventIsAction(new InputEventKey { PhysicalKeycode = Key.F9 }, "CommunicationsOption1", true), Is.True);
            var saved = KeyBindingSettings.Serialize(changed);
            Assert.That(saved["CommunicationsOption1"].AsGodotDictionary()["secondary"].AsGodotDictionary()["physical_key"].AsString(), Is.EqualTo("F9"));
        }
        finally { KeyBindingSettings.Apply(original); view.Free(); }
    }

    private static StationCommunications Create()
    {
        var view = GD.Load<PackedScene>("res://scenes/ui/player_hud/station_communications.tscn").Instantiate<StationCommunications>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(view);
        return view;
    }
}
