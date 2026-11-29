using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    internal ShipNeighbourIndex ShipNeighbours { get; } = new();
}
