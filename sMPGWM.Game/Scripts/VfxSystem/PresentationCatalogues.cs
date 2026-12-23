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

    internal PresentationCatalogues(JObject document, DefinitionSet<ExplosionDefinition> explosions, SoundEffectDefinitions sounds)
    {
        var toolSource = Source with { RootKey = "ToolPresentations" };
        // The row order in each collection defines its one-byte network indices.
        var weaponIndex = 0;
        var weapons = CatalogueParser.Parse(document, Source, row => new WeaponPresentationDefinition(Text(row, "Id"), weaponIndex++)
        {
            FireSound = RequiredReference(row, "FireSoundId", sounds),
            MetalImpactSound = RequiredReference(row, "MetalImpactSoundId", sounds),
            ShieldImpactSound = RequiredReference(row, "ShieldImpactSoundId", sounds),
            Muzzle = Sprite(row["Muzzle"]!),
            Tracer = row["Tracer"] is { } tracer ? Sprite(tracer) : null,
            TracerDurationMs = (int?)row["TracerDurationMs"] ?? 0,
            Projectile = row["Projectile"] is { } projectile ? Sprite(projectile) : null,
            Impact = row["Impact"] is { } impact ? Sprite(impact) : null,
            ImpactExplosion = OptionalReference(row, "ImpactExplosionId", explosions),
            MuzzleShaderPath = (string?)row["MuzzleShaderPath"],
            TracerShaderPath = (string?)row["TracerShaderPath"],
            ProjectileShaderPath = (string?)row["ProjectileShaderPath"],
            ImpactShaderPath = (string?)row["ImpactShaderPath"],
            MuzzleCapacity = (int?)row["MuzzleCapacity"] ?? 192,
            TracerCapacity = (int?)row["TracerCapacity"] ?? 224,
            ProjectileCapacity = (int?)row["ProjectileCapacity"] ?? 128,
            ImpactCapacity = row["Impact"] == null ? 0 : (int?)row["ImpactCapacity"] ?? 416
        });
        var toolIndex = 0;
        var tools = CatalogueParser.Parse(document, toolSource, row => new ToolPresentationDefinition(
            Text(row, "Id"), Text(row, "BeamScenePath"), Text(row, "BeamShaderPath"),
            Tint(row, "MiningColor"), Tint(row, "RepairingColor"), OptionalReference(row, "PulseSoundId", sounds),
            OptionalReference(row, "MiningLoopSoundId", sounds), toolIndex++));
        Weapons = new(weapons, Source);
        Tools = new(tools, toolSource);
    }

    internal WeaponPresentationDefinition Weapon(string id) => Weapons.TryGetById(id, out var presentation)
        ? presentation : throw new ArgumentException($"PresentationId: unknown weapon presentation '{id}'.");

    internal ToolPresentationDefinition Tool(string id) => Tools.TryGetById(id, out var presentation)
        ? presentation : throw new ArgumentException($"PresentationId: unknown tool presentation '{id}'.");

    private static WeaponSpriteDefinition Sprite(JToken row)
    {
        var offset = row["Offset"]!;
        var sprite = new WeaponSpriteDefinition(Text(row, "TexturePath"), (int)row["Columns"]!, (int)row["Rows"]!,
            (int)row["FrameCount"]!, Number(row, "FramesPerSecond"), new((float)offset[0]!, (float)offset[1]!),
            row["Region"] is { } region ? new Rect2I((int)region[0]!, (int)region[1]!, (int)region[2]!, (int)region[3]!) : null,
            row["GlowStyle"] == null ? TracerGlowStyle.Energy : EnumValue<TracerGlowStyle>(row, "GlowStyle"));
        sprite.Validate(row.Path);
        return sprite;
    }
}
