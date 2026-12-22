using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class PurgePresentationTests
{
    [Test]
    public void OnlyThePsionicRemovalEffectRaisesAPurgeAfterRenamingTheAbility()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ability_definitions.yml")
            {
                var rows = (JArray)document["AbilityDefinitions"]!;
                var original = GameplayTestData.Find(rows, "purge");
                var renamed = (JObject)original.DeepClone();
                renamed["Id"] = "cleanse";
                rows.Add(renamed);
                original["EffectId"] = "removeProductionBuffs";
            }
            if (file == "effect_definitions.yml")
                GameplayTestData.Find((JArray)document["EffectDefinitions"]!, "removeProductionBuffs")["AllowEmpty"] = true;
        });
        using var runtime = new AbilityRuntime(data);
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var cast = new AbilityActivationContext(ship.ShipRuntime, ship.ShipRuntime, 0) { Recipient = ship };
        var pulses = new List<(ShipController Target, long Tick)>();
        runtime.PurgeAccepted += (target, tick) => pulses.Add((target, tick));
        Assert.That(runtime.Cast("cleanse", cast, 1), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("purge", cast, 2), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(pulses, Is.EqualTo(new[] { (ship, 1L) }));
    }

    [Test]
    public void AcceptedPurgesFollowTheCleanAllyAndAlternateSoundsWithoutReplayingOnRejection()
    {
        using var context = new TestSessionContext();
        var network = context.GameSession.NetworkManager;
        var world = context.GameWorld;
        world.EnrollPlayer(1, "test:caster");
        world.EnrollPlayer(2, "test:ally");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var caster = world.Players[1].ControlledShip!;
        var ally = world.Players[2].ControlledShip!;
        var sync = network.SynchronizationCoordinator!;
        sync.Activate();
        var effects = context.SceneWorld.GetNode<PurgePresentation>("Purge");
        var sparkle = effects.GetNode<Sprite2D>("Sparkle0");
        Assert.That(sparkle.Texture.ResourcePath, Is.EqualTo("res://assets/vfx/sparkle/blue_sparkle.png"));
        Assert.That(sparkle.Hframes, Is.EqualTo(23));

        var listener = PositionalSoundPool.ListenerPosition(effects.GetViewport());
        ally.ShipPresentation.Present(listener + new Vector2(100, 0), 0);
        var cast = new AbilityActivationContext(caster.ShipRuntime, ally.ShipRuntime, 100 * 100)
            { Origin = caster, Recipient = ally };
        var runtime = network.AbilityRuntime;
        var tick = sync.CompletedTick + 1;
        const string folder = "res://assets/audio/sound_effects/runtimes/casting_common/";
        for (var i = 0; i < 3; i++)
        {
            var voice = effects.GetNode<AudioStreamPlayer2D>("PurgeVoice" + i);
            Assert.That(runtime.Cast("purge", cast, tick, 3000), Is.EqualTo(AbilityActivationResult.Accepted));
            effects.Advance(tick, tick, caster.ShipRuntime);
            Assert.That(sparkle.Visible, Is.True);
            Assert.That(sparkle.GlobalPosition, Is.EqualTo(ally.DisplayedPosition));
            Assert.That(sparkle.Frame, Is.Zero);
            Assert.That(voice.Playing, Is.True);
            Assert.That(voice.GlobalPosition, Is.EqualTo(ally.DisplayedPosition));
            Assert.That(voice.Stream.ResourcePath, Is.EqualTo(folder + (i % 2 == 0
                ? "weapon_energy_beam_005.wav" : "weapon_energy_beam_006.wav")));

            Assert.That(runtime.Cast("purge", cast, tick + 1, 3000), Is.EqualTo(AbilityActivationResult.OnCooldown));
            ally.ShipPresentation.Present(ally.DisplayedPosition + new Vector2(15, 20), 1);
            effects.Advance(tick + 3, tick + 3, caster.ShipRuntime);
            Assert.That(sparkle.GlobalPosition, Is.EqualTo(ally.DisplayedPosition));
            Assert.That(sparkle.Frame, Is.EqualTo(1));
            Assert.That(effects.GetNode<AudioStreamPlayer2D>("PurgeVoice" + (i + 1)).Stream, Is.Null);
            if (i == 2) network.ClearShotPresentation(sync.Session, tick + 3);
            else effects.Advance(tick + 46, tick + 46, caster.ShipRuntime);
            Assert.That(sparkle.Visible, Is.False);
            tick += 180;
        }
        Assert.That(effects.GetNode<AudioStreamPlayer2D>("PurgeVoice2").Stream, Is.Null);
    }
}
