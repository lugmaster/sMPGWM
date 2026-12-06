using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.PlayerControllerSystem;

namespace sMPGWM.Tests.MessageSystem;

public class MessageControllerTests
{
    private static MessageController Create()
    {
        var controller = new MessageController(error => Assert.Fail(error.ToString()));
        controller.RegisterSender(new MessageSender("a", "Sender"));
        controller.RegisterSender(new MessageSender("b", "Sender"));
        return controller;
    }

    [Test]
    public void ReceiveReadAndDuplicate_PublishOnlyCommittedChanges()
    {
        using var controller = Create();
        var notifications = 0;
        controller.Changed += snapshot =>
        {
            notifications++;
            Assert.That(snapshot, Is.SameAs(controller.MessageSnapshot));
            Assert.That(snapshot.UnreadForSender("a") + snapshot.UnreadForSender("b"), Is.EqualTo(snapshot.UnreadCount));
        };
        Assert.That(controller.Receive("one", "a", "Subject", "", MessageType.NonBlocking), Is.True);
        var original = controller.MessageSnapshot;
        Assert.That(original.UnreadCount, Is.EqualTo(1));
        Assert.That(controller.MarkRead("one"), Is.True);
        Assert.That(controller.MarkRead("one"), Is.False);
        Assert.That(controller.MarkRead("missing"), Is.False);
        Assert.That(controller.Receive("one", "b", "Replacement", "Body", MessageType.Blocking), Is.False);
        Assert.That(notifications, Is.EqualTo(2));
        Assert.That(controller.MessageSnapshot.Find("one")!.Subject, Is.EqualTo("Subject"));
        Assert.That(controller.MessageSnapshot.UnreadCount, Is.Zero);
        Assert.That(original.Find("one")!.IsRead, Is.False);
        Assert.Throws<NotSupportedException>(() => ((IList<PlayerMessage>)original.Messages).Clear());
    }

    [Test]
    public void Ordering_SeparatesSameNameSendersAndBreaksTimeTiesByArrival()
    {
        using var controller = Create();
        var time = DateTimeOffset.UtcNow;
        controller.Receive("b1", "b", "", "", MessageType.NonBlocking, time);
        controller.Receive("a1", "a", "", "", MessageType.Blocking, time);
        controller.Receive("a2", "a", "", "", MessageType.NonBlocking, time);
        Assert.That(controller.MessageSnapshot.Messages.Select(message => message.Id), Is.EqualTo(new[] { "a2", "a1", "b1" }));
        Assert.That(controller.MessageSnapshot.UnreadForSender("a"), Is.EqualTo(2));
        Assert.That(controller.MessageSnapshot.UnreadForSender("b"), Is.EqualTo(1));
    }

    [Test]
    public void SenderUnreadTotals_AreIndependentInEachSnapshot()
    {
        using var controller = Create();
        controller.Receive("a1", "a", "", "", MessageType.NonBlocking);
        controller.Receive("a2", "a", "", "", MessageType.NonBlocking);
        controller.Receive("b1", "b", "", "", MessageType.NonBlocking);
        var beforeRead = controller.MessageSnapshot;
        controller.MarkRead("a1");
        var afterFirstRead = controller.MessageSnapshot;
        controller.MarkRead("a2");

        Assert.That(beforeRead.UnreadForSender("a"), Is.EqualTo(2));
        Assert.That(afterFirstRead.UnreadForSender("a"), Is.EqualTo(1));
        Assert.That(controller.MessageSnapshot.UnreadForSender("a"), Is.Zero);
        Assert.That(controller.MessageSnapshot.UnreadForSender("b"), Is.EqualTo(1));
        Assert.That(controller.MessageSnapshot.UnreadForSender("unknown"), Is.Zero);
        Assert.That(controller.MessageSnapshot.UnreadCount, Is.EqualTo(1));
    }

