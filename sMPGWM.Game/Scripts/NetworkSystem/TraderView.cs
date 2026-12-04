using System.Collections.Generic;

namespace sMPGWM.Scripts.NetworkSystem;

public sealed class TraderView
{
    public long Station { get; }
    public long Token { get; }
    public long Revision { get; }
    public long Balance { get; }
    public long Capacity { get; }
    public IReadOnlyList<int> Definitions { get; }
    public IReadOnlyList<long> Stock { get; }
    internal TraderView(long station, long token, long revision, long balance, long capacity, int[] definitions, long[] stock)
    {
        Station = station; Token = token; Revision = revision; Balance = balance; Capacity = capacity;
        Definitions = System.Array.AsReadOnly(definitions); Stock = System.Array.AsReadOnly(stock);
    }
}
