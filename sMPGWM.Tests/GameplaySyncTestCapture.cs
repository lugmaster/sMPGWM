using System.Runtime.CompilerServices;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

internal static class GameplaySyncTestCapture
{
    private static readonly ConditionalWeakTable<ShipRuntime, ShipGameplaySyncState> Buffers = new();

    internal static ShipGameplaySyncState CaptureForSync(this ShipRuntime runtime)
    {
        var state = Buffers.GetOrCreateValue(runtime);
        runtime.CaptureSyncState(state);
        return state;
    }
}
