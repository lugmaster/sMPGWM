using Godot;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationCommunicationsTests
{
    [Test]
    public void PayingAFineRequiresAnExplicitChoiceAfterDenial()
    {
        var view = Create();
        try
        {
            var requests = 0;
            var payments = 0;
            view.PermissionRequested += () => { requests++; view.SetPending(); };
            view.FinePaymentRequested += () => { payments++; view.SetPending(); };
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
            view.PermissionRequested += () => requests++;
            view.Retract(7, "Trading Station");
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
            view.PermissionRequested += () => { requests++; view.SetPending(); };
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
    public void ConfigurableStationActionsHaveSeparateDockedContextAndPromptsRefresh()
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var changed = KeyBindingSettings.CreateCurrentBindings();
        var view = Create();
        try
        {
            var docked = 0;
            for (var index = 0; index < KeyBindingCatalog.Actions.Length; index++)
            {
                var action = KeyBindingCatalog.Actions[index];
                if (action.Action is "BoardStation" or "LiftOff")
                {
                    Assert.That(action.Context, Is.EqualTo(InputContext.Docked));
                    docked++;
                }
                if (action.Action != "CommunicationsOption1") continue;
                changed[index, 0] = new InputEventKey { PhysicalKeycode = Key.F8 };
                changed[index, 1] = new InputEventKey { PhysicalKeycode = Key.F9 };
            }
            Assert.That(docked, Is.EqualTo(2));
            KeyBindingSettings.Apply(changed);
            view.Open(1, "Station");
            Assert.That(view.GetNode<Button>("%FirstOption").Text, Does.Contain("F8"));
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
