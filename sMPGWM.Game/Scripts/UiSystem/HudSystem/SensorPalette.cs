using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal static class SensorPalette
{
    internal static readonly Color Range = new(.55f, .55f, .55f, .65f);
    internal static readonly Color RadarRange = new(.35f, .75f, 1, .7f);
    internal static readonly Color HostileRange = new(ShipRelationPalette.Hostile, .5f);
    internal static readonly Color HostileEngagementRange = new(1, .7f, .15f, .65f);
    internal static readonly Color HostileRetreatRange = new(.75f, .45f, 1, .65f);
    internal static readonly Color Station = new(.1f, .85f, .95f);
    internal static Color StationColor(int observerFaction, int stationFaction) =>
        ShipRuntime.RelationBetween(observerFaction, stationFaction) == ShipRelation.Hostile
            ? ShipRelationPalette.Hostile : Station;
    internal static readonly Color StationHub = new(.15f, .9f, .25f);
    internal static readonly Color Asteroid = new(.8f, .32f, .04f);
    internal static readonly Color AsteroidField = new(.8f, .32f, .04f, .22f);
    internal static readonly Color Waypoint = new(.08f, .4f, .18f);

    internal static Texture2D? RankIcon(EnemyDefinition? enemy) => enemy?.Tier switch
    {
        2 => IconsTwo.Skoll.Rank1.IconTexture,
        3 => IconsTwo.Skoll.Rank2.IconTexture,
        4 => IconsTwo.Skoll.Rank3.IconTexture,
        5 => IconsTwo.Lorc.LaurelCrown.IconTexture,
        _ => null
    };
}
