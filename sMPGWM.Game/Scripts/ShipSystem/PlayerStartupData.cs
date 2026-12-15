using System.Diagnostics.CodeAnalysis;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record PlayerStartupData(string ShipId)
{
    public static PlayerStartupData Create() => new("fighter_m");
    internal static bool IsPlayerShip(string id) =>
        GameplayDefinitions.Current.Ships.TryGetById(id, out var ship) && ship.Enemy == null;
    public Variant ToVariant() => ShipId;
    public static bool TryFromVariant(Variant value, [NotNullWhen(true)] out PlayerStartupData? data)
    {
        data = null;
        if (value.VariantType != Variant.Type.String) return false;
        var id = value.AsString();
        if (string.IsNullOrWhiteSpace(id) || id.Length > 256) return false;
        data = new(id);
        return true;
    }
}
