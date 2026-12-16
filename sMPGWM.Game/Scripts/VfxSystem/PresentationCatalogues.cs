using System;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PresentationCatalogues
{
    internal static readonly CatalogueSource Source =
        new("weapon_presentations.yml", "weapon_presentations.schema.yml", "WeaponPresentations");

    internal DefinitionSet<WeaponPresentationDefinition> Weapons { get; }
    internal DefinitionSet<ToolPresentationDefinition> Tools { get; }

    internal PresentationCatalogues(JObject document)
    {
        var toolSource = Source with { RootKey = "ToolPresentations" };
        // The row order in each collection defines its one-byte network indices.
        var weaponIndex = 0;
        var weapons = CatalogueParser.Parse(document, Source, row => new WeaponPresentationDefinition(Text(row, "Id"), weaponIndex++)
        {
            FireSoundPath = Text(row, "FireSoundPath"),
            MuzzleScenePath = Text(row, "MuzzleScenePath"),
            MuzzleAnimation = Text(row, "MuzzleAnimation"),
            TracerScenePath = (string?)row["TracerScenePath"],
            TracerDurationMs = (int?)row["TracerDurationMs"] ?? 0,
            ProjectileScenePath = (string?)row["ProjectileScenePath"],
            ProjectileAnimation = (string?)row["ProjectileAnimation"],
            ImpactScenePath = Text(row, "ImpactScenePath"),
            ImpactAnimation = Text(row, "ImpactAnimation"),
            MuzzleShaderPath = (string?)row["MuzzleShaderPath"],
            TracerShaderPath = (string?)row["TracerShaderPath"],
            ImpactShaderPath = (string?)row["ImpactShaderPath"],
            MuzzleCapacity = (int?)row["MuzzleCapacity"] ?? 192,
            TracerCapacity = (int?)row["TracerCapacity"] ?? 224,
            ProjectileCapacity = (int?)row["ProjectileCapacity"] ?? 128,
            ImpactCapacity = (int?)row["ImpactCapacity"] ?? 416
        });
        var toolIndex = 0;
        var tools = CatalogueParser.Parse(document, toolSource, row => new ToolPresentationDefinition(
            Text(row, "Id"), Text(row, "BeamScenePath"), Text(row, "BeamShaderPath"),
            Tint(row["MiningColor"]!), Tint(row["RepairingColor"]!), (string?)row["PulseSoundPath"], toolIndex++));
        Weapons = new(weapons, Source);
        Tools = new(tools, toolSource);
    }

    internal WeaponPresentationDefinition Weapon(string id) => Weapons.TryGetById(id, out var presentation)
        ? presentation : throw new ArgumentException($"PresentationId: unknown weapon presentation '{id}'.");

    internal ToolPresentationDefinition Tool(string id) => Tools.TryGetById(id, out var presentation)
        ? presentation : throw new ArgumentException($"PresentationId: unknown tool presentation '{id}'.");

    private static Color Tint(JToken channels) => new((float)channels[0]!, (float)channels[1]!, (float)channels[2]!);
}
