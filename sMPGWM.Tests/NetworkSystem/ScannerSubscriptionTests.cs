using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class ScannerSubscriptionTests
{
    private TestSessionContext _context = null!;
    private ShipController _observer = null!;
    private ShipController _target = null!;
    private NetworkManager Network => _context.GameSession.NetworkManager;
    private ShipSensorController Sensors => _context.GameSession.PlayerController.ShipSensorController!;

    [SetUp]
    public void SetUp()
    {
        _context = new TestSessionContext();
        try
        {
            var world = _context.GameWorld;
            world.Loadout = new DevelopmentLoadout();
            world.ApproveSpawn(1, PlayerStartupData.Create());
            world.ApproveSpawn(2, PlayerStartupData.Create());
            _observer = world.Players[1].ControlledShip!;
            _target = world.Players[2].ControlledShip!;
            _observer.GlobalPosition = Vector2.Zero;
            _target.GlobalPosition = new Vector2(100, 0);
            _observer.ShipRuntime.SetStatModifiers(new(StatContributionKind.Player, 1),
                [new(ShipStat.EnergyProduction, StatModifierOperation.Flat, 500)]);
            Sensors.Bind(_observer);
            Sensors.HandleSelection(true, true);
            Assert.That(Sensors.ScanTarget, Is.SameAs(_target));
            Assert.That(Network.ScannerSummary, Is.Not.Null);
        }
        catch
        {
            _context.Dispose();
            throw;
        }
    }

    [TearDown]
    public void TearDown()
    {
        _context.Dispose();
        Assert.That(_context.Failures, Is.Empty);
        Assert.That(_context.Errors, Is.Empty);
    }

    [Test]
    public void TargetChangesReplaceSummaryAndReturningToRangeCreatesANewSummary()
    {
        var initial = Network.ScannerSummary;
        _context.GameWorld.ApproveSpawn(3, PlayerStartupData.Create());
        var second = _context.GameWorld.Players[3].ControlledShip!;
        second.GlobalPosition = new Vector2(200, 0);
        second.AbilitySelection.Replace([new("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator")]);

        Network.UpdateScanTarget(second);
        Assert.That(Network.ScannerSummary, Is.Not.SameAs(initial));
        Assert.That(Network.ScannerSummary!.AbilityDefinitionIds.ToArray(), Is.EqualTo(new[] { "shieldRecharge" }));
        var secondSummary = Network.ScannerSummary;
        second.GlobalPosition = new Vector2(1500, 0);
        Network.UpdateScanTarget(second);
        Assert.That(Network.ScannerSummary, Is.SameAs(secondSummary));
        second.GlobalPosition = new Vector2(1500.25f, 0);
        Network.UpdateScanTarget(second);
        Assert.That(Network.ScannerSummary, Is.Null);
        second.GlobalPosition = new Vector2(100, 0);
        Network.UpdateScanTarget(second);
        Assert.That(Network.ScannerSummary, Is.Not.Null);
        Assert.That(Network.ScannerSummary, Is.Not.SameAs(secondSummary));
    }

    [Test]
    public void ControlGenerationChangeRebuildsHostSummary()
    {
        var initial = Network.ScannerSummary;
        _context.GameWorld.Players[1].CompleteRespawn();
        Network.UpdateScanTarget(_target);
        Assert.That(Network.ScannerSummary, Is.Not.Null);
        Assert.That(Network.ScannerSummary, Is.Not.SameAs(initial));
    }

    [Test]
    public void PowerLossClearsSummaryImmediately()
    {
        _observer.ShipRuntime.SetCondition(GameplayDefinitions.Current.Conditions.GetById("disrupted"), true);
        Assert.That(Sensors.ScanTarget, Is.Null);
        Assert.That(Network.ScannerSummary, Is.Null);
    }

    [Test]
    public void SessionStopClearsSummaryAndPreventsFurtherUpdates()
    {
        Network.StopSession();
        Assert.That(Network.ScannerSummary, Is.Null);
        Network.UpdateScanTarget(_target);
        Assert.That(Network.ScannerSummary, Is.Null);
    }

    [Test]
    public void PhysicsCadenceRefreshesHostSummaryWithoutSensorChangeNotifications()
    {
        _target.AbilitySelection.Replace([]);
        Network.UpdateScanTarget(_target);
        var initial = Network.ScannerSummary;
        Assert.That(initial!.AbilityDefinitionIds.Length, Is.Zero);
        var changes = 0;
        Sensors.Changed += () => changes++;
        Sensors.SelectionChanged += () => changes++;

        _target.AbilitySelection.Replace([new("shieldRecharge", AbilitySourceKind.Equipment, "shield_generator")]);
        Sensors.Refresh();
        Assert.That(changes, Is.Zero);
        Network._PhysicsProcess(1d / 60);
        Assert.That(Network.ScannerSummary, Is.SameAs(initial));
        Network._PhysicsProcess(1d / 60);
        Assert.That(changes, Is.Zero);
        Assert.That(Network.ScannerSummary, Is.Not.SameAs(initial));
        Assert.That(Network.ScannerSummary!.AbilityDefinitionIds.ToArray(), Is.EqualTo(new[] { "shieldRecharge" }));
    }
}
