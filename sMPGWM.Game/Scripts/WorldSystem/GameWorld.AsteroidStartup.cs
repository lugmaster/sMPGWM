using System;
using System.Threading;
using System.Threading.Tasks;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    public async Task PrepareInitialAsteroidCapacityAsync(Func<Task> yield, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!AuthoritativeItems || _asteroidPool == null) return;
        var pool = _asteroidPool;
        UpdateAsteroidResidency(true);
        while (true)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_asteroidPool, pool)) throw new OperationCanceledException("Asteroid world was cleared.");
            if (AsteroidPreparationError != null) throw new InvalidOperationException(AsteroidPreparationError);
            var ready = pool.Capacity >= _asteroidPrewarmCapacity;
            foreach (var id in _asteroidDemand)
                if (!_asteroidFields[id].Resident) { ready = false; break; }
            if (ready)
            {
                if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Initial asteroid capacity prepared: capacity={pool.Capacity} fields={_asteroidDemand.Count}.");
                return;
            }
            ContinueAsteroidPreparation();
            await yield();
        }
    }
}
