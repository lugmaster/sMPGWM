using System;
using Godot;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class UniverseMapPlot : Control
{
    private static readonly Color SunColor = new(1, .77f, .3f);
    private static readonly Color PlanetColor = new(.43f, .7f, 1);
    private static readonly Color MoonColor = new(.48f, .55f, .65f);
    private static readonly string[] MarkerLabels = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10"];
    private GameWorld? _world;

    internal void Bind(GameWorld? world)
    {
        _world = world;
        QueueRedraw();
    }

    internal static Color PlayerColor(int peer, bool local)
    {
        if (local) return new Color(.35f, 1, .8f);
        var hash = unchecked((uint)peer * 2654435761u);
        return Color.FromHsv(hash % 360 / 360f, .55f, 1);
    }

    public override void _Draw()
    {
        DrawRect(new Rect2(Vector2.Zero, Size), new Color(.025f, .035f, .06f));
        if (_world?.Universe is not { } universe || Size.X <= 36 || Size.Y <= 36) return;
        var bounds = new Rect2(Vector2.Zero, universe.Bounds);
        foreach (var player in _world.Participants)
        {
            var ship = player.ControlledShip;
            if (ship != null && GodotObject.IsInstanceValid(ship)) bounds = bounds.Expand(ship.Position);
        }
        var projection = new UniverseMapProjection(bounds, Size, 18);
        var topLeft = projection.Project(Vector2.Zero);
        DrawRect(new Rect2(topLeft, universe.Bounds * projection.Scale), new Color(.15f, .2f, .3f), false);
        foreach (var body in universe.Bodies)
        {
            var color = body.Role switch
            {
                UniverseBodyRole.Sun => SunColor,
                UniverseBodyRole.Planet => PlanetColor,
                _ => MoonColor
            };
            var minimum = body.Role == UniverseBodyRole.Sun ? 3 : body.Role == UniverseBodyRole.Planet ? 2 : 1;
            DrawCircle(projection.Project(body.Position), Math.Max(minimum, body.CoreRadius * projection.Scale), color);
        }
        var spawn = projection.Project(universe.SpawnPosition);
        var spawnColor = new Color(.8f, .8f, .85f, .7f);
        DrawLine(spawn - new Vector2(5, 0), spawn + new Vector2(5, 0), spawnColor);
        DrawLine(spawn - new Vector2(0, 5), spawn + new Vector2(0, 5), spawnColor);

        var index = 0;
        foreach (var player in _world.Participants)
        {
            var ship = player.ControlledShip;
            if (ship != null && GodotObject.IsInstanceValid(ship))
            {
                var local = ReferenceEquals(player, _world.LocalPlayer?.PlayerSession);
                var point = projection.Project(ship.Position);
                var color = PlayerColor(player.ControllingPeerId, local);
                DrawCircle(point, local ? 7 : 5, color, false, 1.5f, true);
                DrawCircle(point, 2, color);
                if (index < MarkerLabels.Length)
                    DrawString(ThemeDB.FallbackFont, point + new Vector2(8, -5), MarkerLabels[index], fontSize: 12, modulate: color);
            }
            index++;
        }
    }
}
