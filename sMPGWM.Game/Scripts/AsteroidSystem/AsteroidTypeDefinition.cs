using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed record AsteroidTypeDefinition(string TypeId, string Name,
    AsteroidIntegerRange ResourceAmount, AsteroidIntegerRange Hardness, string? ResourceItemId = null)
    : GameplayDefinition(TypeId, Name, string.Empty, null);
