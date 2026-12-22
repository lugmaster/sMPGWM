using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AbilitySnapshotTests
{
    [Test]
    public void LowerCapAliasCannotLeaveAnUnreplicableStackGroup()
    {
        var data = GameplayTestData.Load(variants: true, edit: (file, document) =>
        {
            if (file != "ability_definitions.yml") return;
            var rows = (JArray)document["AbilityDefinitions"]!;
            GameplayTestData.Find(rows, "shieldCapacityBoost").Remove("StackingPolicy");
            GameplayTestData.Find(rows, "shieldAlias")["StackingPolicy"] =
                new JObject { ["Mode"] = "IndependentStacks", ["MaxStacks"] = 1 };
        });
        using var runtime = new AbilityRuntime(data);
        using var ship = ShipRuntimeFixture.WithShield(100, 40);
        var self = new AbilityActivationContext(ship, ship, 0);
        Assert.That(runtime.Cast("shieldCapacityBoost", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        Assert.That(runtime.Cast("shieldCapacityBoost", self, 0), Is.EqualTo(AbilityActivationResult.Accepted));
        var first = ship.ActiveBehaviours[0];
        Assert.That(runtime.Cast("shieldAlias", self, 0), Is.EqualTo(AbilityActivationResult.BehaviourLimit));
        Assert.That(ship.ActiveBehaviours[0], Is.EqualTo(first));
        using var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), ship.CaptureForSync(), data);
        using var baseline = new Godot.Collections.Array { row };
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out var decoded), Is.True);
        Assert.That(decoded[0].Behaviours, Is.EqualTo(ship.ActiveBehaviours));
    }

    [Test]
    public void FullGameplaySnapshotUsesTheSameShipLimitAsWorldTopology()
    {
        var data = GameplayTestData.Load();
        using var ship = ShipRuntimeFixture.WithCombatSystems();
        using var rows = new Godot.Collections.Array();
        for (var i = 0; i <= WorldTopology.MaxEntities; i++)
        {
            if (i == WorldTopology.MaxEntities)
                Assert.That(GameplaySnapshotCodec.TryDecode(rows, data, out _), Is.True);
            using var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), ship.CaptureForSync(), data);
            rows.Add(row);
        }
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, data, out _), Is.False);
    }

    [Test]
    public void MultipleBehavioursRoundTripAndMalformedSnapshotsAreRejected()
    {
        var data = GameplayTestData.Load(variants: true);
        using var runtime = new AbilityRuntime(data);
        var host = ShipRuntimeFixture.WithShield(100, 40);
        var context = new AbilityActivationContext(host, host, 0);
        runtime.Cast("shieldCapacityBoost", context, 0);
        runtime.Cast("shieldVariant", context, 0);
        var entity = Guid.NewGuid().ToString("N");
        var baseline = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data) };
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out var entries), Is.True);
        var late = ShipRuntimeFixture.WithShield(100, 40);
        var entry = entries[0];
        Assert.That(late.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.True);
        Assert.That(late.ActiveBehaviours, Is.EqualTo(host.ActiveBehaviours));
        Assert.That(late.Shield.Capacity, Is.EqualTo(175));
        Assert.That(late.Shield.Current, Is.EqualTo(40));
        Assert.That(late.ActiveBehaviours[1].Deadline, Is.EqualTo(600));
        host.Expire(600);
        var update = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data) };
        Assert.That(GameplaySnapshotCodec.TryDecode(update, data, out var updated), Is.True);
        Assert.That(late.Confirm(updated[0].Revision, updated[0].Current, updated[0].Behaviours, updated[0].FactionId, updated[0].Conditions, updated[0].Stats, updated[0].EnergyCurrent, updated[0].EnergyDepleted, updated[0].ShieldProtectionAvailable, updated[0].ShieldDowntimeDeadline, updated[0].AuthoritativeTick, updated[0].ConfigurationRevision, updated[0].AfterburnerActive, 0, updated[0].InstalledShipConfiguration), Is.True);
        Assert.That(late.Confirm(entry.Revision, entry.Current, entry.Behaviours, entry.FactionId, entry.Conditions, entry.Stats, entry.EnergyCurrent, entry.EnergyDepleted, entry.ShieldProtectionAvailable, entry.ShieldDowntimeDeadline, entry.AuthoritativeTick, entry.ConfigurationRevision, entry.AfterburnerActive, 0, entry.InstalledShipConfiguration), Is.False);
        Assert.That(late.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(late.Shield.Capacity, Is.EqualTo(150));

        var invalid = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data), GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data) };
        Assert.That(GameplaySnapshotCodec.TryDecode(invalid, data, out var rejected), Is.False);
        Assert.That(rejected, Is.Empty);
        foreach (var mode in new[] { "unknown", "duplicateDefinition", "duplicateInstance", "negativeDeadline", "nan", "tooMany" })
        {
            var row = GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data);
            var behaviours = row[3].AsGodotArray();
            if (mode == "unknown") behaviours[0].AsGodotArray()[0] = data.Behaviours.All.Count;
            else if (mode is "duplicateDefinition" or "duplicateInstance")
            {
                using var duplicate = behaviours[0].AsGodotArray().Duplicate();
                if (mode == "duplicateDefinition") duplicate[1] = 999L;
                else
                {
                    duplicate[0] = data.Behaviours.GetIndexById("shieldVariant");
                    duplicate[2] = host.AuthoritativeTick + 600;
                }
                behaviours.Add(duplicate);
            }
            else if (mode == "negativeDeadline") behaviours[0].AsGodotArray()[2] = -1L;
            else if (mode == "nan") row[2] = double.NaN;
            else for (var i = 0; i <= ShipRuntime.MaxBehaviours; i++) behaviours.Add(new Godot.Collections.Array());
            Assert.That(GameplaySnapshotCodec.TryDecode(new() { row }, data, out rejected), Is.False, mode);
            Assert.That(rejected, Is.Empty);
        }
        var tenShips = new Godot.Collections.Array();
        for (var i = 0; i < 10; i++)
        {
            var state = ShipRuntimeFixture.WithShield(100, 40);
            runtime.Cast("shieldCapacityBoost", new(state, state, 0), 0);
            runtime.Cast("shieldVariant", new(state, state, 0), 0);
            tenShips.Add(GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), state.CaptureForSync(), data));
        }
        Assert.That(GameplaySnapshotCodec.TryDecode(tenShips, data, out entries), Is.True);
        Assert.That(entries.Length, Is.EqualTo(10));
        var bytes = GD.VarToBytes(tenShips).Length;
        // Per ship include held-tool demand, shield energy cost and cumulative recovery.
        Assert.That(bytes, Is.LessThan(4096 + 10 * (12 + 8 + 12) + 20 * 64));
    }

    [Test]
    public void InfectionStacksPreserveEachSourceAndTheirCombinedCapAcrossSuppression()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var target = ShipRuntimeFixture.WithCombatSystems();
        var ability = data.AbilityDefinitions.GetById("infection");
        var effect = data.Effects.GetById(ability.EffectId);
        var effectIndex = data.Effects.GetIndexById(effect.Id) + 1;
        EffectSource[] sources = [EffectSource.Runtime, EffectSource.Equipment, EffectSource.Consumable, EffectSource.Weapon];
        for (var i = 0; i < sources.Length * 2; i++)
            Assert.That(runtime.Execute(target, effect, 0, runtime.NextIdentity(), null, 2,
                sourceId: sources[i % sources.Length], ability: ability), Is.EqualTo(AbilityActivationResult.Accepted));
        var entity = Guid.NewGuid().ToString("N");
        foreach (var suppressed in new[] { false, true, false })
        {
            target.SetCondition(data.Conditions.GetById("infectionImmune"), suppressed);
            using var row = GameplaySnapshotCodec.Encode(entity, target.CaptureForSync(), data);
            using var baseline = new Godot.Collections.Array { row };
            Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out var decoded), Is.True);
            Assert.That(decoded[0].Stats.Speed, Is.EqualTo(suppressed ? 100 : 75));
            Assert.That(decoded[0].Stats.AfterBurnerSpeed, Is.EqualTo(suppressed ? 150 : 112.5));
            Assert.That(decoded[0].Stats.EnergyProduction, Is.EqualTo(suppressed ? 20 : 15).Within(1e-8));
            var stacks = decoded[0].Behaviours;
            Assert.That(stacks, Is.EqualTo(target.ActiveBehaviours));
            Assert.That(stacks, Has.Length.EqualTo(sources.Length * 2));
            for (var i = 0; i < stacks.Length; i++)
            {
                Assert.That(stacks[i].SourceId, Is.EqualTo(sources[i % sources.Length]));
                Assert.That(stacks[i].Ability, Is.SameAs(ability));
                Assert.That(stacks[i].EffectIndex, Is.EqualTo(effectIndex));
                Assert.That(stacks[i].Suppressed, Is.EqualTo(suppressed));
            }
        }
    }

    [Test]
    public void SeparateDisruptionTimersRequireDistinctSources()
    {
        var data = GameplayTestData.Load();
        using var target = ShipRuntimeFixture.WithCombatSystems();
        Assert.That(data.AbilityDefinitions.TryGetBehaviour("disrupted", out var disrupted), Is.True);
        var ability = data.AbilityDefinitions.GetById("disrupted");
        Assert.That(target.ApplyBehaviour(disrupted, 0, 1, out _, sourceId: EffectSource.Consumable, ability: ability), Is.True);
        target.Expire(20);
        Assert.That(target.ApplyBehaviour(disrupted, 20, 2, out _, sourceId: EffectSource.Runtime, ability: ability), Is.True);
        using var row = GameplaySnapshotCodec.Encode(Guid.NewGuid().ToString("N"), target.CaptureForSync(), data);
        using var baseline = new Godot.Collections.Array { row };
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out var decoded), Is.True);
        Assert.That(decoded[0].Behaviours, Has.Length.EqualTo(2));
        Assert.That(decoded[0].Behaviours, Is.EqualTo(target.ActiveBehaviours));
        using var stacks = row[3].AsGodotArray();
        using var first = stacks[0].AsGodotArray();
        using var second = stacks[1].AsGodotArray();
        second[8] = first[8];
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
    }

    [Test]
    public void IndependentInfectionsPreserveProgressAndRejectExtraStacksOrFutureEarnings()
    {
        var data = GameplayTestData.Load();
        using var runtime = new AbilityRuntime(data);
        using var target = ShipRuntimeFixture.WithCombatSystems();
        using var caster = ShipRuntimeFixture.WithCombatSystems();
        target.SetFaction(1);
        caster.SetFaction(2);
        for (var i = 0; i < 5; i++)
        {
            target.Expire(15 * i);
            Assert.That(runtime.Cast("infection", new(caster, target, 0), 15 * i), Is.EqualTo(AbilityActivationResult.Accepted));
        }
        target.Expire(120);
        var entity = Guid.NewGuid().ToString("N");
        using var row = GameplaySnapshotCodec.Encode(entity, target.CaptureForSync(), data);
        using var baseline = new Godot.Collections.Array { row };
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out var decoded), Is.True);
        Assert.That(decoded[0].Behaviours, Is.EqualTo(target.ActiveBehaviours));
        Assert.That(decoded[0].Stats.HealthCapacity, Is.EqualTo(88).Within(1e-8));
        using var stacks = row[3].AsGodotArray();
        using var first = stacks[0].AsGodotArray();
        var flags = first[8].AsInt64();
        var effect = first[11].AsInt64();
        var source = first[3].AsInt64();
        first[8] = true;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[8] = flags | (7 << 1);
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[8] = (data.AbilityDefinitions.All.Count + 1) << 4;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[8] = long.MaxValue;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[8] = flags;
        first[11] = (data.Effects.All.Count + 1) << 4;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[11] = effect;
        first[3] = 1L << 32;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[3] = source;
        first[10] = int.MaxValue;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[10] = 0;
        first[7] = 3;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[7] = 2;
        first[6] = 179;
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
        first[6] = 180;
        using var sixth = first.Duplicate();
        sixth[1] = 6;
        stacks.Add(sixth);
        Assert.That(GameplaySnapshotCodec.TryDecode(baseline, data, out _), Is.False);
    }

    [Test]
    public void SourceBoundBehavioursRoundTripAndRejectInvalidSourceRows()
    {
        var data = GameplayTestData.Load();
        using var abilities = new AbilityRuntime(data);
        using var host = ShipRuntimeFixture.WithCombatSystems();
        abilities.ApplySourceBehaviour(host, "sunExposure", BehaviourSource.Area(1), 0);
        abilities.ApplySourceBehaviour(host, "sunExposure", BehaviourSource.Area(2), 0);
        var entity = Guid.NewGuid().ToString("N");
        using var encoded = new Godot.Collections.Array { GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data) };
        Assert.That(GameplaySnapshotCodec.TryDecode(encoded, data, out var entries), Is.True);
        Assert.That(entries[0].Behaviours, Is.EqualTo(host.ActiveBehaviours));
        foreach (var mode in new[] { "sameSource", "zeroSource", "negativeSource", "unknownKind", "timedSource", "psionicSun", "sourceOnTimedDefinition" })
        {
            using var row = GameplaySnapshotCodec.Encode(entity, host.CaptureForSync(), data);
            using var behaviours = row[3].AsGodotArray();
            using var second = behaviours[1].AsGodotArray();
            if (mode == "sameSource") second[4] = 1;
            else if (mode == "zeroSource") second[4] = 0;
            else if (mode == "negativeSource") second[4] = -1;
            else if (mode == "unknownKind") second[3] = int.MaxValue;
            else if (mode == "timedSource") second[2] = 100;
            else if (mode == "psionicSun") second[8] = second[8].AsInt64() | ((int)EffectSource.Runtime << 1);
            else second[0] = data.Behaviours.GetIndexById("shieldCapacityBoost");
            using var invalid = new Godot.Collections.Array { row };
            Assert.That(GameplaySnapshotCodec.TryDecode(invalid, data, out _), Is.False, mode);
        }
    }
}
