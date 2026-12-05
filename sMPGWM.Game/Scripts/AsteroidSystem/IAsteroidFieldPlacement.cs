using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
namespace sMPGWM.Scripts.AsteroidSystem;
public interface IAsteroidFieldPlacement
{
    Task<Vector2[]> PlaceAsync(AsteroidPlannedInstance[] instances, float radius, ulong seed,
        AsteroidGenerationDefinition settings, Func<Task> yieldToFrame, CancellationToken cancellation);
}
