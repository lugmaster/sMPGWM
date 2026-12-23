using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.PlayerControllerSystem;

namespace sMPGWM.Tests.UiSystem;

[TestFixture]
public class PlayerInputPolicyTests
{
    [Test]
    public void CommunicationsReturnAfterLandingAndBoardingWhileFlightStaysLocked()
    {
        var policy = new PlayerInputPolicy();
        policy.SetSessionActive(true);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.True);
        policy.SetDockingState(true, false);
        Assert.That(policy.CanControlPlayer, Is.False);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.False);
        policy.SetDockingState(true, true);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.True);
        Assert.That(policy.CanControlPlayer, Is.False);
        policy.SetHasBlockingWindow(true);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.False);
        policy.SetHasBlockingWindow(false);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.True);
        Assert.That(policy.CanControlPlayer, Is.False);
        policy.SetHasPendingAcknowledgement(true);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.False);
        policy.SetHasPendingAcknowledgement(false);
        policy.SetDockingState(false, false);
        Assert.That(policy.IsContextAvailable(InputContext.Communications), Is.True);
        Assert.That(policy.CanControlPlayer, Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InventoryPreparationGatesEveryContextWithoutChangingSessionOrWindowState(bool sessionStoppedDuringPreparation)
    {
        var policy = new PlayerInputPolicy();
        policy.SetSessionActive(true);
        policy.SetInventoryInteractionAvailable(true);
        policy.SetAbilityTargeting(true, false);
        var changes = new List<bool>();
        policy.CanControlPlayerChanged += changes.Add;
        policy.SetPresentationPreparing(true);
        policy.SetPresentationPreparing(true);
        foreach (var context in Enum.GetValues<InputContext>())
            Assert.That(policy.IsContextAvailable(context), Is.False);
        Assert.That(policy.CanUseFlightPointerActions(false), Is.False);
        Assert.That(changes, Is.EqualTo(new[] { false }));
        if (sessionStoppedDuringPreparation) policy.SetSessionActive(false);
        policy.SetPresentationPreparing(false);
        foreach (var context in Enum.GetValues<InputContext>())
            Assert.That(policy.IsContextAvailable(context), Is.EqualTo(!sessionStoppedDuringPreparation));
        Assert.That(changes, Is.EqualTo(sessionStoppedDuringPreparation ? new[] { false } : new[] { false, true }));
    }

    [Test]
    public void TargetingKeepsFlightMovementAndMenuShortcutsButCapturesPointerUntilRelease()
    {
        var policy = new PlayerInputPolicy();
        policy.SetSessionActive(true);
        var availabilityChanges = 0;
        policy.CanControlPlayerChanged += _ => availabilityChanges++;
        policy.SetAbilityTargeting(true, false);

        Assert.That(policy.IsContextAvailable(InputContext.Flight), Is.True);
        Assert.That(policy.IsContextAvailable(InputContext.AbilityTargeting), Is.True);
        Assert.That(policy.IsContextAvailable(InputContext.MenuShortcuts), Is.True);
        Assert.That(policy.CanUseFlightPointerActions(false), Is.False);
        policy.SetAbilityTargeting(false, true);
        Assert.That(policy.IsContextAvailable(InputContext.AbilityTargeting), Is.False);
        Assert.That(policy.CanUseFlightPointerActions(false), Is.False);
        policy.SetAbilityTargeting(false, false);
        Assert.That(policy.CanUseFlightPointerActions(false), Is.True);
        Assert.That(policy.CanUseFlightPointerActions(true), Is.False);
        Assert.That(availabilityChanges, Is.Zero);
    }

    [Test]
    public void InventoryEditingAndRequiredMessagesHaveDistinctPermissions()
    {
        var policy = new PlayerInputPolicy();
        policy.SetSessionActive(true);
        policy.SetHasBlockingWindow(true);
        policy.SetInventoryInteractionAvailable(true);
        Assert.That(policy.IsContextAvailable(InputContext.InventoryInteraction), Is.True);
        Assert.That(policy.IsContextAvailable(InputContext.MenuInteraction), Is.True);
        Assert.That(policy.IsContextAvailable(InputContext.MenuShortcuts), Is.True);
        Assert.That(policy.IsContextAvailable(InputContext.Flight), Is.False);

        policy.SetHasPendingAcknowledgement(true);
        Assert.That(policy.IsContextAvailable(InputContext.InventoryInteraction), Is.False);
        Assert.That(policy.IsContextAvailable(InputContext.MenuShortcuts), Is.False);
        Assert.That(policy.IsContextAvailable(InputContext.MenuInteraction), Is.True);
        policy.SetSessionActive(false);
        foreach (var context in Enum.GetValues<InputContext>())
            Assert.That(policy.IsContextAvailable(context), Is.False);
    }

    [Test]
    public void TextEntryPermitsOnlyEscapeWhileCaptureAndAcknowledgementBlockAllShortcuts()
    {
        Assert.That(PlayerInputPolicy.AllowsMenuShortcut(InputRestriction.None, false), Is.True);
        Assert.That(PlayerInputPolicy.AllowsMenuShortcut(InputRestriction.TextEntry, false), Is.False);
        Assert.That(PlayerInputPolicy.AllowsMenuShortcut(InputRestriction.TextEntry, true), Is.True);
        InputRestriction[] blocked = [InputRestriction.BindingCapture, InputRestriction.RequiredAcknowledgement,
            InputRestriction.BindingCapture | InputRestriction.TextEntry];
        foreach (var reason in blocked)
        {
            Assert.That(PlayerInputPolicy.AllowsMenuShortcut(reason, true), Is.False, $"Escape with {reason}");
            Assert.That(PlayerInputPolicy.AllowsMenuShortcut(reason, false), Is.False, $"Shortcut with {reason}");
        }
    }

    [Test]
    public void BlockingAndSessionChangesOnlyNotifyWhenControlAvailabilityChanges()
    {
        var policy = new PlayerInputPolicy();
        var changes = new List<bool>();
        policy.CanControlPlayerChanged += changes.Add;
        Assert.That(policy.CanControlPlayer, Is.False);
        policy.SetSessionActive(true);
        policy.SetSessionActive(true);
        policy.SetHasBlockingWindow(true);
        policy.SetHasBlockingWindow(true);
        policy.SetHasBlockingWindow(false);
        Assert.That(policy.CanControlPlayer, Is.True);

        policy.SetHasBlockingWindow(true);
        policy.SetSessionActive(false);
        policy.SetHasBlockingWindow(false);
        Assert.That(policy.CanControlPlayer, Is.False);
        policy.SetSessionActive(true);
        Assert.That(policy.CanControlPlayer, Is.True);
        Assert.That(changes, Is.EqualTo(new[] { true, false, true, false, true }));
    }
}
