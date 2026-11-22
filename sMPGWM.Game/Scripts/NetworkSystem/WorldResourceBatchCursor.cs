namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class WorldResourceBatchCursor
{
    private long _completed, _collecting;
    private int _next, _chunks;
    private bool _baseline;

    internal WorldResourceAdmission Admit(long batch, bool baseline, int index, int chunks)
    {
        if (batch <= 0 || batch == long.MaxValue || chunks is < 1 or > WorldResourceCodec.MaxChunks || index < 0 || index >= chunks)
            return WorldResourceAdmission.Rejected;
        if (batch <= _completed || batch < _collecting) return WorldResourceAdmission.Ignored;
        if (batch != _collecting)
        {
            if (index != 0 || _collecting > _completed) return WorldResourceAdmission.Rejected;
            _collecting = batch; _chunks = chunks; _baseline = baseline; _next = 0;
        }
        if (chunks != _chunks || baseline != _baseline) return WorldResourceAdmission.Rejected;
        if (index < _next) return WorldResourceAdmission.Ignored;
        if (index != _next) return WorldResourceAdmission.Rejected;
        if (++_next != _chunks) return WorldResourceAdmission.Pending;
        _completed = batch;
        return WorldResourceAdmission.Complete;
    }

    internal void Reset()
    {
        _completed = _collecting = 0;
        _next = _chunks = 0;
        _baseline = false;
    }
}
