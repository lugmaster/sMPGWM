namespace sMPGWM.Scripts.AbilitySystem;

public sealed class ActivationHistory
{
    private readonly long[] _requests = new long[32];
    private readonly AbilityActivationResult[] _results = new AbilityActivationResult[32];
    private long _highWater;
    private long _lastAcceptedTick = -6;
    private long _orbOwner;
    private string? _orbAbility;
    internal long HeldRequest { get; set; }

    public bool Admit(long request, long tick, out AbilityActivationResult result,
        long orbOwner = 0, string? orbAbility = null, bool launch = false)
    {
        var index = (int)(request % _requests.Length);
        if (request <= _highWater)
        {
            result = request > 0 && _requests[index] == request ? _results[index] : AbilityActivationResult.OldRequest;
            return false;
        }
        _highWater = request;
        // A reliable second press can follow the point command before the host has simulated the launch.
        var pairedPress = !launch && orbOwner > 0 && orbOwner == _orbOwner && orbAbility == _orbAbility;
        result = tick - _lastAcceptedTick < 6 && !pairedPress ? AbilityActivationResult.RateLimit : AbilityActivationResult.Pending;
        Complete(request, result);
        if (result != AbilityActivationResult.Pending) return false;
        _lastAcceptedTick = tick;
        _orbOwner = launch ? orbOwner : 0;
        _orbAbility = launch ? orbAbility : null;
        return true;
    }
    public void Complete(long request, AbilityActivationResult result)
    {
        var index = (int)(request % _requests.Length);
        if (_requests[index] > request) return;
        _requests[index] = request; _results[index] = result;
    }
}
