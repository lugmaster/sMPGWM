using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ConsumableTargetingTests
{
    private const long CastTick = 100;
    private TestWorldContext _context = null!;
    private AbilityRuntime _abilities = null!;
    private ShipController _caster = null!;
    private ShipController _other = null!;
    private ItemEntity _stack = null!;
    private AbilitySource _source;
    private readonly List<DroneLaunch> _launches = [];
    private AbilitySourceEntry Entry => _stack.GetAbility(0);

    [SetUp]
    public void SetUp()
    {
        _context = new TestWorldContext(new StartLoadout());
        _abilities = new AbilityRuntime(GameplayDefinitions.Current);
        _launches.Clear();
        _abilities.DroneLaunched += _launches.Add;
        var world = _context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        _caster = world.Players[1].ControlledShip!;
        _other = world.Players[2].ControlledShip!;
        _caster.GlobalPosition = new(1000, 1000);
        _other.GlobalPosition = _caster.GlobalPosition + Vector2.Right * 100;
        foreach (var ship in world.Ships)
        {
            ship.ShipRuntime.SetFaction(1);
            ship.ShipRuntime.CommitConfiguration(0);
            for (var tick = 1; tick < CastTick; tick++) ship.ShipRuntime.AdvanceResources(tick);
        }
    }

    [TearDown]
    public void TearDown()
    {
        _abilities.Dispose();
        _context.Dispose();
    }

    private void Equip(string itemId)
    {
        _stack = ItemFixture.Place(_context.GameWorld.ItemStore, _caster.InventoryController.ItemContainer, 0, itemId, 2);
        var equipment = _caster.EquipmentController;
        Assert.That(equipment.SetConsumable(itemId, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
        _caster.AbilitySelection.Replace([new(Entry.AbilityId, AbilitySourceKind.Consumable, itemId)]);
        Assert.That(_caster.AbilitySelection.TryGetSource(Entry.AbilityId, out _source), Is.True);
    }

    private void AssertRejected(ShipController target, AbilityActivationResult expected)
    {
        var before = _caster.InventoryController.InventorySnapshot;
        var energy = _caster.ShipRuntime.Energy.Current;
        var targetRevision = target.ShipRuntime.Revision;
        Assert.That(_caster.RequestAbility(_abilities, Entry.AbilityId, _source, target, CastTick, _context.GameWorld),
            Is.EqualTo(expected));
        Assert.That(_caster.InventoryController.InventorySnapshot, Is.SameAs(before));
        Assert.That(_context.GameWorld.ItemStore.GetItem(_stack.Id).Count, Is.EqualTo(2));
        Assert.That(_caster.ShipRuntime.Energy.Current, Is.EqualTo(energy));
        Assert.That(_caster.ShipRuntime.AbilityDeadline(Entry.AbilityId, _source), Is.Zero);
        Assert.That(target.ShipRuntime.Revision, Is.EqualTo(targetRevision));
        Assert.That(_launches, Is.Empty);
    }

    private void AssertAccepted(ShipController target)
    {
        var fixture = _caster.GlobalTransform * _caster.ShipRuntime.ToolFixturePoint;
        Assert.That(_caster.RequestAbility(_abilities, Entry.AbilityId, _source, target, CastTick, _context.GameWorld),
            Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(_context.GameWorld.ItemStore.GetItem(_stack.Id).Count, Is.EqualTo(1));
        Assert.That(_caster.ShipRuntime.AbilityDeadline(Entry.AbilityId, _source), Is.EqualTo(CastTick + Entry.CooldownTicks));
        if (_stack.ItemDefinition.CategoryId == "drone")
        {
            Assert.That(_launches, Has.Count.EqualTo(1));
            Assert.That(_launches[0].Sequence, Is.Positive);
            Assert.That(_launches[0], Is.EqualTo(new DroneLaunch(CastTick, _launches[0].Sequence, _caster.EntityId,
                target.EntityId, _abilities.GameplayCatalogues.Items.GetIndexById(_stack.DefinitionId), fixture)));
        }
        else Assert.That(_launches, Is.Empty);
    }

    [TestCase("repair_drone", "hostile")]
    [TestCase("shield_stabilizing_drone", "ally")]
    [TestCase("battery_drones", "self")]
    [TestCase("sabotage_drone", "ally")]
    [TestCase("disrupter_drone", "hostile")]
    public void DronesApplyToLivingShipsRegardlessOfFaction(string itemId, string relationship)
    {
        Equip(itemId);
        var target = relationship == "self" ? _caster : _other;
        if (relationship == "hostile") target.ShipRuntime.SetFaction(2);
        target.ShipRuntime.SetHealthCurrent(10);
        AssertAccepted(target);
        if (itemId == "repair_drone")
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(45));
        else
        {
            Assert.That(target.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
            Assert.That(target.ShipRuntime.ActiveBehaviours[0].DefinitionId, Is.EqualTo(Entry.AbilityId));
        }
        if (target != _caster) Assert.That(_caster.ShipRuntime.ActiveBehaviours, Is.Empty);
    }

    [TestCase("weapon_kit")]
    [TestCase("mining_kit")]
    public void KitsRejectAllOtherShipsBeforeSpendingAndCanThenBeUsedOnSelf(string itemId)
    {
        Equip(itemId);
        AssertRejected(_other, AbilityActivationResult.InvalidTarget);
        _other.ShipRuntime.SetFaction(2);
        AssertRejected(_other, AbilityActivationResult.InvalidTarget);
        Assert.That(_other.ShipRuntime.ActiveBehaviours, Is.Empty);
        AssertAccepted(_caster);
        Assert.That(_caster.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(1));
        Assert.That(_caster.ShipRuntime.ActiveBehaviours[0].DefinitionId, Is.EqualTo(Entry.AbilityId));
    }

    [TestCase(1)]
    [TestCase(2)]
    public void SalvageRequiresAnEligibleWreckInRange(int faction)
    {
        Equip("salvage_drones");
        _other.ShipRuntime.SetFaction(faction);
        AssertRejected(_other, AbilityActivationResult.InvalidTarget);
        _other.ShipRuntime.SetHealthCurrent(0);
        _other.GlobalPosition = _caster.GlobalPosition + Vector2.Right * 601;
        AssertRejected(_other, AbilityActivationResult.OutOfRange);
        _other.GlobalPosition = _caster.GlobalPosition + Vector2.Right * 600;
        AssertAccepted(_other);
        Assert.That(_other.ShipRuntime.IsAlive, Is.True);
        Assert.That(_other.ShipRuntime.Health.Current, Is.EqualTo(50));
    }

    [Test]
    public void SalvageCannotOverrideARequestedRespawn()
    {
        Equip("salvage_drones");
        _other.ShipRuntime.SetHealthCurrent(0);
        var world = _context.GameWorld;
        Assert.That(world.RequestRespawn(2, _other.EntityId, world.Players[2].ControlGeneration), Is.True);
        AssertRejected(_other, AbilityActivationResult.InvalidTarget);
        Assert.That(_other.ShipRuntime.IsAlive, Is.False);
    }

    [TestCase("repair_drone")]
    [TestCase("disrupter_drone")]
    public void LivingTargetDronesRejectWrecksAndRespectRange(string itemId)
    {
        Equip(itemId);
        _other.ShipRuntime.SetFaction(2);
        _other.ShipRuntime.SetHealthCurrent(10);
        _other.GlobalPosition = _caster.GlobalPosition + Vector2.Right * 601;
        AssertRejected(_other, AbilityActivationResult.OutOfRange);
        _other.GlobalPosition = _caster.GlobalPosition + Vector2.Right * 100;
        _other.ShipRuntime.SetHealthCurrent(0);
        AssertRejected(_other, AbilityActivationResult.InvalidTarget);
    }
}
