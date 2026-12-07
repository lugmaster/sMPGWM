using System;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class StationRequestHistory<T> where T : struct, IEquatable<T>
{
    internal long HighWater;
    internal long OpenGeneration;
    internal T Command;
    internal bool Completed;
    internal bool Succeeded;
    internal string Result = "";

    internal StationRequestAdmission Admit(long request, T command)
    {
        if (request <= HighWater)
            return !command.Equals(Command) ? StationRequestAdmission.Conflict :
                Completed ? StationRequestAdmission.Replay : StationRequestAdmission.Ignore;
        if (!Completed && HighWater != 0) return StationRequestAdmission.Pending;
        HighWater = request;
        Command = command;
        Completed = false;
        Succeeded = false;
        return StationRequestAdmission.Accepted;
    }
}
