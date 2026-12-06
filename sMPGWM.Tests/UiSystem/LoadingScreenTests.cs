using Godot;
using sMPGWM.Scripts.UiSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class LoadingScreenTests
{
    [Test]
    public void HistoryRetainsStepsUpdatesDetailsAndClearsWithoutReplacingControls()
    {
        var screen = CreateScreen();
        try
        {
            var panel = screen.GetNode<PanelContainer>("LoadingSteps");
            var scroll = panel.GetChild<ScrollContainer>(0);
            var label = scroll.GetChild<Label>(0);
            Assert.That(panel.Visible, Is.False);
            var steps = new List<string> { "Catalogues: ships ready", "Asteroid appearances: colliders (1/208)" };
            screen.UpdateSteps(steps);
            Assert.That(panel.Visible, Is.True);
            Assert.That(label.Text, Is.EqualTo(string.Join('\n', steps)));
            steps[1] = "Asteroid appearances: colliders (208/208)";
            screen.UpdateSteps(steps);
            Assert.That(label.Text, Does.Contain("208/208"));
            steps.Add("Asteroid fields: placing arrangements");
            screen.UpdateSteps(steps);
            Assert.That(label.Text, Is.EqualTo(string.Join('\n', steps)));
            Assert.That(scroll.GetChild<Label>(0), Is.SameAs(label));
            steps[0] = "Catalogues: ships and loadouts ready";
            screen.UpdateSteps(steps);
            Assert.That(label.Text, Is.EqualTo(string.Join('\n', steps)),
                "An earlier row may change while the count and latest row stay unchanged.");
            screen.UpdateSteps(Array.Empty<string>());
            Assert.That(panel.Visible, Is.False);
            Assert.That(label.Text, Is.Empty);
        }
        finally { screen.Free(); }
    }

    [TestCase(1920, 1080)]
    [TestCase(640, 480)]
    public void WrappedHistoryFitsAboveProgressAndDoesNotResetManualScrolling(int width, int height)
    {
        var screen = CreateScreen();
        try
        {
            screen.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopLeft);
            screen.Size = new Vector2(width, height);
            var steps = new string[128];
            for (var index = 0; index < steps.Length; index++)
                steps[index] = $"Asteroid fields: placing arrangements for field {index + 1}; checking spacing and boundaries";
            screen.UpdateSteps(steps);
            screen.UpdateProgress(70, "Asteroid fields: placing arrangements; checking spacing and field boundaries (125/200)");
            SortLayout(screen);
            var panel = screen.GetNode<PanelContainer>("LoadingSteps");
            var progress = screen.GetNode<ProgressBar>("%LoadingBar");
            var status = screen.GetNode<Label>("%LoadingStatusLabel");
            var scroll = panel.GetChild<ScrollContainer>(0);
            var label = scroll.GetChild<Label>(0);
            Assert.That(panel.GetRect().End.Y, Is.LessThanOrEqualTo(progress.GetGlobalRect().Position.Y));
            Assert.That(panel.GetRect().End.X, Is.LessThanOrEqualTo(screen.Size.X));
            Assert.That(label.AutowrapMode, Is.EqualTo(TextServer.AutowrapMode.WordSmart));
            Assert.That(status.AutowrapMode, Is.EqualTo(TextServer.AutowrapMode.WordSmart));
            Assert.That(status.GetGlobalRect().End.Y, Is.LessThanOrEqualTo(screen.Size.Y));
            Assert.That(scroll.GetVScrollBar().MaxValue, Is.GreaterThan(scroll.Size.Y));
            scroll.ScrollVertical = 0;
            screen.UpdateSteps(steps);
            Assert.That(scroll.ScrollVertical, Is.Zero, "Unchanged progress must let the reader scroll through earlier steps.");
        }
        finally { screen.Free(); }
    }

    private static LoadingScreen CreateScreen()
    {
        var screen = GD.Load<PackedScene>("res://scenes/ui/loading_screen.tscn").Instantiate<LoadingScreen>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(screen);
        return screen;
    }

    private static void SortLayout(Node node)
    {
        for (var pass = 0; pass < 8; pass++) SortChildren(node);
    }

    private static void SortChildren(Node node)
    {
        // Synchronous engine tests do not drain deferred container layout notifications.
        if (node is Control control) control.EmitSignal(Control.SignalName.MinimumSizeChanged);
        if (node is Container container) container.Notification((int)Container.NotificationSortChildren);
        foreach (var child in node.GetChildren()) SortChildren(child);
    }
}
