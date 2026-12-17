using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class TurretVisuals
{
    private readonly Sprite2D[] _sprites;
    private readonly IReadOnlyList<WeaponItemDefinition> _weapons;

    internal TurretVisuals(Node2D parent, MountedTurrets turrets)
    {
        _weapons = turrets.Weapons;
        _sprites = new Sprite2D[_weapons.Count];
        for (var i = 0; i < _sprites.Length; i++)
        {
            var presentation = _weapons[i].TurretPresentation!;
            var texture = ResourceLoader.Load<Texture2D>(presentation.TexturePath)
                ?? throw new InvalidOperationException("Turret texture unavailable: " + presentation.TexturePath);
            _sprites[i] = new Sprite2D
            {
                Name = "Turret" + i, Texture = texture, Centered = false, Offset = -presentation.Pivot,
                Position = turrets.Points[i], Rotation = turrets.Points[i].Angle()
            };
            parent.AddChild(_sprites[i]);
        }
    }

    internal void Aim(GameWorld world, int faction)
    {
        for (var i = 0; i < _sprites.Length; i++)
        {
            var sprite = _sprites[i];
            var pivot = sprite.GlobalPosition;
            if (MountedTurrets.TryAim(world, pivot, faction, _weapons[i].Range, true, out var target))
                sprite.GlobalRotation = (target - pivot).Angle();
            else sprite.Rotation = sprite.Position.Angle();
        }
    }
}
