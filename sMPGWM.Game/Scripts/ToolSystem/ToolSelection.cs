using System;

namespace sMPGWM.Scripts.ToolSystem;

[Flags]
public enum ToolSelection : byte
{
    None = 0,
    Mining = 1,
    Repair = 2,
    Both = Mining | Repair
}
