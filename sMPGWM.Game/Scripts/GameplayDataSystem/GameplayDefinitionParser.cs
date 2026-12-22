using sMPGWM.Scripts.UtilitySystem.UiComponents;
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.GameplayDataSystem;

internal static class GameplayDefinitionParser
{
    public static string Text(JToken row, string field) => (string?)row[field] ??
        throw new ArgumentException($"{row.Path}.{field}: required string.");
    public static double Number(JToken row, string field)
    {
        var value = (double)row[field]!;
        if (!double.IsFinite(value)) throw new ArgumentException($"{row.Path}.{field}: expected finite number.");
        return value;
    }
    public static double? OptionalNumber(JToken row, string field) => row[field] == null ? null : Number(row, field);
    internal static float MovementFactor(JToken row, string field)
    {
        var value = Number(row, field);
        if ((float)value <= 0 || value > 1)
            throw new ArgumentException($"{row.Path}.{field} must be greater than zero and at most one.");
        return (float)value;
    }

    internal static T RequiredReference<T>(JToken row, string field, DefinitionSet<T> definitions) where T : GameplayDefinition =>
        OptionalReference(row, field, definitions) ?? throw new ArgumentException($"{row.Path}.{field}: required reference.");

    internal static T? OptionalReference<T>(JToken row, string field, DefinitionSet<T> definitions) where T : GameplayDefinition
    {
        if (row[field] is not { } token) return null;
        if (token.Type != JTokenType.String) throw new ArgumentException($"Invalid {field}.");
        var id = (string)token!;
        return definitions.TryGetById(id, out var definition) ? definition :
            throw new ArgumentException($"Unknown {field} '{id}'.");
    }

    internal static Color Tint(JToken row, string field)
    {
        if (row[field] is not JArray { Count: 3 } channels)
            throw new ArgumentException($"{field}: expected three RGB channels.");
        for (var i = 0; i < channels.Count; i++)
            if (channels[i].Type is not (JTokenType.Integer or JTokenType.Float) || (double)channels[i] is not (>= 0 and <= 1))
                throw new ArgumentException($"{field}[{i}]: expected a number between 0 and 1.");
        return new((float)channels[0], (float)channels[1], (float)channels[2]);
    }

    internal static Vector2 Point(JToken? token, string field)
    {
        static float Coordinate(JToken token, string field)
        {
            if (token.Type is not (JTokenType.Integer or JTokenType.Float))
                throw new ArgumentException("Invalid " + field + " coordinate.");
            var value = (double)token;
            if (!double.IsFinite(value) || value < -float.MaxValue || value > float.MaxValue)
                throw new ArgumentException("Out of range " + field + " coordinate.");
            return (float)value;
        }

        if (token is not JArray { Count: 2 } pair) throw new ArgumentException("Invalid " + field + " point.");
        return new Vector2(Coordinate(pair[0], field), Coordinate(pair[1], field));
    }

    internal static Vector2[] Points(JToken row, string field, int minimum)
    {
        if (row[field] is not JArray pairs || pairs.Count < minimum)
            throw new ArgumentException($"Expected at least {minimum} points in {field}.");
        var points = new Vector2[pairs.Count];
        for (var i = 0; i < points.Length; i++) points[i] = Point(pairs[i], field);
        return points;
    }

    public static T EnumValue<T>(JToken row, string field) where T : struct, Enum =>
        Enum.TryParse<T>(Text(row, field), false, out var value) && Enum.IsDefined(value) ? value :
            throw new ArgumentException($"{row.Path}.{field}: unsupported value '{row[field]}'.");
    private static T? OptionalEnum<T>(JToken row, string field) where T : struct, Enum =>
        row[field] == null ? null : EnumValue<T>(row, field);
    internal static IReadOnlyList<T> List<T>(JToken? array, Func<JToken, T> parse)
    {
        if (array == null) return Array.Empty<T>();
        var items = (JArray)array;
        var result = new T[items.Count];
        for (var i = 0; i < result.Length; i++) result[i] = parse(items[i]);
        return Array.AsReadOnly(result);
    }
    private static IReadOnlyList<string> Strings(JToken row, string field) => List(row[field], value => (string)value!);
    private static IReadOnlyList<T> Enums<T>(JToken row, string field) where T : struct, Enum =>
        List(row[field], value => Enum.TryParse<T>((string)value!, false, out var parsed) && Enum.IsDefined(parsed)
            ? parsed : throw new ArgumentException($"{value.Path}: unsupported value '{value}'."));