    [Test]
    public void InvalidInputs_DoNotPublish()
    {
        using var controller = Create();
        Assert.Throws<ArgumentException>(() => controller.RegisterSender(new MessageSender("", "Name")));
        Assert.Throws<ArgumentException>(() => controller.RegisterSender(new MessageSender("id", "")));
        Assert.Throws<ArgumentException>(() => controller.Receive("", "a", "", "", MessageType.NonBlocking));
        Assert.Throws<ArgumentException>(() => controller.Receive("id", "unknown", "", "", MessageType.NonBlocking));
        Assert.Throws<ArgumentNullException>(() => controller.Receive("id", "a", null!, "", MessageType.NonBlocking));
        Assert.Throws<ArgumentNullException>(() => controller.Receive("id", "a", "", null!, MessageType.NonBlocking));
        Assert.Throws<ArgumentOutOfRangeException>(() => controller.Receive("id", "a", "", "", (MessageType)7));
        Assert.That(controller.RegisterSender(new MessageSender("a", "Other Name")), Is.False);
        Assert.That(controller.MessageSnapshot.Messages, Is.Empty);
    }

    [Test]
    public void Acknowledgement_IsIndependentOfReadingAndProcessesOneArrivalAtATime()
    {
        using var controller = Create();
        controller.Receive("first", "a", "", "", MessageType.Blocking);
        controller.Receive("ordinary", "a", "", "", MessageType.NonBlocking);
        controller.Receive("second", "b", "", "", MessageType.Blocking);
        Assert.That(controller.MessageSnapshot.Find("ordinary")!.OutstandingAcknowledgement, Is.False);
        Assert.That(controller.MessageSnapshot.Find("first")!.OutstandingAcknowledgement, Is.True);
        var beforeAcknowledgement = controller.MessageSnapshot;
        controller.MarkRead("first");
        controller.MarkRead("second");
        Assert.That(controller.PendingAcknowledgement!.Id, Is.EqualTo("first"));
        Assert.That(controller.Receive("first", "a", "", "", MessageType.Blocking), Is.False);
        controller.AcknowledgeCurrent();
        Assert.That(controller.MessageSnapshot.Find("first")!.OutstandingAcknowledgement, Is.False);
        Assert.That(beforeAcknowledgement.Find("first")!.OutstandingAcknowledgement, Is.True);
        Assert.That(controller.PendingAcknowledgement!.Id, Is.EqualTo("second"));
        controller.AcknowledgeCurrent();
        Assert.That(controller.PendingAcknowledgement, Is.Null);
        controller.MarkRead("ordinary");
        Assert.That(controller.PendingAcknowledgement, Is.Null);
    }

    [Test]
    public void ObserverFailure_DoesNotSkipOtherObserversAndReentrantWritesAreRejected()
    {
        var errors = new List<Exception>();
        using var controller = new MessageController(errors.Add);
        controller.RegisterSender(new MessageSender("a", "A"));
        controller.Changed += _ => throw new InvalidOperationException();
        var observed = false;
        controller.Changed += _ => { observed = true; Assert.That(controller.MarkRead("one"), Is.False); };
        controller.Receive("one", "a", "", "", MessageType.NonBlocking);
        Assert.That(observed, Is.True);
        Assert.That(errors.Count, Is.EqualTo(1));
        Assert.That(controller.MessageSnapshot.UnreadCount, Is.EqualTo(1));
    }

    [Test]
    public void RequiredAcknowledgement_BlocksControlsIndependentlyOfWindowsAndSession()
    {
        var policy = new PlayerInputPolicy();
        policy.SetSessionActive(true);
        policy.SetHasPendingAcknowledgement(true);
        policy.SetHasBlockingWindow(true);
        policy.SetHasBlockingWindow(false);
        Assert.That(policy.CanControlPlayer, Is.False);
        policy.SetSessionActive(false);
        policy.SetHasPendingAcknowledgement(false);
        Assert.That(policy.CanControlPlayer, Is.False);
        policy.SetSessionActive(true);
        Assert.That(policy.CanControlPlayer, Is.True);
    }
}
