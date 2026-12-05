using System.Diagnostics;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private ulong _asteroidWorkFrame = ulong.MaxValue;
    private long _asteroidWorkStart;
    private int _asteroidWorkRows;

    private void BeginAsteroidWork()
    {
        var frame = Engine.GetProcessFrames();
        if (IsInsideTree() && _asteroidWorkFrame == frame) return;
        _asteroidWorkFrame = frame;
        _asteroidWorkStart = Stopwatch.GetTimestamp();
        _asteroidWorkRows = 0;
    }

    private bool AsteroidWorkAvailable => _asteroidWorkRows < GameConfig.AsteroidAdmissionRowsPerFrame &&
        (_asteroidWorkRows == 0 || Stopwatch.GetElapsedTime(_asteroidWorkStart).TotalMilliseconds < GameConfig.AsteroidPreparationBudgetMs);

    private void CountAsteroidWork() => _asteroidWorkRows++;
}
