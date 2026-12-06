using System;

namespace sMPGWM.Scripts.EconomySystem;

internal readonly struct PreparedAccountChange
{
    private readonly CurrencyAccount? _account;
    private readonly long _beforeBalance, _beforeRevision, _balance;
    internal bool HasChange => _account != null;

    internal PreparedAccountChange(CurrencyAccount account, long balance)
    {
        if (balance < 0 || account.Revision >= long.MaxValue - 1) throw new OverflowException();
        _account = account;
        _beforeBalance = account.Balance;
        _beforeRevision = account.Revision;
        _balance = balance;
    }

    internal void Install() => _account?.Install(_balance, _beforeRevision + 1);
    internal void Rollback() => _account?.Install(_beforeBalance, _beforeRevision);
}
