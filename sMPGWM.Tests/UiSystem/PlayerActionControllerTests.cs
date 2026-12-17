using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.PlayerControllerSystem;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
public class PlayerActionControllerTests
{
    [Test]
    public void Requests_ReadCurrentPolicyAndFocusRatherThanCachedValues()
    {
        var policy = new PlayerInputPolicy();
        var focused = true;
        var activations = new List<int>();
        var controller = new PlayerActionController(policy, activations.Add, () => focused);
        controller.RequestHotbarActivation(4);
        policy.SetSessionActive(true);
        controller.RequestHotbarActivation(0);
        policy.SetHasBlockingWindow(true);
        controller.RequestHotbarActivation(1);
        policy.SetHasBlockingWindow(false);
        focused = false;
        controller.RequestHotbarActivation(2);
        focused = true;
        controller.RequestHotbarActivation(3);

        Assert.That(activations, Is.EqualTo(new[] { 0, 3 }));
    }
}
