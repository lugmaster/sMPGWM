using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.GamePlaySystem;

public static class GamePlayProvider
{
    private const string ShipScenePath = "res://scenes/game/game_objects/ship.tscn";
    private const string BackgroundStarsTexturePath = "res://assets/world/backgrounds/pixel_stars.png";
    private const string BackgroundNebulaTexturePath = "res://assets/world/backgrounds/Blue_Nebula_1_1024x1024.png";
    private static PackedScene? _shipScene;
    private static PackedScene? _thrusterScene;

    internal static void PrepareShips()
    {
        _shipScene ??= SceneLoader.LoadScene(ShipScenePath);
        _thrusterScene ??= SceneLoader.LoadScene("res://scenes/game/game_objects/thruster.tscn");
    }

    internal static Node2D CreateThruster() =>
        SceneLoader.Instantiate<Node2D>(_thrusterScene ?? throw new InvalidOperationException("Thruster scene has not been prepared."));

    public static ShipController CreateShip() =>
        SceneLoader.Instantiate<ShipController>(_shipScene ??
            throw new InvalidOperationException("Ship scene has not been prepared."));

    public static Texture2D CreateSpaceBackgroundStars()
    {
       return LoadTexture(BackgroundStarsTexturePath);
    }
    public static Texture2D CreateSpaceBackgroundNebula()
    {
        return LoadTexture(BackgroundNebulaTexturePath);
    }

    private static Texture2D LoadTexture(string path)
    {
        return ResourceLoader.Load<Texture2D>(path)
               ?? throw new InvalidOperationException("Texture unavailable: " + path);
    }
}
