using System;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class PacketRateLimiter
{
    private readonly ulong _capacity;
    private readonly ulong _refillInterval;
    private ulong _credit;
    private ulong _last;
    private bool _initialized;

    public PacketRateLimiter(int burst = 6, ulong refillIntervalMs = 8)
    {
        if (burst <= 0 || refillIntervalMs == 0) throw new ArgumentOutOfRangeException();
        _refillInterval = refillIntervalMs;
        _capacity = checked((ulong)burst * refillIntervalMs);
        _credit = _capacity;
    }

    public bool TryAccept(ulong now)
    {
        if (!_initialized)
        {
            _last = now;
            _initialized = true;
        }
        else if (now >= _last)
        {
            var elapsed = now - _last;
            _credit += Math.Min(elapsed, _capacity - _credit);
            _last = now;
        }
        if (_credit < _refillInterval) return false;
        _credit -= _refillInterval;
        return true;
    }
}