    private static IconDefinition? OptionalIcon(JToken row, string field) =>
        row[field] is { Type: JTokenType.String } icon ? IconReferences.GetReference((string)icon!) : null;

    public static AbilityDefinition Ability(JToken r) => new(
        Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description"), OptionalIcon(r, "Icon"), OptionalIcon(r, "ActiveIcon"),
        Text(r, "TargetingId"), TargetCategoryParser.Read(r, "Targets", allowEmpty: true),
        r["AffectedTargets"] == null ? null : TargetCategoryParser.Read(r, "AffectedTargets", allowEmpty: true),
        Text(r, "EffectId"), Stacking(r["StackingPolicy"]), EnumValue<ActivationKind>(r, "Activation"),
        Strings(r, "BlockedByConditions"));

    private static AbilityStackingPolicy Stacking(JToken? row) => row == null ? AbilityStackingPolicy.Default :
        new(EnumValue<StackMode>(row, "Mode"), (int?)row["MaxStacks"] ?? AbilityStackingPolicy.Default.MaxStacks);

    public static AbilitySourceEntry[] Abilities(JToken? entries)
    {
        if (entries == null) return Array.Empty<AbilitySourceEntry>();
        if (entries is not JArray rows || rows.Count > ShipSystem.ShipRuntime.MaxAbilityCooldowns)
            throw new ArgumentException($"{entries.Path}: invalid ability list.");
        var result = new AbilitySourceEntry[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row is not JObject { Count: 3 } || row["AbilityId"]?.Type != JTokenType.String ||
                row["CooldownMs"]?.Type is not (JTokenType.Integer or JTokenType.Float))
                throw new ArgumentException($"{row.Path}: invalid ability entry.");
            var id = Text(row, "AbilityId");
            if (id.Length is < 1 or > 64 || !char.IsAsciiLetter(id[0]))
                throw new ArgumentException($"{row.Path}: invalid ability id '{id}'.");
            foreach (var c in id)
                if (!char.IsAsciiLetterOrDigit(c) && c != '_') throw new ArgumentException($"{row.Path}: invalid ability id '{id}'.");
            if (row["Costs"] is not JArray costs || row["CooldownMs"] == null)
                throw new ArgumentException($"{row.Path}: '{id}' requires CooldownMs and Costs.");
            foreach (var cost in costs)
                if (cost is not JObject { Count: 2 } || cost["StatId"]?.Type != JTokenType.String ||
                    cost["Amount"]?.Type is not (JTokenType.Integer or JTokenType.Float))
                    throw new ArgumentException($"{cost.Path}: invalid cost for '{id}'.");
            var entry = new AbilitySourceEntry(id, Number(row, "CooldownMs"),
                List(costs, c => new AbilityCost(Text(c, "StatId"), Number(c, "Amount"))));
            if (entry.CooldownMs is < 0 or > 3600000 || !double.IsFinite(entry.EnergyCost))
                throw new ArgumentException($"{row.Path}: invalid cooldown or cost for '{id}'.");
            foreach (var cost in entry.Costs)
                if (cost.StatId != "energy_storage" || cost.Amount <= 0)
                    throw new ArgumentException($"{row.Path}: invalid cost '{cost.StatId}' for '{id}'.");
            for (var j = 0; j < i; j++)
                if (result[j].AbilityId == id) throw new ArgumentException($"{row.Path}: duplicate ability '{id}'.");
            result[i] = entry;
        }
        return result;
    }

    private static ModifierDefinition Modifier(JToken r) => new(Text(r, "StatId"),
        EnumValue<ModifierValueKind>(r, "ValueKind"), EnumValue<ModifierOperation>(r, "Operation"), Number(r, "Value"),
        OptionalNumber(r, "MaxPerTarget"));

    public static BehaviourDefinition Behaviour(JToken r, DefinitionSet<DamageSourceDefinition> damageSources)
    {
        var lifetime = r["Lifetime"]!;
        var removal = r["OnRemove"];
        var lethal = r["LethalProtection"];
        var periodic = r["PeriodicAccumulator"];
        var continuous = r["ContinuousDamage"];
        return new(Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description"), OptionalIcon(r, "Icon"),
            EnumValue<BehaviourDisposition>(r, "Disposition"),
            new(EnumValue<BehaviourLifetimeKind>(lifetime, "Kind"), OptionalNumber(lifetime, "DurationMs")),
            (bool)r["OrdinaryRemoval"]!, Strings(r, "ClassificationIds"), List(r["Modifiers"], Modifier),
            Strings(r, "GrantedConditions"), Strings(r, "GrantedConditionsAfterFirstTick"), Strings(r, "BlockedByConditions"),
            OptionalEnum<BlockedBehaviourPolicy>(r, "BlockedPolicy"), Enums<ExecutionPhase>(r, "Interrupts"),
            Enums<DisabledCapability>(r, "DisabledCapabilities"), (string?)r["OnApplyEffectId"], (string?)r["OnExpireEffectId"],
            removal == null ? null : new(Enums<BehaviourRemovalReason>(removal, "ExceptReasons"), Text(removal, "EffectId")),
            lethal == null ? null : new(Number(lethal, "HealthFraction"), (bool)lethal["ConsumeOnSuccess"]!),
            periodic == null ? null : new(Number(periodic, "IntervalMs"), EnumValue<PeriodicFirstTick>(periodic, "FirstTick"),
                (bool)periodic["TickAtExpiration"]!, Modifier(periodic["Modifier"]!),
                Strings(periodic, "BlockedByConditions"), EnumValue<BlockedTickPolicy>(periodic, "BlockedTickPolicy"),
                Number(periodic, "MaxPerTarget")))
        {
            FadeOutMs = OptionalNumber(r, "FadeOutMs") ?? 0,
            ContinuousDamage = continuous == null ? null : new(RequiredReference(continuous, "DamageSourceId", damageSources),
                Number(continuous, "DamagePerSecond"), EnumValue<AreaIntensityFalloff>(continuous, "Falloff"))
        };
    }

    public static EffectDefinition Effect(JToken r, DefinitionSet<DamageSourceDefinition> damageSources)
    {
        var id = Text(r, "Id"); var name = Text(r, "DisplayName"); var description = Text(r, "Description");
        switch (Text(r, "Kind"))
        {
            case "ApplyBehaviour": return new ApplyBehaviourEffect(id, name, description, Text(r, "BehaviourId"));
            case "Cloak": return new CloakEffect(id, name, description, Number(r, "EnergyPerSec"));
            case "ShieldBlock": return new ShieldBlockEffect(id, name, description, Number(r, "EnergyPerSec"),
                Number(r, "Reduction"), MovementFactor(r, "AccelerationFactor"), MovementFactor(r, "RotationFactor"));
            case "Teleport": return new TeleportEffect(id, name, description, Number(r, "Range"));
            case "Revive": return new ReviveEffect(id, name, description, Number(r, "Health"));
            case "RestoreResource":
                var amount = r["Amount"]!;
                return new RestoreResourceEffect(id, name, description, Text(r, "StatId"),
                    new(EnumValue<ResourceAmountKind>(amount, "Kind"), Number(amount, "Value")), Strings(r, "BlockedByConditions"));
            case "RemoveBehaviours":
                var selector = r["Selector"]!;
                return new RemoveBehavioursEffect(id, name, description,
                    new(Strings(selector, "ClassificationIds"), OptionalEnum<BehaviourDisposition>(selector, "Disposition"),
                        Strings(selector, "ModifiedStatIds"), (bool?)selector["FromPsionicRuntime"] ?? false),
                    (int?)r["MaxCount"], EnumValue<BehaviourRemovalOrder>(r, "Order"), (bool?)r["AllowEmpty"] ?? false);
            case "Sequence": return new SequenceEffect(id, name, description, Strings(r, "EffectIds"), (bool)r["ContinueOnFailure"]!);
            case "DealDamage": return new DealDamageEffect(id, name, description,
                RequiredReference(r, "DamageSourceId", damageSources), Number(r, "Amount"));
            case "SearchArea": return new SearchAreaEffect(id, name, description, Text(r, "TargetingId"), Text(r, "EffectId"));
            case "CreateArea": return new CreateAreaEffect(id, name, description, Text(r, "TargetingId"), Text(r, "BehaviourId"), Number(r, "DurationMs"));
            case "DeployOrb": return new DeployOrbEffect(id, name, description, Text(r, "TargetingId"), Text(r, "BehaviourId"),
                Number(r, "DurationMs"), Number(r, "Speed"));
            case "LaunchProjectile": return new LaunchProjectileEffect(id, name, description, Text(r, "ProjectileId"), Text(r, "PresentationId"));
            default: throw new ArgumentException($"Kind: unknown effect '{r["Kind"]}'.");
        }
    }

    public static bool IsResource(string id) => id is "health" or "shield" or "energy_storage" or "oxygen" or "food" or "water";
}
