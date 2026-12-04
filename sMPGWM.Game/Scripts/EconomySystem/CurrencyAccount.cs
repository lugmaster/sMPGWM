using System;

namespace sMPGWM.Scripts.EconomySystem;

public sealed class CurrencyAccount
{
    public long RuntimeId { get; }
    public long Balance { get; private set; }
    public long Revision { get; private set; }
    public event Action? Changed;

    public CurrencyAccount(long runtimeId, long startingBalance)
    {
        if (runtimeId is <= 0 or long.MaxValue || startingBalance < 0) throw new ArgumentOutOfRangeException(nameof(runtimeId));
        RuntimeId = runtimeId;
        Balance = startingBalance;
    }

    public bool CanApply(long balance, long revision) => balance >= 0 && revision >= Revision && revision < long.MaxValue &&
        (revision != Revision || balance == Balance);

    internal void InstallReplica(long balance, long revision) => Install(balance, revision);

    internal void Install(long balance, long revision)
    {
        Balance = balance;
        Revision = revision;
    }

    internal void Publish() => Changed?.Invoke();
}
