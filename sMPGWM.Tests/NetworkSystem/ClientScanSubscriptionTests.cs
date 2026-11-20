using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ClientScanSubscriptionTests
{
    private const string ObserverId = "11111111111111111111111111111111";
    private const string TargetId = "22222222222222222222222222222222";
    private TestWorldContext _context = null!;
    private ShipController Observer => _context.GameWorld.Entities[ObserverId];
    private ShipController Target => _context.GameWorld.Entities[TargetId];
    private ClientScanSubscription _subscription = null!;

    [SetUp]
    public void SetUp()
    {
        _context = new TestWorldContext();
        try
        {
            _context.GameWorld.SpawnEntity(new(ObserverId, "fighter", Vector2.Zero, 0, Vector2.Zero));
            _context.GameWorld.SpawnEntity(new(TargetId, "fighter", Vector2.Zero, 0, Vector2.Zero));
            _subscription = new ClientScanSubscription();
            _subscription.Update(Observer, Target, 1);
        }
        catch { _context.Dispose(); throw; }
    }

    [TearDown]
    public void TearDown() => _context.Dispose();

    [Test]
    public void UnchangedTargetPreservesIdentityAndRetriesAtTheDeadline()
    {
        var identity = _subscription.Identity;
        Assert.That(_subscription.ShouldSend(100), Is.True);
        _subscription.Sent(100);
        _subscription.Update(Observer, Target, 1);
        Assert.That(_subscription.Identity, Is.EqualTo(identity));
        Assert.That(_subscription.ShouldSend(199), Is.False);
        Assert.That(_subscription.ShouldSend(200), Is.True);
    }

    [Test]
    public void OlderSummaryCannotReplaceAcceptedRevision()
    {
        var summary = new ScannerSummary(2, [], []);
        _subscription.Receive(summary);
        _subscription.Receive(new ScannerSummary(1, [], []));
        Assert.That(_subscription.ScannerSummary, Is.SameAs(summary));
        Assert.That(_subscription.Pending, Is.False);
    }

    [TestCase("target")]
    [TestCase("generation")]
    [TestCase("invalidation")]
    public void ContextChangeInvalidatesOldRepliesAndClearsSummary(string change)
    {
        var identity = _subscription.Identity;
        _subscription.Receive(new ScannerSummary(1, [], []));
        switch (change)
        {
            case "target": _subscription.Update(Observer, null, 1); break;
            case "generation": _subscription.Update(Observer, Target, 2); break;
            case "invalidation": _subscription.Receive(null); break;
        }
        Assert.That(_subscription.Matches(1, identity), Is.False);
        Assert.That(_subscription.ScannerSummary, Is.Null);
        Assert.That(_subscription.Pending, Is.True);
    }

    [Test]
    public void ClearingReleasesShipsAndStopsRetries()
    {
        _subscription.Receive(new ScannerSummary(1, [], []));
        _subscription.Clear();
        Assert.That(_subscription.Observer, Is.Null);
        Assert.That(_subscription.Target, Is.Null);
        Assert.That(_subscription.ScannerSummary, Is.Null);
        Assert.That(_subscription.ShouldSend(200), Is.False);
    }
}
