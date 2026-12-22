using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

// Reliable positional rows: entity, configuration epoch, effects epoch, configuration, effects, resources.
internal sealed class GameplayDeltaState : IDisposable
{
    internal static readonly int[] ConfigurationFields = [4, 6, 7, 15];
    internal static readonly int[] EffectFields = [3, 5, 17];
    internal static readonly int[] ResourceFields = [1, 2, 8, 9, 10, 11, 12, 13, 14, 16, 18, 19, 20, 21, 22];
    private readonly BehaviourInstance[] _behaviours = new BehaviourInstance[ShipRuntime.MaxBehaviours];
    private readonly string?[] _conditions = new string?[ShipRuntime.MaxConditions];
    private readonly AbilityCooldownState[] _cooldowns = new AbilityCooldownState[ShipRuntime.MaxAbilityCooldowns];
    private int _behaviourCount = -1, _conditionCount = -1, _cooldownCount = -1;
    private ResolvedShipStats _stats;
    private InstalledShipConfiguration _installed;
    private int _faction;
    private long _revision, _configurationEpoch, _effectEpoch;
    private readonly Array _row = new(), _configuration = new(), _effects = new(), _resources = new(), _empty = new();
    private readonly Array _activeBehaviours = new(), _activeConditions = new();
    private readonly Array[] _behaviourRows = new Array[ShipRuntime.MaxBehaviours];
    private readonly Array _activeCooldowns = new(), _hightech = new(), _shieldContact = new();
    private readonly Array[] _cooldownRows = new Array[ShipRuntime.MaxAbilityCooldowns];
    private readonly Variant _configurationVariant, _effectsVariant, _resourcesVariant, _emptyVariant, _shieldContactVariant;
    private readonly double[] _statValues = new double[GameplaySnapshotCodec.StatCount];
    internal Variant RowVariant { get; }

    private readonly Func<string, int>? _entityIndex;
    internal long PublishedRevision => _revision;

    internal void Invalidate()
    {
        _revision = 0;
        _behaviourCount = -1;
    }

    public GameplayDeltaState(Func<string, int>? entityIndex = null)
    {
        _entityIndex = entityIndex;
        RowVariant = _row;
        _configurationVariant = _configuration;
        _effectsVariant = _effects;
        _resourcesVariant = _resources;
        _shieldContactVariant = _shieldContact;
        _emptyVariant = _empty;
        _row.Resize(6);
        _configuration.Resize(ConfigurationFields.Length);
        _effects.Resize(EffectFields.Length);
        _resources.Resize(ResourceFields.Length);
        _resources[11] = _hightech;
        for (var i = 0; i < _behaviourRows.Length; i++)
        {
            _behaviourRows[i] = new();
            _behaviourRows[i].Resize(GameplaySnapshotCodec.BehaviourFields);
        }
        _effects[0] = _activeBehaviours;
        _effects[1] = _activeConditions;
        for (var i = 0; i < _cooldownRows.Length; i++)
        {
            _cooldownRows[i] = new();
            _cooldownRows[i].Resize(GameplaySnapshotCodec.CooldownFields);
        }
        _effects[2] = _activeCooldowns;
    }

