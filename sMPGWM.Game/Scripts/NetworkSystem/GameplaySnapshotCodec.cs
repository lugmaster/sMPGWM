using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class GameplaySnapshotCodec
{
    internal const int FieldCount = 23;
    internal const int StatCount = 17;
    internal const int BehaviourFields = 12;
    internal const int CasterField = 10;
    internal const int CooldownFields = 3;

    // Keep each optional catalogue index above its compact flags. Zero means no definition.
    private const int AbilityShift = 4;  // sourceId (3), suppressed (1)
    private const int EffectShift = 4;   // target categories

    internal static void WriteStats(ResolvedShipStats s, Span<double> values)
    {
        values[0] = s.Speed; values[1] = s.AfterBurnerSpeed; values[2] = s.RotationSpeed;
        values[3] = s.Acceleration; values[4] = s.AfterBurnerAcceleration; values[5] = s.Mass;
        values[6] = s.Armor; values[7] = s.ShieldCapacity; values[8] = s.ShieldRegenerationPerSecond;
        values[9] = s.DownTime; values[10] = s.EnergyProduction; values[11] = s.EnergyConsumption;
        values[12] = s.EnergyStorage; values[13] = s.AfterBurnerEnergyConsumption; values[14] = s.HealthCapacity;
        values[15] = s.EnergyPerShieldPoint; values[16] = s.ShieldRecoveryPerSecond;
    }

    internal static int SystemFlags(InstalledShipConfiguration s) =>
        (s.HasEngine ? 1 : 0) | (s.HasHull ? 2 : 0) | (s.HasShieldGenerator ? 4 : 0) |
        (s.HasReactor ? 8 : 0) | (s.HasBattery ? 16 : 0);

    internal static void WriteBehaviour(Godot.Collections.Array row, in BehaviourInstance active,
        GameplayCatalogues data, Func<string, int>? entityIndex)
    {
        var ability = active.Ability == null ? 0 : data.AbilityDefinitions.GetIndexById(active.Ability.Id) + 1;
        row[0] = data.Behaviours.GetIndexById(active.DefinitionId);
        row[1] = active.RuntimeId;
        row[2] = active.Deadline;
        row[3] = (int)active.Source.Kind;
        row[4] = active.Source.Index;
        row[5] = active.Faction;
        row[6] = active.NextTick;
        row[7] = active.EarnedTicks;
        row[8] = ((long)ability << AbilityShift) | ((long)active.SourceId << 1) | (active.Suppressed ? 1L : 0L);
        row[9] = active.FadeDeadline;
        row[CasterField] = active.CasterId == null ? 0 : entityIndex?.Invoke(active.CasterId) ?? 0;
        row[11] = ((long)active.EffectIndex << EffectShift) | (byte)active.AffectedTargets;
    }

    internal static void WriteCooldown(Godot.Collections.Array row, AbilityCooldownState cooldown, GameplayCatalogues data)
    {
        row[0] = data.AbilityDefinitions.GetIndexById(cooldown.AbilityId);
        row[1] = cooldown.Deadline;
        row[2] = cooldown.Owner;
    }

    internal static Godot.Collections.Array Encode(string entity, ShipGameplaySyncState state, GameplayCatalogues? data = null, Func<string, int>? entityIndex = null)
    {
        data ??= GameplayDefinitions.Current;
        using var behaviours = new Godot.Collections.Array();
        foreach (var active in state.Behaviours)
        {
            using var row = new Godot.Collections.Array();
            row.Resize(BehaviourFields);
            WriteBehaviour(row, active, data, entityIndex);
            behaviours.Add(row);
        }
        using var conditions = new Godot.Collections.Array();
        foreach (var condition in state.Conditions) conditions.Add(data.Conditions.GetIndexById(condition));
        using var cooldowns = new Godot.Collections.Array();
        foreach (var cooldown in state.Cooldowns)
        {
            using var row = new Godot.Collections.Array();
            row.Resize(CooldownFields);
            WriteCooldown(row, cooldown, data);
            cooldowns.Add(row);
        }
        var s = state.ResolvedShipStats;
        var values = new double[StatCount];
        WriteStats(s, values);
        var systems = SystemFlags(state.InstalledShipConfiguration);
        using var hightech = new Godot.Collections.Array();
        WriteHightech(hightech, state.Hightech, data);
        using var contactValue = EncodeShieldContact(state.LatestShieldContact);
        return new() { entity, state.Revision, state.Current, behaviours,
            state.FactionId, conditions, values, systems, state.EnergyCurrent, state.ConfigurationRevision,
            state.AuthoritativeTick, state.ShieldDowntimeDeadline, ResourceFlags(state), (int)state.AttackPermissions, state.WeaponReactivationTick,
            checked((long)state.InstalledShipConfiguration.BatteryIdentity), state.HealthCurrent, cooldowns, state.ToolEnergyConsumption,
            hightech, state.LastHitRevision, contactValue, state.ShieldRecoveryRestored ?? -1d };
    }

    // Zero for idle rows, otherwise [contact revision, local x, local y].
    private static Variant EncodeShieldContact(ShieldContact contact)
    {
        if (contact.Revision == 0) return 0;
        using var row = new Godot.Collections.Array();
        WriteShieldContact(row, contact);
        return row;
    }

    internal static void WriteShieldContact(Godot.Collections.Array row, ShieldContact contact)
    {
        if (row.Count == 0) row.Resize(3);
        row[0] = contact.Revision;
        row[1] = contact.LocalPoint.X;
        row[2] = contact.LocalPoint.Y;
    }

    internal static bool TryReadShieldContact(Variant value, long confirmedRevision, out ShieldContact contact)
    {
        contact = default;
        if (value.VariantType == Variant.Type.Int) return value.AsInt64() == 0;
        if (value.VariantType != Variant.Type.Array) return false;
        using var row = value.AsGodotArray();
        if (row.Count != 3 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.Float ||
            row[2].VariantType != Variant.Type.Float || row[0].AsInt64() <= 0) return false;
        contact = new(row[0].AsInt64(), new(row[1].AsSingle(), row[2].AsSingle()));
        return contact.IsValidFor(confirmedRevision);
    }

    internal static int ResourceFlags(ShipGameplaySyncState state) =>
        (state.EnergyDepleted ? 1 : 0) | (state.ShieldProtectionAvailable ? 2 : 0) | (state.AfterburnerActive ? 4 : 0);

    internal static bool TryReadSystems(Godot.Collections.Array row, int offset,
        out bool depleted, out bool protection, out bool afterburner, out TargetCategories permissions, out long reactivation)
    {
        depleted = protection = afterburner = false;
        permissions = TargetCategories.None;
        reactivation = 0;
        if (row[offset].VariantType != Variant.Type.Int || row[offset + 1].VariantType != Variant.Type.Int ||
            row[offset + 2].VariantType != Variant.Type.Int) return false;
        var flags = row[offset].AsInt64();
        var mask = row[offset + 1].AsInt64();
        reactivation = row[offset + 2].AsInt64();
        if (flags is < 0 or > 7 || (mask & ~(long)(TargetCategories.Allied | TargetCategories.Neutral)) != 0 ||
            reactivation is < 0 or > SnapshotEnvelope.MaxTick) return false;
        depleted = (flags & 1) != 0;
        protection = (flags & 2) != 0;
        afterburner = (flags & 4) != 0;
        permissions = (TargetCategories)mask;
        return true;
    }

    // Empty on idle ships. Zero in the block slot means no active effect.
    internal static void WriteHightech(Godot.Collections.Array row, HightechState value, GameplayCatalogues data)
    {
        if (value == default)
        {
            if (row.Count != 0) row.Clear();
            return;
        }
        if (row.Count == 0) row.Resize(4);
        row[0] = value.CloakStartTick;
        row[1] = value.CloakEnergyConsumption;
        row[2] = value.Block == null ? 0 : data.Effects.GetIndexById(value.Block.Id) + 1;
        row[3] = (value.MiningActive ? 1 : 0) | (value.RepairActive ? 2 : 0);
    }

    internal static bool TryReadHightech(Variant value, GameplayCatalogues data, out HightechState state)
    {
        state = default;
        if (value.VariantType != Variant.Type.Array) return false;
        using var row = value.AsGodotArray();
        if (row.Count == 0) return true;
        if (row.Count != 4 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.Float ||
            row[2].VariantType != Variant.Type.Int || row[3].VariantType != Variant.Type.Int) return false;
        var index = row[2].AsInt64();
        var flags = row[3].AsInt64();
        if (flags is < 0 or > 3 || index < 0 || index > data.Effects.All.Count) return false;
        var block = index == 0 ? null : data.Effects.All[(int)index - 1] as ShieldBlockEffect;
        if (index != 0 && block == null) return false;
        state = new(row[0].AsInt64(), row[1].AsDouble(), block)
            { MiningActive = (flags & 1) != 0, RepairActive = (flags & 2) != 0 };
        return true;
    }

    internal static bool TryDecode(Godot.Collections.Array rows, GameplayCatalogues definitions, out GameplaySnapshotEntry[] entries, Func<int, string?>? resolve = null)
    {
        entries = Array.Empty<GameplaySnapshotEntry>();
        if (rows.Count > WorldTopology.MaxEntities) return false;
        var decoded = new GameplaySnapshotEntry[rows.Count];
        var entities = new HashSet<string>(StringComparer.Ordinal);
        var instances = new HashSet<long>();
        var buffer = new GameplaySnapshotBuffer();
        for (var i = 0; i < rows.Count; i++)
        {
            using var rowValue = rows[i];
            if (rowValue.VariantType != Variant.Type.Array) return false;
            using var row = rowValue.AsGodotArray();
            if (!TryDecodeRow(row, definitions, buffer, resolve) || !entities.Add(buffer.Entity)) return false;
            for (var j = 0; j < buffer.Behaviours.Count; j++)
                if (!instances.Add(buffer.Behaviours[j].RuntimeId)) return false;
            decoded[i] = buffer.ToEntry();
        }
        entries = decoded;
        return true;
    }

    internal static bool TryDecodeRow(Godot.Collections.Array row, GameplayCatalogues definitions, GameplaySnapshotBuffer decoded, Func<int, string?>? resolve = null)
    {
        if (row.Count != FieldCount) return false;
        using var entityValue = row[0];
        using var behavioursValue = row[3];
        using var conditionsValue = row[5];
        using var statsValue = row[6];
        if (entityValue.VariantType != Variant.Type.String || row[1].VariantType != Variant.Type.Int ||
            row[2].VariantType != Variant.Type.Float ||
            behavioursValue.VariantType != Variant.Type.Array || row[4].VariantType != Variant.Type.Int ||
            conditionsValue.VariantType != Variant.Type.Array || statsValue.VariantType != Variant.Type.PackedFloat64Array ||
            row[7].VariantType != Variant.Type.Int || row[8].VariantType != Variant.Type.Float ||
            row[9].VariantType != Variant.Type.Int || row[10].VariantType != Variant.Type.Int ||
            row[11].VariantType != Variant.Type.Int || row[15].VariantType != Variant.Type.Int ||
            row[16].VariantType != Variant.Type.Float || row[17].VariantType != Variant.Type.Array ||
            row[18].VariantType != Variant.Type.Float || row[20].VariantType != Variant.Type.Int ||
            row[22].VariantType != Variant.Type.Float) return false;
        var entity = entityValue.AsString();
        var revision = row[1].AsInt64();
        var current = row[2].AsDouble();
        var faction = row[4].AsInt64();
        var statsValues = statsValue.AsFloat64Array();
        var systems = row[7].AsInt64();
        if (statsValues.Length != StatCount || systems < 0 || systems > 31) return false;
        for (var j = 0; j < statsValues.Length; j++)
            if (!double.IsFinite(statsValues[j]) || statsValues[j] < 0) return false;
        var stats = new ResolvedShipStats((float)statsValues[0], (float)statsValues[1], (float)statsValues[2],
            (float)statsValues[3], (float)statsValues[4], statsValues[5], statsValues[6], statsValues[7],
            statsValues[8], statsValues[16], statsValues[9], statsValues[10], statsValues[11], statsValues[12])
            { AfterBurnerEnergyConsumption = statsValues[13], HealthCapacity = statsValues[14], EnergyPerShieldPoint = statsValues[15] };
        var energy = row[8].AsDouble();
        var configurationRevision = row[9].AsInt64();
        var tick = row[10].AsInt64();
        var shieldDeadline = row[11].AsInt64();
        if (!TryReadSystems(row, 12, out var depleted, out var protection, out var afterburnerActive,
                out var permissions, out var reactivation)) return false;
        var batteryIdentity = row[15].AsInt64();
        if (batteryIdentity < 0) return false;
        var configuration = new InstalledShipConfiguration((systems & 1) != 0, (systems & 2) != 0, (systems & 4) != 0,
            (systems & 8) != 0, (systems & 16) != 0, (ulong)batteryIdentity);
        if (!configuration.IsValid) return false;
        var healthCurrent = row[16].AsDouble();
        if (faction < 0 || faction > int.MaxValue) return false;
        using var conditionRows = conditionsValue.AsGodotArray();
        if (conditionRows.Count > ShipRuntime.MaxConditions) return false;
        var conditions = decoded.Conditions;
        conditions.Clear();
        for (var j = 0; j < conditionRows.Count; j++)
        {
            using var conditionValue = conditionRows[j];
            if (conditionValue.VariantType != Variant.Type.Int) return false;
            var index = conditionValue.AsInt64();
            if (index < 0 || index >= definitions.Conditions.All.Count) return false;
            var id = definitions.Conditions.All[(int)index].Id;
            if (conditions.Contains(id)) return false;
            conditions.Add(id);
        }
        if (!Guid.TryParseExact(entity, "N", out _)) return false;
        using var values = behavioursValue.AsGodotArray();
        if (values.Count > ShipRuntime.MaxBehaviours) return false;
        var behaviours = decoded.Behaviours;
        behaviours.Clear();
        for (var j = 0; j < values.Count; j++)
        {
            using var behaviourValue = values[j];
            if (behaviourValue.VariantType != Variant.Type.Array) return false;
            using var value = behaviourValue.AsGodotArray();
            if (value.Count != BehaviourFields) return false;
            for (var field = 0; field < BehaviourFields; field++)
                if (value[field].VariantType != Variant.Type.Int) return false;
            var defIndex = value[0].AsInt64();
            var kind = value[3].AsInt64();
            var flags = value[8].AsInt64();
            var ability = flags >> AbilityShift;
            var sourceId = (EffectSource)((flags >> 1) & 7);
            var effectFlags = value[11].AsInt64();
            var effect = effectFlags >> EffectShift;
            if (defIndex < 0 || defIndex >= definitions.Behaviours.All.Count ||
                kind < 0 || kind > (long)BehaviourSourceKind.Cloud || sourceId > EffectSource.Weapon ||
                ability < 0 || ability > definitions.AbilityDefinitions.All.Count ||
                effect < 0 || effect > definitions.Effects.All.Count ||
                value[CasterField].AsInt64() is < 0 or > int.MaxValue ||
                value[5].AsInt64() is < 0 or > int.MaxValue || value[7].AsInt64() is < 0 or > int.MaxValue) return false;
            var id = definitions.Behaviours.All[(int)defIndex].Id;
            var instance = value[1].AsInt64(); var deadline = value[2].AsInt64();
            var source = new BehaviourSource((BehaviourSourceKind)kind, value[4].AsInt64());
            var casterIndex = value[CasterField].AsInt32();
            var caster = casterIndex == 0 ? null : resolve?.Invoke(casterIndex);
            if (casterIndex != 0 && caster == null) return false;
            var decodedBehaviour = new BehaviourInstance(id, instance, deadline)
            {
                Source = source, CasterId = caster, AffectedTargets = (TargetCategories)(effectFlags & (long)TargetCategories.All),
                Faction = value[5].AsInt32(), NextTick = value[6].AsInt64(),
                EarnedTicks = value[7].AsInt32(), FadeDeadline = value[9].AsInt64(),
                Ability = ability == 0 ? null : definitions.AbilityDefinitions.All[(int)ability - 1],
                SourceId = sourceId, EffectIndex = (int)effect, Suppressed = (flags & 1) != 0
            };
            if (!decodedBehaviour.ValidFor(definitions, tick, behaviours, behaviours.Count)) return false;
            behaviours.Add(decodedBehaviour);
        }
        decoded.Entity = entity; decoded.Revision = revision; decoded.Current = current;
        decoded.FactionId = (int)faction; decoded.ResolvedShipStats = stats; decoded.EnergyCurrent = energy;
        decoded.EnergyDepleted = depleted; decoded.ShieldProtectionAvailable = protection;
        var restored = row[22].AsDouble();
        decoded.ShieldRecoveryRestored = restored == -1 ? null : restored;
        decoded.ShieldDowntimeDeadline = shieldDeadline; decoded.AuthoritativeTick = tick;
        decoded.ConfigurationRevision = configurationRevision; decoded.AfterburnerActive = afterburnerActive;
        decoded.InstalledShipConfiguration = configuration; decoded.HealthCurrent = healthCurrent;
        decoded.ToolEnergyConsumption = row[18].AsDouble();
        using var hightechValue = row[19];
        if (!TryReadHightech(hightechValue, definitions, out var hightech)) return false;
        decoded.Hightech = hightech;
        decoded.LastHitRevision = row[20].AsInt64();
        using var contactValue = row[21];
        if (!TryReadShieldContact(contactValue, decoded.Revision, out decoded.LatestShieldContact)) return false;
        decoded.WeaponReactivationTick = reactivation;
        decoded.AttackPermissions = permissions;
        using var cooldownRows = row[17].AsGodotArray();
        if (cooldownRows.Count > ShipRuntime.MaxAbilityCooldowns) return false;
        decoded.Cooldowns.Clear();
        for (var i = 0; i < cooldownRows.Count; i++)
        {
            using var cooldownValue = cooldownRows[i];
            if (cooldownValue.VariantType != Variant.Type.Array) return false;
            using var cooldown = cooldownValue.AsGodotArray();
            if (cooldown.Count != CooldownFields || cooldown[0].VariantType != Variant.Type.Int || cooldown[2].VariantType != Variant.Type.Int ||
                cooldown[1].VariantType != Variant.Type.Int) return false;
            var abilityIndex = cooldown[0].AsInt64();
            if (abilityIndex < 0 || abilityIndex >= definitions.AbilityDefinitions.All.Count) return false;
            var ability = definitions.AbilityDefinitions.All[(int)abilityIndex].Id;
            var owner = cooldown[2].AsInt64();
            var deadline = cooldown[1].AsInt64();
            if (!new AbilityCooldownState(ability, deadline, owner).ValidFor(definitions, tick)) return false;
            for (var j = 0; j < decoded.Cooldowns.Count; j++)
                if (decoded.Cooldowns[j].AbilityId == ability && decoded.Cooldowns[j].Owner == owner) return false;
            decoded.Cooldowns.Add(new(ability, deadline, owner));
        }
        try { ShipRuntime.ValidateSyncShape(decoded, definitions.AbilityDefinitions); }
        catch (ArgumentException) { return false; }
        return true;
    }
}
