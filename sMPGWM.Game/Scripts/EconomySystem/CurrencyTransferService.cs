using System;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EconomySystem;

public sealed class CurrencyTransferService(ItemStore store)
{
    public bool Transfer(CurrencyAccount source, CurrencyAccount destination, long amount)
    {
        if (store.Publishing || !TryPrepare(source, destination, amount, out var debit, out var credit)) return false;
        if (!EconomyTransaction.TryBegin(store, out var transaction)) return false;
        try
        {
            if (!transaction.TryInstall(null, debit, credit)) return false;
            transaction.Notify(static account => account.Publish(), source);
            transaction.Notify(static account => account.Publish(), destination);
            if (transaction.PublicationError != null) throw transaction.PublicationError;
            return true;
        }
        finally { transaction.Dispose(); }
    }

    internal static bool TryPrepare(CurrencyAccount source, CurrencyAccount destination, long amount,
        out PreparedAccountChange debit, out PreparedAccountChange credit)
    {
        debit = default;
        credit = default;
        if (ReferenceEquals(source, destination) || amount <= 0 || source.Balance < amount ||
            destination.Balance > long.MaxValue - amount || source.Revision >= long.MaxValue - 1 ||
            destination.Revision >= long.MaxValue - 1) return false;
        debit = new PreparedAccountChange(source, source.Balance - amount);
        credit = new PreparedAccountChange(destination, destination.Balance + amount);
        return true;
    }
}
