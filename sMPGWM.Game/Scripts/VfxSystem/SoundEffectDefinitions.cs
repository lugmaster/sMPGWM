using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.VfxSystem;

public sealed class SoundEffectDefinitions : DefinitionSet<SoundEffectDefinition>
{
    internal static readonly CatalogueSource Source = new("sound_effects.yml", "sound_effects.schema.yml", "SoundEffects");
    public SoundEffectDefinition ShieldDown { get; }
    public SoundEffectDefinition ShieldRecharge { get; }
    public SoundEffectDefinition ShieldUp { get; }
    public SoundEffectDefinition WeaponSystemToggle { get; }
    public SoundEffectDefinition Landing { get; }
    public SoundEffectDefinition TakeOff { get; }
    public SoundEffectDefinition Drones { get; }
    public SoundEffectDefinition Kits { get; }
    public SoundEffectDefinition ItemPickup { get; }
    public SoundEffectDefinition MiningBreakLoose { get; }
    public SoundEffectDefinition DisruptiveExplosionCast { get; }
    public SoundEffectDefinition DisruptiveExplosionBlast { get; }
    public SoundEffectDefinition PurgeCast { get; }

    internal SoundEffectDefinitions(JObject document)
        : base(CatalogueParser.Parse(document, Source, row => new SoundEffectDefinition(Text(row, "Id"),
            List(row["SoundPaths"], path => (string)path!), List(row["PitchScales"], pitch => (float)pitch))), Source)
    {
        var ship = document["ShipSounds"]!;
        ShieldDown = RequiredReference(ship, "ShieldDownId", this);
        ShieldRecharge = RequiredReference(ship, "ShieldRechargeId", this);
        ShieldUp = RequiredReference(ship, "ShieldUpId", this);
        WeaponSystemToggle = RequiredReference(ship, "WeaponSystemToggleId", this);
        Landing = RequiredReference(ship, "LandingId", this);
        TakeOff = RequiredReference(ship, "TakeOffId", this);
        Drones = RequiredReference(ship, "DronesId", this);
        Kits = RequiredReference(ship, "KitsId", this);
        ItemPickup = RequiredReference(ship, "ItemPickupId", this);
        MiningBreakLoose = RequiredReference(ship, "MiningBreakLooseId", this);
        DisruptiveExplosionCast = RequiredReference(ship, "DisruptiveExplosionCastId", this);
        DisruptiveExplosionBlast = RequiredReference(ship, "DisruptiveExplosionBlastId", this);
        PurgeCast = RequiredReference(ship, "PurgeCastId", this);
    }
}
