using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Tests.NetworkSystem;

internal class JoinProtocolTests
{
    [Test]
    public void MissingItemsCannotCompleteOrExtendSnapshotDeadline()
    {
        var client = new ClientJoinProtocol(100);
        Assert.That(client.ApplyItems(0), Is.False);
        client.Begin("token", 0);
        client.AcceptHello("token", 10);
        Assert.That(client.ApplyItems(15), Is.False);
        client.ApplySnapshot(90);
        Assert.That(client.HasWorld, Is.True);
        Assert.That(client.Complete(100), Is.False);
        Assert.That(client.ApplySnapshot(105), Is.False);
        Assert.That(client.ApplyItems(110), Is.False);
        Assert.That(client.Expired(110), Is.True);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CancellationWhileWaitingForItemsOrCompletionRejectsLateCallbacks(bool itemsApplied)
    {
        var client = new ClientJoinProtocol(100);
        client.Begin("token", 0);
        client.AcceptHello("token", 1);
        client.ApplySnapshot(2);
        if (itemsApplied) client.ApplyItems(3);
        client.Stop();
        Assert.That(client.ApplyItems(4), Is.False);
        Assert.That(client.Complete(5), Is.False);
        Assert.That(client.HasWorld, Is.False);
    }

    [Test]
    public void MembershipSnapshotIsReusedUntilMembershipChanges()
    {
        var host = new HostJoinProtocol(100);
        var empty = host.Snapshot();
        Assert.That(empty, Is.Empty);
        Assert.That(host.Begin(2, 0), Is.True);
        var first = host.Snapshot();
        Assert.That(first.Length, Is.EqualTo(1));
        Assert.That(host.Snapshot(), Is.SameAs(first));
        Assert.That(host.Begin(2, 1), Is.False);
        Assert.That(host.Remove(3, out _), Is.False);
        Assert.That(host.Snapshot(), Is.SameAs(first));
        Assert.That(host.Advance(2, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 1), Is.True);
        Assert.That(first[0].Value.Phase, Is.EqualTo(PeerJoinPhase.Verified));
        Assert.That(host.Snapshot(), Is.SameAs(first));
        Assert.That(host.Begin(3, 1), Is.True);
        var both = host.Snapshot();
        Assert.That(both.Length, Is.EqualTo(2));
        Assert.That(first.Length, Is.EqualTo(1));
        Assert.That(host.Reject(2, 2), Is.True);
        Assert.That(host.Snapshot(), Is.SameAs(both));
        Assert.That(host.Remove(2, out _), Is.True);
        var remaining = host.Snapshot();
        Assert.That(remaining.Length, Is.EqualTo(1));
        Assert.That(remaining[0].Key, Is.EqualTo(3));
        Assert.That(both.Length, Is.EqualTo(2));
        host.Clear();
        Assert.That(host.Snapshot(), Is.Empty);
        Assert.That(remaining[0].Key, Is.EqualTo(3));
    }

    [Test]
    public void HostRejectsOutOfOrderAndDuplicateMessagesWithoutExtendingDeadline()
    {
        var host = new HostJoinProtocol(100);
        Assert.That(host.Begin(2, 0), Is.True);
        Assert.That(host.Begin(2, 50), Is.False);
        Assert.That(host.Advance(2, PeerJoinPhase.Connected, PeerJoinPhase.Ready, 50), Is.False);
        Assert.That(host.Advance(2, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 60), Is.True);
        Assert.That(host.Advance(2, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 150), Is.False);
        Assert.That(host.Advance(2, PeerJoinPhase.Verified, PeerJoinPhase.Spawning, 160), Is.False);
        Assert.That(host.Snapshot().Single().Value.Expired(160), Is.True);
    }

    [Test]
    public void PendingPeersExpireAtTheirOwnPhaseDeadlines()
    {
        var host = new HostJoinProtocol(100);
        host.Begin(2, 0);
        host.Begin(3, 0);
        host.Begin(4, 0);
        Assert.That(host.Advance(3, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 10), Is.True);
        Assert.That(host.Advance(4, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 10), Is.True);
        Assert.That(host.Advance(4, PeerJoinPhase.Verified, PeerJoinPhase.Spawning, 20), Is.True);
        var peers = host.Snapshot();
        Assert.That(peers.Length, Is.EqualTo(3));
        foreach (var peer in peers)
        {
            var deadline = peer.Key switch { 2 => 100UL, 3 => 110UL, _ => 120UL };
            Assert.That(peer.Value.Expired(deadline - 1), Is.False, peer.Value.Phase.ToString());
            Assert.That(peer.Value.Expired(deadline), Is.True, peer.Value.Phase.ToString());
        }
    }

    [Test]
    public void RejectionAfterSpawnAllocationIsTerminalUntilRemovalAndDoesNotAnnounceMembership()
    {
        var host = new HostJoinProtocol(100);
        host.Begin(2, 0);
        host.Advance(2, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 1);
        host.Advance(2, PeerJoinPhase.Verified, PeerJoinPhase.Spawning, 2);
        Assert.That(host.Reject(2, 3), Is.True);
        Assert.That(host.Reject(2, 100), Is.False);
        Assert.That(host.Advance(2, PeerJoinPhase.Spawning, PeerJoinPhase.Ready, 4), Is.False);
        var rejected = host.Snapshot().Single().Value;
        Assert.That(rejected.ReceivesWorld, Is.False);
        Assert.That(rejected.Expired(502), Is.False);
        Assert.That(rejected.Expired(503), Is.True);
        Assert.That(host.Remove(2, out var wasReady), Is.True);
        Assert.That(wasReady, Is.False);
        Assert.That(host.Remove(2, out _), Is.False);
        Assert.That(host.Begin(2, 600), Is.True);
        Assert.That(host.Is(2, PeerJoinPhase.Connected), Is.True);
    }

    [Test]
    public void ReadyPeerHasNoJoinDeadlineAndDepartureIsPublishedOnlyOnce()
    {
        var host = new HostJoinProtocol(100);
        host.Begin(2, 0);
        host.Advance(2, PeerJoinPhase.Connected, PeerJoinPhase.Verified, 1);
        host.Advance(2, PeerJoinPhase.Verified, PeerJoinPhase.Spawning, 2);
        Assert.That(host.Advance(2, PeerJoinPhase.Spawning, PeerJoinPhase.Ready, 3), Is.True);
        Assert.That(host.Snapshot().Single().Value.Expired(10000), Is.False);
        host.Reject(2, 10000);
        Assert.That(host.Remove(2, out var wasReady), Is.True);
        Assert.That(wasReady, Is.True);
        Assert.That(host.Remove(2, out var again), Is.False);
        Assert.That(again, Is.False);
        host.Clear();
        Assert.That(host.Begin(2, 11000), Is.True);
    }

    [Test]
    public void ClientRequiresMatchingHelloAndAppliedSnapshotBeforeCompletion()
    {
        var client = new ClientJoinProtocol(100);
        Assert.That(client.Complete(0), Is.False);
        Assert.That(client.Begin("token", 0), Is.True);
        Assert.That(client.Begin("replacement", 5), Is.False);
        Assert.That(client.ApplySnapshot(5), Is.False);
        Assert.That(client.AcceptHello("wrong", 5), Is.False);
        Assert.That(client.AcceptHello("token", 10), Is.True);
        Assert.That(client.AcceptHello("token", 15), Is.False);
        Assert.That(client.Complete(15), Is.False);
        Assert.That(client.ApplySnapshot(20), Is.True);
        Assert.That(client.HasWorld, Is.True);
        Assert.That(client.Phase, Is.EqualTo(ClientJoinPhase.AwaitingItems));
        Assert.That(client.Complete(25), Is.False);
        Assert.That(client.ApplyItems(26), Is.True);
        Assert.That(client.ApplyItems(27), Is.False);
        Assert.That(client.ApplySnapshot(25), Is.False);
        Assert.That(client.Complete(30), Is.True);
        Assert.That(client.Complete(35), Is.False);
        Assert.That(client.Expired(10000), Is.False);
    }

    [Test]
    public void ClientCannotAdvanceAfterDeadline()
    {
        var client = new ClientJoinProtocol(100);
        client.Begin("token", 0);
        Assert.That(client.AcceptHello("token", 100), Is.False);
        Assert.That(client.Expired(100), Is.True);

        client = new ClientJoinProtocol(100);
        client.Begin("token", 0);
        client.AcceptHello("token", 10);
        Assert.That(client.ApplySnapshot(110), Is.False);
        Assert.That(client.Expired(110), Is.True);

        client = new ClientJoinProtocol(100);
        client.Begin("token", 0);
        client.AcceptHello("token", 10);
        client.ApplySnapshot(20);
        client.ApplyItems(30);
        Assert.That(client.Expired(109), Is.False);
        Assert.That(client.Complete(110), Is.False);
        Assert.That(client.Expired(110), Is.True);
    }

    [Test]
    public void DisconnectDuringSnapshotApplicationCannotPublishReady()
    {
        var client = new ClientJoinProtocol(100);
        client.Begin("token", 0);
        client.AcceptHello("token", 1);
        client.Stop();
        Assert.That(client.ApplySnapshot(2), Is.False);
        Assert.That(client.Complete(3), Is.False);
        Assert.That(client.HasWorld, Is.False);
        Assert.That(client.Expired(10000), Is.False);
        Assert.That(new ClientJoinProtocol(100).Begin("fresh", 10000), Is.True);
    }
}
