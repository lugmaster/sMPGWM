using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("NUnit", "NUnit1032", Justification = "TearDown frees the Godot nodes and their children.")]
public sealed class ActiveEffectListTests
{
    private TestWorldContext _context = null!;
    private AbilityRuntime _abilities = null!;
    private NetworkManager _network = null!;
    private ShipController _ship = null!;
    private PlayerStatsPanel _panel = null!;
    private GridContainer _grid = null!;

    [SetUp]
    public void SetUp()
    {
        _context = new TestWorldContext(new StartLoadout());
        var world = _context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, new("fighter"));
        _ship = world.LocalParticipant!.ControlledShip!;
        _ship.ShipRuntime.CommitConfiguration(0);
        _abilities = new AbilityRuntime(GameplayDefinitions.Current);
        _network = new NetworkManager { GameWorld = world, AbilityRuntime = _abilities };
        _panel = GD.Load<PackedScene>("res://scenes/ui/player_hud/player_stats_panel.tscn").Instantiate<PlayerStatsPanel>();
        world.AddChild(_panel);
        _panel.Bind(_network);
        _grid = _panel.GetNode<GridContainer>("%ActiveEffects");
    }

    [TearDown]
    public void TearDown()
    {
        _panel.Free();
        _network.Free();
        _abilities.Dispose();
        _context.Dispose();
    }

    private IconWithLabel Icon(int index) => _grid.GetChild<IconWithLabel>(index);
    private string Caption(int index) => Icon(index).GetNode<Label>("Value").Text;
    private string Badge(int index) => Icon(index).GetNode<Label>("Icon/Source").Text;

    private void Apply(string id, long tick, EffectSource sourceId = EffectSource.None)
    {
        var data = GameplayDefinitions.Current;
        var ability = data.AbilityDefinitions.GetById(id);
        var definition = data.Effects.GetById(ability.EffectId);
        Assert.That(_abilities.Execute(_ship.ShipRuntime, definition, tick, _abilities.NextIdentity(), _ship.EntityId, 0,
            sourceId: sourceId, ability: ability), Is.EqualTo(AbilityActivationResult.Accepted));
    }

    [Test]
    public void SeparateSourcesShowTheirOwnStacksAndTimersAndRebindAfterPurge()
    {
        var state = _ship.ShipRuntime;
        EffectSource[] sources = [EffectSource.Runtime, EffectSource.Equipment,
            EffectSource.Consumable, EffectSource.Weapon];
        for (var i = 0; i < sources.Length; i++)
        {
            state.Expire(i * 60);
            Apply("infection", i * 60, sources[i]);
        }
        foreach (var sourceId in sources) Apply("infection", 180, sourceId);
        _panel._Process(0);
        Assert.That(_grid.GetChildCount(), Is.EqualTo(4));
        for (var i = 0; i < sources.Length; i++)
        {
            Assert.That(Icon(i).TooltipText, Does.Contain(sources[i].ToString()));
            Assert.That(Badge(i), Is.EqualTo(sources[i].ToString()[..1]));
            Assert.That(Caption(i), Is.EqualTo($"{i + 2}s ×2"));
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 120; i++) _panel._Process(0);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);

        Apply("purge", 180, EffectSource.Runtime);
        _panel._Process(0);
        Assert.That(Icon(3).Visible, Is.False);
        for (var i = 0; i < 3; i++)
        {
            Assert.That(Icon(i).TooltipText, Does.Contain(sources[i + 1].ToString()));
            Assert.That(Badge(i), Is.EqualTo(sources[i + 1].ToString()[..1]));
            Assert.That(Caption(i), Is.EqualTo($"{i + 3}s ×2"));
        }
        state.Expire(360);
        _panel._Process(0);
        Assert.That(Badge(0), Is.EqualTo("C"));
        Assert.That(Caption(0), Is.EqualTo("1s ×2"));
        Assert.That(Badge(1), Is.EqualTo("W"));
        Assert.That(Caption(1), Is.EqualTo("2s ×2"));
        Assert.That(Badge(2), Is.EqualTo("E"));
        Assert.That(Caption(2), Is.EqualTo("2s"));
        state.Expire(480);
        Apply("infection", 480);
        _panel._Process(0);
        Assert.That(Badge(0), Is.Empty);
        Assert.That(Icon(0).TooltipText, Does.Not.Contain("Equipment"));
        Assert.That(Icon(1).Visible, Is.False);
    }

    [Test]
    public void StacksShowNextExpiryAndRespectSuppressionAndControlLoss()
    {
        var state = _ship.ShipRuntime;
        Assert.That(_grid.IsVisibleInTree(), Is.False);
        Apply("infection", 0);
        state.Expire(60);
        Apply("infection", 60);
        Apply("shieldCapacityBoost", 60);
        _panel._Process(0);
        Assert.That(_grid.IsVisibleInTree(), Is.True);
        Assert.That(_grid.GetChildCount(), Is.EqualTo(2));
        Assert.That(Icon(0).LabelBelow, Is.True);
        Assert.That(Icon(0).TooltipText, Does.StartWith("Infection (debuff)"));
        Assert.That(Icon(0).TooltipText, Does.Contain("next stack expires"));
        Assert.That(Caption(0), Is.EqualTo("4s ×2"));
        Assert.That(Icon(1).TooltipText, Does.StartWith("Shield Capacity Boost (buff)"));
        Assert.That(Icon(1).TooltipText, Does.Not.Contain("next stack expires"));
        Assert.That(Caption(1), Is.EqualTo("30s"));
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 120; i++) _panel._Process(0);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);

        var immune = GameplayDefinitions.Current.Conditions.GetById("infectionImmune");
        state.SetCondition(immune, true);
        _panel._Process(0);
        Assert.That(Caption(0), Is.EqualTo("30s"));
        Assert.That(Icon(1).Visible, Is.False);
        state.SetCondition(immune, false);
        state.Expire(300);
        _panel._Process(0);
        Assert.That(Caption(0), Is.EqualTo("1s"));
        Assert.That(Icon(1).Visible, Is.True);
        Assert.That(_grid.GetChildCount(), Is.EqualTo(2));
        _panel.Bind(null);
        Assert.That(_grid.IsVisibleInTree(), Is.False);
        _panel.Bind(_network);
        Assert.That(_grid.IsVisibleInTree(), Is.True);
        _context.GameWorld.LocalParticipant!.AssignShip(null);
        _panel._Process(0);
        Assert.That(_grid.IsVisibleInTree(), Is.False);
    }

    [TestCase(EffectSource.Consumable)]
    [TestCase(EffectSource.Runtime)]
    public void CloudsShowTheNextExpiryAndFadePerSource(EffectSource second)
    {
        var world = _context.GameWorld;
        var data = GameplayDefinitions.Current;
        var ability = data.AbilityDefinitions.GetById("psionic_drain");
        if (second == EffectSource.Runtime) ability = ability with { StackingPolicy = new(StackMode.IndependentStacks) };
        var cloud = (CreateAreaEffect)data.Effects.GetById(ability.EffectId);
        _ship.GlobalPosition = new(100, 0);
        world.CreateArea(cloud, Vector2.Zero, _ship, _abilities.NextIdentity(), 0, data,
            TargetCategories.Self, EffectSource.Runtime, ability);
        world.CreateArea(cloud, new(200, 0), _ship, _abilities.NextIdentity(), 60, data,
            TargetCategories.Self, second, ability);
        _ship.ShipRuntime.Expire(120);
        AreaEffectSimulation.StepTemporary(world, _abilities, 120);
        _panel._Process(0);
        Assert.That(Badge(0), Is.EqualTo("R"));
        if (second == EffectSource.Runtime)
        {
            Assert.That(_grid.GetChildCount(), Is.EqualTo(1));
            Assert.That(Caption(0), Is.EqualTo("Area 3s ×2"));
        }
        else
        {
            Assert.That(_grid.GetChildCount(), Is.EqualTo(2));
            Assert.That(Caption(0), Is.EqualTo("Area 3s"));
            Assert.That(Badge(1), Is.EqualTo("C"));
            Assert.That(Caption(1), Is.EqualTo("Area 4s"));
        }

        _ship.GlobalPosition = new(-50, 0);
        AreaEffectSimulation.StepTemporary(world, _abilities, 120);
        _panel._Process(0);
        if (second == EffectSource.Runtime) Assert.That(Caption(0), Is.EqualTo("Fade 1s ×2"));
        else
        {
            Assert.That(Caption(0), Is.EqualTo("Area 3s"));
            Assert.That(Caption(1), Is.EqualTo("Fade 1s"));
        }
    }

    [Test]
    public void CloudsUseTheLastCoveringDeadlineThenFadeWhileSunExposureCountsSources()
    {
        var world = _context.GameWorld;
        var data = GameplayDefinitions.Current;
        var ability = data.AbilityDefinitions.GetById("psionic_drain");
        var cloud = (CreateAreaEffect)data.Effects.GetById(ability.EffectId);
        var state = _ship.ShipRuntime;
        _ship.GlobalPosition = Vector2.Zero;
        world.CreateArea(cloud, Vector2.Zero, _ship, _abilities.NextIdentity(), 0, data, TargetCategories.Self, ability: ability);
        world.CreateArea(cloud, Vector2.Zero, _ship, _abilities.NextIdentity(), 60, data, TargetCategories.Self, ability: ability);
        world.CreateArea(cloud, new(800, 0), _ship, _abilities.NextIdentity(), 120, data, TargetCategories.Self, ability: ability);
        state.Expire(120);
        AreaEffectSimulation.StepTemporary(world, _abilities, 120);
        _abilities.ApplySourceBehaviour(state, "sunExposure", BehaviourSource.Area(1), 120);
        _abilities.ApplySourceBehaviour(state, "sunExposure", BehaviourSource.Area(2), 120);
        _panel._Process(0);
        Assert.That(Icon(0).TooltipText, Does.StartWith("Energy Storage Malfunction (area debuff)"));
        Assert.That(Caption(0), Is.EqualTo("Area 4s"));
        Assert.That(Caption(1), Is.EqualTo("Area ×2"));
        Assert.That(Icon(1).GetNode<TextureRect>("Icon").Texture, Is.SameAs(IconsTwo.Lorc.SunRadiations.IconTexture));
        _ship.GlobalPosition = new(400, 0);
        AreaEffectSimulation.StepTemporary(world, _abilities, 120);
        _panel._Process(0);
        Assert.That(Caption(0), Is.EqualTo("Fade 1s"));
        state.Expire(180);
        _panel._Process(0);
        Assert.That(Icon(0).TooltipText, Does.StartWith("Sun Exposure"));
        Assert.That(Icon(1).Visible, Is.False);
    }

    [Test]
    public void BlockAndCloakDisplayOnlyWhileActive()
    {
        var state = _ship.ShipRuntime;
        Assert.That(_abilities.Cast("shieldBlock", new(state, state, 0), 0), Is.EqualTo(AbilityActivationResult.Accepted));
        _panel._Process(0);
        Assert.That(Icon(0).TooltipText, Does.StartWith("Shield Block"));
        Assert.That(Caption(0), Is.EqualTo("Active"));
        state.StopShieldBlock();
        _panel._Process(0);
        Assert.That(_grid.IsVisibleInTree(), Is.False);
        var equipment = _ship.EquipmentController;
        var device = ItemFixture.Place(_context.GameWorld.ItemStore, equipment.ItemContainer,
            equipment.FindSlot("hightech_slot_1"), "cloaking_device");
        state.AdvanceResources(19);
        state.StartCloak("cloak", 19, 40, 0, (long)device.Id.Value, device);
        _panel._Process(0);
        Assert.That(Icon(0).TooltipText, Does.StartWith("Cloak"));
        Assert.That(Caption(0), Is.EqualTo("Active"));
        state.Decloak(20);
        _panel._Process(0);
        Assert.That(_grid.IsVisibleInTree(), Is.False);
    }
}