    public Array? Encode(int entity, ShipGameplaySyncState state)
    {
        if (_revision == state.Revision) return null;
        var configurationChanged = _revision == 0 || _stats != state.ResolvedShipStats || _installed != state.InstalledShipConfiguration ||
            _faction != state.FactionId;
        var effectsChanged = _behaviourCount != state.Behaviours.Count || _conditionCount != state.Conditions.Count ||
            _cooldownCount != state.Cooldowns.Count;
        if (!effectsChanged)
        {
            for (var i = 0; i < _behaviourCount && !effectsChanged; i++)
            {
                ref readonly var active = ref _behaviours[i];
                // A configuration delta reuses the cached effect rows, even if a caster has left the world.
                effectsChanged = active != state.Behaviours[i] ||
                    configurationChanged && active.CasterId != null && _entityIndex != null &&
                    _entityIndex(active.CasterId) != _behaviourRows[i][GameplaySnapshotCodec.CasterField].AsInt32();
            }
            for (var i = 0; i < _conditionCount && !effectsChanged; i++)
                effectsChanged = _conditions[i] != state.Conditions[i];
            for (var i = 0; i < _cooldownCount && !effectsChanged; i++)
                effectsChanged = _cooldowns[i] != state.Cooldowns[i];
        }
        if (configurationChanged)
        {
            var s = state.ResolvedShipStats;
            GameplaySnapshotCodec.WriteStats(s, _statValues);
            _configuration[0] = state.FactionId;
            _configuration[1] = _statValues;
            _configuration[2] = GameplaySnapshotCodec.SystemFlags(state.InstalledShipConfiguration);
            _configuration[3] = checked((long)state.InstalledShipConfiguration.BatteryIdentity);
            _configurationEpoch = state.Revision;
            _stats = state.ResolvedShipStats; _installed = state.InstalledShipConfiguration;
            _faction = state.FactionId;
        }
        if (effectsChanged)
        {
            var data = GameplayDefinitions.Current;
            _activeBehaviours.Clear(); _activeConditions.Clear();
            _activeCooldowns.Clear();
            System.Array.Clear(_conditions);
            _behaviourCount = state.Behaviours.Count; _conditionCount = state.Conditions.Count;
            for (var i = 0; i < _behaviourCount; i++)
            {
                var active = _behaviours[i] = state.Behaviours[i];
                var row = _behaviourRows[i];
                GameplaySnapshotCodec.WriteBehaviour(row, active, data, _entityIndex);
                _activeBehaviours.Add(row);
            }
            for (var i = 0; i < _conditionCount; i++)
            {
                _conditions[i] = state.Conditions[i];
                _activeConditions.Add(data.Conditions.GetIndexById(state.Conditions[i]));
            }
            _cooldownCount = state.Cooldowns.Count;
            System.Array.Clear(_cooldowns);
            for (var i = 0; i < _cooldownCount; i++)
            {
                var cooldown = _cooldowns[i] = state.Cooldowns[i];
                var row = _cooldownRows[i];
                GameplaySnapshotCodec.WriteCooldown(row, cooldown, data);
                _activeCooldowns.Add(row);
            }
            _effectEpoch = state.Revision;
        }
        _resources[0] = state.Revision; _resources[1] = state.Current; _resources[2] = state.EnergyCurrent;
        _resources[3] = state.ConfigurationRevision; _resources[4] = state.AuthoritativeTick;
        _resources[5] = state.ShieldDowntimeDeadline; _resources[6] = GameplaySnapshotCodec.ResourceFlags(state);
        _resources[7] = (int)state.AttackPermissions; _resources[8] = state.WeaponReactivationTick; _resources[9] = state.HealthCurrent;
        _resources[10] = state.ToolEnergyConsumption;
        GameplaySnapshotCodec.WriteHightech(_hightech, state.Hightech, GameplayDefinitions.Current);
        _resources[12] = state.LastHitRevision;
        _resources[14] = state.ShieldRecoveryRestored ?? -1d;
        if (state.LatestShieldContact.Revision > _revision)
        {
            GameplaySnapshotCodec.WriteShieldContact(_shieldContact, state.LatestShieldContact);
            _resources[13] = _shieldContactVariant;
        }
        else _resources[13] = 0;
        _revision = state.Revision;
        _row[0] = entity; _row[1] = _configurationEpoch; _row[2] = _effectEpoch;
        _row[3] = configurationChanged ? _configurationVariant : _emptyVariant;
        _row[4] = effectsChanged ? _effectsVariant : _emptyVariant; _row[5] = _resourcesVariant;
        return _row;
    }

    internal static bool TryReadResources(Array values, GameplayCatalogues definitions, out ShipResourceUpdate update)
    {
        update = default;
        if (values.Count != ResourceFields.Length || values[12].VariantType != Variant.Type.Int ||
            values[14].VariantType != Variant.Type.Float ||
            !GameplaySnapshotCodec.TryReadSystems(values, 6, out var depleted, out var protection, out var afterburner,
                out var permissions, out var reactivation)) return false;
        using var value = values[11];
        if (!GameplaySnapshotCodec.TryReadHightech(value, definitions, out var hightech)) return false;
        for (var i = 0; i < 11; i++)
        {
            if (i is >= 6 and <= 8) continue;
            var type = i is 1 or 2 or 9 or 10 ? Variant.Type.Float : Variant.Type.Int;
            if (values[i].VariantType != type) return false;
        }
        using var contactValue = values[13];
        var revision = values[0].AsInt64();
        if (!GameplaySnapshotCodec.TryReadShieldContact(contactValue, revision, out var contact)) return false;
        var restored = values[14].AsDouble();
        update = new(revision, values[1].AsDouble(), values[2].AsDouble(), values[3].AsInt64(),
            values[4].AsInt64(), values[5].AsInt64(), depleted, protection, afterburner, values[9].AsDouble())
        {
            ToolEnergyConsumption = values[10].AsDouble(), Hightech = hightech, LastHitRevision = values[12].AsInt64(),
            ShieldRecoveryRestored = restored == -1 ? null : restored,
            LatestShieldContact = contact,
            WeaponReactivationTick = reactivation, AttackPermissions = permissions
        };
        return true;
    }

    public void Dispose()
    {
        RowVariant.Dispose();
        _configurationVariant.Dispose(); _effectsVariant.Dispose(); _resourcesVariant.Dispose(); _emptyVariant.Dispose();
        _row.Dispose(); _configuration.Dispose(); _effects.Dispose(); _resources.Dispose(); _empty.Dispose();
        _activeBehaviours.Dispose(); _activeConditions.Dispose();
        _activeCooldowns.Dispose(); _hightech.Dispose(); _shieldContactVariant.Dispose(); _shieldContact.Dispose();
        foreach (var row in _behaviourRows) row.Dispose();
        foreach (var row in _cooldownRows) row.Dispose();
    }
}
