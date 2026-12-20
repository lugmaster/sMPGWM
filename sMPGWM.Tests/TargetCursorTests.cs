using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class TargetCursorTests
{
    private TestWorldContext _context = null!;
    private ShipController _caster = null!;
    private ShipController _target = null!;

    [SetUp]
    public void SetUp()
    {
        _context = new(new StartLoadout());
        var world = _context.GameWorld;
        world.BindLocalPeer(1);
        _caster = world.Entities[world.ApproveSpawn(1, new("fighter")).EntityId];
        _target = world.Entities[world.ApproveSpawn(2, new("fighter")).EntityId];
        _caster.GlobalPosition = Vector2.Zero;
        _target.GlobalPosition = new(200, 0);
    }

    [TearDown]
    public void TearDown() => _context.Dispose();

    private static AbilityTargetPreview Aim(string ability, string? item = null, TargetCategories? targets = null)
    {
        var data = GameplayDefinitions.Current;
        Assert.That(data.AbilityDefinitions.TryGetPlan(ability, out var plan), Is.True);
        if (targets.HasValue) plan = plan with { Definition = plan.Definition with { Targets = targets.Value } };
        var consumable = item == null ? null : (ConsumableItemDefinition)data.Items.GetById(item);
        return new(data, plan, consumable, 0);
    }

    [Test]
    public void HoverAndActiveAbilitiesUseCurrentRelationsWithoutChangingASelection()
    {
        var hostile = Aim("infection");
        var support = Aim("energyProductionSurge");
        var neutral = Aim("energyProductionSurge", targets: TargetCategories.Neutral);
        var mixed = Aim("energyProductionSurge", targets: TargetCategories.Neutral | TargetCategories.Enemy);
        var point = _target.DisplayedPosition;
        Assert.That(AbilityTargetPreview.Hover(_caster, null), Is.EqualTo(CursorKind.Default));
        Assert.That(AbilityTargetPreview.Hover(_caster, _caster), Is.EqualTo(CursorKind.Default));
        Assert.That(hostile.CursorFor(_caster, null, point, 0), Is.EqualTo(CursorKind.RedCrosshair));
        Assert.That(support.CursorFor(_caster, null, point, 0), Is.EqualTo(CursorKind.LightBlueCrosshair));
        Assert.That(mixed.CursorFor(_caster, null, point, 0), Is.EqualTo(CursorKind.RedCrosshair));
        Assert.That(support.CursorFor(_caster, _caster, point, 0), Is.EqualTo(CursorKind.LightBlueCrosshair));
        Assert.That(hostile.CursorFor(_caster, _caster, point, 0), Is.EqualTo(CursorKind.Disabled));
        foreach (var faction in new[] { 1, 2, 0 })
        {
            _target.ShipRuntime.SetFaction(faction);
            var hover = faction == 2 ? CursorKind.RedCrosshair : CursorKind.LightBlueCrosshair;
            Assert.That(AbilityTargetPreview.Hover(_caster, _target), Is.EqualTo(hover));
            Assert.That(hostile.CursorFor(_caster, _target, point, 0), Is.EqualTo(faction == 2 ? hover : CursorKind.Disabled));
            Assert.That(support.CursorFor(_caster, _target, point, 0), Is.EqualTo(faction == 1 ? hover : CursorKind.Disabled));
            Assert.That(neutral.CursorFor(_caster, _target, point, 0), Is.EqualTo(faction == 0 ? hover : CursorKind.Disabled));
            Assert.That(mixed.CursorFor(_caster, _target, point, 0), Is.EqualTo(faction == 1 ? CursorKind.Disabled : hover));
        }
    }

    [Test]
    public void PurgeAllowsCleanShipsWithinRangeOnlyForConfiguredTargets()
    {
        var aim = Aim("purge");
        CursorKind Preview(AbilityTargetPreview preview) => preview.CursorFor(_caster, _target, _target.GlobalPosition, 0);
        Assert.That(_target.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(aim.CursorFor(_caster, _caster, Vector2.Zero, 0), Is.EqualTo(CursorKind.LightBlueCrosshair));
        Assert.That(Preview(aim), Is.EqualTo(CursorKind.LightBlueCrosshair));
        _target.ShipRuntime.SetFaction(2);
        Assert.That(Preview(aim), Is.EqualTo(CursorKind.Disabled));
        Assert.That(Preview(Aim("purge", targets: TargetCategories.All)), Is.EqualTo(CursorKind.RedCrosshair));
        _target.ShipRuntime.SetFaction(0);
        Assert.That(Preview(aim), Is.EqualTo(CursorKind.LightBlueCrosshair));
        _target.GlobalPosition = new(601, 0);
        Assert.That(Preview(aim), Is.EqualTo(CursorKind.Disabled));
    }

    [Test]
    public void PreviewRejectsWrongLifeStateRangeImmunityAndFullHealthWithoutApplyingEffects()
    {
        var world = _context.GameWorld;
        var target = _target.ShipRuntime;
        var drone = Aim("raiseHealth", "repair_drone");
        var salvage = Aim("salvageDrones", "salvage_drones");
        var infection = Aim("infection");
        CursorKind Preview(AbilityTargetPreview aim) => aim.CursorFor(_caster, _target, _target.DisplayedPosition, 0);
        Assert.That(Preview(drone), Is.EqualTo(CursorKind.Disabled));
        Assert.That(Preview(salvage), Is.EqualTo(CursorKind.Disabled));
        target.SetHealthCurrent(10);
        target.SetFaction(0);
        Assert.That(Preview(drone), Is.EqualTo(CursorKind.LightBlueCrosshair));
        target.SetFaction(2);
        _target.GlobalPosition = new(601, 0);
        Assert.That(Preview(drone), Is.EqualTo(CursorKind.Disabled));
        _target.GlobalPosition = new(600, 0);
        var revision = target.Revision;
        Assert.That(Preview(drone), Is.EqualTo(CursorKind.RedCrosshair));
        Assert.That(Preview(infection), Is.EqualTo(CursorKind.RedCrosshair));
        Assert.That(target.Revision, Is.EqualTo(revision));
        target.SetCondition(GameplayDefinitions.Current.Conditions.GetById("infectionImmune"), true);
        Assert.That(Preview(infection), Is.EqualTo(CursorKind.Disabled));
        target.SetHealthCurrent(0);
        Assert.That(ShipTargetPicker.Pick(world, _target.DisplayedPosition), Is.SameAs(_target));
        Assert.That(Preview(drone), Is.EqualTo(CursorKind.Disabled));
        Assert.That(Preview(salvage), Is.EqualTo(CursorKind.RedCrosshair));
        Assert.That(world.RequestRespawn(2, _target.EntityId, world.Players[2].ControlGeneration), Is.True);
        Assert.That(Preview(salvage), Is.EqualTo(CursorKind.Disabled));
    }

    [TestCase("psionic_drain")]
    [TestCase("disruptiveExplosion")]
    public void PointCastsAcceptEmptySpaceUpToTheRangeRingAndIgnoreShipRelations(string ability)
    {
        var aim = Aim(ability);
        var empty = new Vector2(600, 0);
        Assert.That(ShipTargetPicker.Pick(_context.GameWorld, empty), Is.Null);
        Assert.That(aim.CursorFor(_caster, null, empty, 0), Is.EqualTo(CursorKind.RedCrosshair));
        Assert.That(aim.CursorFor(_caster, null, new(601, 0), 0), Is.EqualTo(CursorKind.Disabled));
        Assert.That(aim.CursorFor(_caster, _target, _target.DisplayedPosition, 0), Is.EqualTo(CursorKind.RedCrosshair));
    }

    [Test]
    public void TeleportPreviewRequiresAnEmptyDestinationInRange()
    {
        var jump = Aim("shortRangeTeleport");
        var position = _target.DisplayedPosition;
        Assert.That(jump.CursorFor(_caster, _target, position, 0), Is.EqualTo(CursorKind.Disabled));
        Assert.That(jump.CursorFor(_caster, _caster, _caster.GlobalPosition, 0), Is.EqualTo(CursorKind.Disabled));
        Assert.That(jump.CursorFor(_caster, null, new(450, 0), 0), Is.EqualTo(CursorKind.LightBlueCrosshair));
        Assert.That(jump.CursorFor(_caster, null, new(451, 0), 0), Is.EqualTo(CursorKind.Disabled));
    }

    [TestCase("psionic_drain")]
    [TestCase("disruptiveExplosion")]
    [TestCase("shortRangeTeleport")]
    public void DestinationPreviewAndConfirmationRejectInvalidCasts(string ability)
    {
        var data = GameplayDefinitions.Current;
        var aim = Aim(ability);
        var point = new Vector2(100, 0);
        var runtime = _caster.ShipRuntime;
        var expensive = new AbilityTargetPreview(data, aim.Plan, null, runtime.Energy.Current + 1);
        Assert.That(expensive.CursorFor(_caster, null, point, 0), Is.EqualTo(CursorKind.Disabled));
        Assert.That(expensive.Rejection(_caster, _caster, point, 0), Is.EqualTo(AbilityActivationResult.InsufficientEnergy));
        Assert.That(aim.CursorFor(_caster, null, new(float.NaN, 0), 0), Is.EqualTo(CursorKind.Disabled));
        runtime.SetCondition(data.Conditions.GetById("silenced"), true);
        Assert.That(aim.CursorFor(_caster, null, point, 0), Is.EqualTo(CursorKind.Disabled));
        Assert.That(aim.Rejection(_caster, _caster, point, 0), Is.EqualTo(AbilityActivationResult.BlockedByCondition));
    }

    [TestCase("disruptiveExplosion", "disruptionImmune")]
    [TestCase("psionic_drain", "malfunctionImmune")]
    public void PointPreviewOutlinesAllEligibleShipsInTheCircleAndClearsOnPointerExit(string id, string immunity)
    {
        var aim = Aim(id);
        Assert.That(aim.Range, Is.EqualTo(600));
        Assert.That(aim.Radius, Is.EqualTo(200));
        var world = _context.GameWorld;
        var other = world.Entities[world.ApproveSpawn(3, new("fighter")).EntityId];
        var ally = world.Entities[world.ApproveSpawn(4, new("fighter")).EntityId];
        _target.ShipRuntime.SetFaction(2);
        other.ShipRuntime.SetFaction(2);
        _target.GlobalPosition = new(420, 0);
        other.GlobalPosition = new(800, 0);
        ally.GlobalPosition = new(600, 0);
        var overlay = new AbilityTargetOverlay(world, _caster, aim);
        world.AddChild(overlay);
        var revision = _target.ShipRuntime.Revision;
        void AimAt(float x)
        {
            var point = new Vector2(x, 0);
            overlay.UpdatePointer(ally, point, 0, aim.CursorFor(_caster, ally, point, 0) != CursorKind.Disabled);
        }
        static bool Outlined(ShipController ship) => ship.ShipPresentation.Sprite.GetInstanceShaderParameter("hovered").AsBool();

        AimAt(600);
        Assert.That(Outlined(_target), Is.True);
        Assert.That(Outlined(other), Is.True);
        Assert.That(Outlined(ally), Is.False);
        AimAt(599);
        Assert.That(Outlined(_target), Is.True);
        Assert.That(Outlined(other), Is.False);
        AimAt(601);
        Assert.That(Outlined(_target), Is.False);
        Assert.That(Outlined(other), Is.False);
        Assert.That(_target.ShipRuntime.Revision, Is.EqualTo(revision));
        _target.ShipRuntime.SetCondition(GameplayDefinitions.Current.Conditions.GetById(immunity), true);
        AimAt(600);
        Assert.That(Outlined(_target), Is.False);
        Assert.That(Outlined(other), Is.True);
        overlay.ClearPointer();
        Assert.That(Outlined(other), Is.False);
    }

    [Test]
    public void ShipPreviewChecksDirectRangeAndUsesTheSelectedCarrierForDelayedBlasts()
    {
        var drone = Aim("raiseHealth", "repair_drone");
        var charge = Aim("delayedExplosion");
        var jump = Aim("shortRangeTeleport");
        Assert.That(drone.Range, Is.EqualTo(600));
        Assert.That(drone.Radius, Is.Zero);
        Assert.That(jump.Range, Is.EqualTo(450));
        Assert.That(charge.Radius, Is.EqualTo(200));
        _target.ShipRuntime.SetFaction(2);
        Assert.That(drone.Highlights(_caster, _target, null, Vector2.Zero, 0), Is.False);
        _target.ShipRuntime.SetHealthCurrent(10);
        Assert.That(drone.Highlights(_caster, _target, null, Vector2.Zero, 0), Is.True);
        var world = _context.GameWorld;
        var carrier = world.Entities[world.ApproveSpawn(3, new("fighter")).EntityId];
        carrier.ShipRuntime.SetFaction(2);
        carrier.GlobalPosition = new(550, 0);
        _target.GlobalPosition = new(700, 0);
        Assert.That(drone.Highlights(_caster, _target, null, Vector2.Zero, 0), Is.False);
        Assert.That(charge.Highlights(_caster, _target, null, Vector2.Zero, 0), Is.False);
        Assert.That(charge.Highlights(_caster, _target, carrier, carrier.DisplayedPosition, 0), Is.True);
        _target.Hide();
        Assert.That(charge.Highlights(_caster, _target, carrier, carrier.DisplayedPosition, 0), Is.False);
    }

    [Test]
    public void PickingFollowsRenderedHullsAndPrefersMatchingShipsUnderThePointer()
    {
        var world = _context.GameWorld;
        var position = _target.DisplayedPosition;
        _target.ShipPresentation.Present(Vector2.Zero, 1);
        Assert.That(ShipTargetPicker.Pick(world, position), Is.Null);
        _target.ShipRuntime.SetHealthCurrent(0);
        _target.ShipPresentation.Present(Vector2.Zero, 1);
        Assert.That(ShipTargetPicker.Pick(world, Vector2.Zero), Is.SameAs(_caster));
        Assert.That(ShipTargetPicker.Pick(world, Vector2.Zero, TargetLifeState.RevivableWreck), Is.SameAs(_target));
        _target.Hide();
        Assert.That(ShipTargetPicker.Pick(world, Vector2.Zero, TargetLifeState.RevivableWreck), Is.SameAs(_caster));
    }

    [Test]
    public void ItemPlacementOverridesWorldHoverUntilItEnds()
    {
        try
        {
            Cursors.SetWorld(CursorKind.RedCrosshair);
            Cursors.SetPlacement(false);
            Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
            Cursors.SetWorld(CursorKind.LightBlueCrosshair);
            Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Disabled));
            Cursors.SetPlacement(true);
            Assert.That(Cursors.Current, Is.EqualTo(CursorKind.Default));
            Cursors.SetPlacement(null);
            Assert.That(Cursors.Current, Is.EqualTo(CursorKind.LightBlueCrosshair));
        }
        finally
        {
            Cursors.SetWorld(CursorKind.Default);
            Cursors.SetPlacement(null);
        }
    }
}
