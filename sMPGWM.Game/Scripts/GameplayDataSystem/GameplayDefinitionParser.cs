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
    internal static T? OptionalReference<T>(JToken row, string field, DefinitionSet<T> definitions) where T : GameplayDefinition
    {
        if (row[field] is not { } token) return null;
        if (token.Type != JTokenType.String) throw new ArgumentException($"Invalid {field}.");
        var id = (string)token!;
        return definitions.TryGetById(id, out var definition) ? definition :
            throw new ArgumentException($"Unknown {field} '{id}'.");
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

    public static AbilityDefinition Ability(JToken r) => new(
        Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description"), r["Icon"] is { Type: JTokenType.String } icon ? IconReferences.GetReference((string)icon!) : null,
        Text(r, "TargetingId"), Text(r, "EffectId"), EnumValue<ActivationKind>(r, "Activation"),
        Number(r, "CooldownMs"), List(r["Costs"], c => new AbilityCost(Text(c, "StatId"), Number(c, "Amount"))),
        EnumValue<AbilityAvailability>(r, "Availability"), Strings(r, "BlockedByConditions"));

    private static ModifierDefinition Modifier(JToken r) => new(Text(r, "StatId"),
        EnumValue<ModifierValueKind>(r, "ValueKind"), EnumValue<ModifierOperation>(r, "Operation"), Number(r, "Value"));

    public static BehaviourDefinition Behaviour(JToken r)
    {
        var lifetime = r["Lifetime"]!;
        var stacking = r["Stacking"]!;
        var removal = r["OnRemove"];
        var lethal = r["LethalProtection"];
        var periodic = r["PeriodicAccumulator"];
        var continuous = r["ContinuousDamage"];
        return new(Text(r, "Id"), Text(r, "DisplayName"), Text(r, "Description"), r["Icon"] is { Type: JTokenType.String } icon ? IconReferences.GetReference((string)icon!) : null,
            EnumValue<BehaviourDisposition>(r, "Disposition"),
            new(EnumValue<BehaviourLifetimeKind>(lifetime, "Kind"), OptionalNumber(lifetime, "DurationMs")),
            new(EnumValue<StackingScope>(stacking, "Scope"), EnumValue<StackingPolicy>(stacking, "Policy"),
                (int?)stacking["MaxStacks"], OptionalEnum<StackOverflowPolicy>(stacking, "Overflow")),
            (bool)r["OrdinaryRemoval"]!, Strings(r, "ClassificationIds"), List(r["Modifiers"], Modifier),
            Strings(r, "GrantedConditions"), Strings(r, "GrantedConditionsAfterFirstTick"), Strings(r, "BlockedByConditions"),
            OptionalEnum<BlockedBehaviourPolicy>(r, "BlockedPolicy"), Enums<ExecutionPhase>(r, "Interrupts"),
            Enums<DisabledCapability>(r, "DisabledCapabilities"), (string?)r["OnApplyEffectId"], (string?)r["OnExpireEffectId"],
            removal == null ? null : new(Enums<BehaviourRemovalReason>(removal, "ExceptReasons"), Text(removal, "EffectId")),
            lethal == null ? null : new(Number(lethal, "HealthFraction"), (bool)lethal["ConsumeOnSuccess"]!),
            periodic == null ? null : new(Number(periodic, "IntervalMs"), EnumValue<PeriodicFirstTick>(periodic, "FirstTick"),
                (bool)periodic["TickAtExpiration"]!, Modifier(periodic["Modifier"]!),
                Strings(periodic, "BlockedByConditions"), EnumValue<BlockedTickPolicy>(periodic, "BlockedTickPolicy")))
        {
            ContinuousDamage = continuous == null ? null : new(Text(continuous, "DamageSourceId"),
                Number(continuous, "DamagePerSecond"), EnumValue<AreaIntensityFalloff>(continuous, "Falloff"))
        };
    }

    public static EffectDefinition Effect(JToken r)
    {
        var id = Text(r, "Id"); var name = Text(r, "DisplayName"); var description = Text(r, "Description");
        switch (Text(r, "Kind"))
        {
            case "ApplyBehaviour": return new ApplyBehaviourEffect(id, name, description, Text(r, "BehaviourId"));
            case "Cloak": return new CloakEffect(id, name, description, Number(r, "EnergyPerSec"));
            case "ShieldBlock": return new ShieldBlockEffect(id, name, description, Number(r, "DurationMs"), Number(r, "Reduction"));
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
                        Strings(selector, "ModifiedStatIds")), (int?)r["MaxCount"], EnumValue<BehaviourRemovalOrder>(r, "Order"));
            case "Sequence": return new SequenceEffect(id, name, description, Strings(r, "EffectIds"), (bool)r["ContinueOnFailure"]!);
            case "DealDamage": return new DealDamageEffect(id, name, description, Text(r, "DamageSourceId"), Number(r, "Amount"));
            case "SearchArea": return new SearchAreaEffect(id, name, description, Text(r, "TargetingId"), Text(r, "EffectId"));
            case "LaunchProjectile": return new LaunchProjectileEffect(id, name, description, Text(r, "ProjectileId"), Text(r, "ImpactEffectId"));
            default: throw new ArgumentException($"Kind: unknown effect '{r["Kind"]}'.");
        }
    }

    public static bool IsResource(string id) => id is "health" or "shield" or "energy_storage" or "oxygen" or "food" or "water";
}
