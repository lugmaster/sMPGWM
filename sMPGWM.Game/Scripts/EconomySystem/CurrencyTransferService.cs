using System;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EconomySystem;

public sealed class CurrencyTransferService(ItemStore store)
{
    public bool Transfer(CurrencyAccount source, CurrencyAccount destination, long amount)
    {
        if (store.Publishing || !TryPrepare(source, destination, amount, out var transfer)) return false;
        if (!store.TryEnterAggregateMutation()) return false;
        try
        {
            transfer.Install();
            try { source.Publish(); }
            finally { destination.Publish(); }
            return true;
        }
        finally { store.ExitAggregateMutation(); }
    }

    internal static bool TryPrepare(CurrencyAccount source, CurrencyAccount destination, long amount,
        out PreparedTransfer transfer)
    {
        transfer = default;
        if (ReferenceEquals(source, destination) || amount <= 0 || source.Balance < amount ||
            destination.Balance > long.MaxValue - amount || source.Revision >= long.MaxValue - 1 ||
            destination.Revision >= long.MaxValue - 1) return false;
        transfer = new PreparedTransfer(source, destination, amount);
        return true;
    }

    internal readonly struct PreparedTransfer
    {
        private readonly CurrencyAccount _source;
        private readonly CurrencyAccount _destination;
        private readonly long _sourceBalance, _destinationBalance, _sourceRevision, _destinationRevision, _amount;

        internal PreparedTransfer(CurrencyAccount source, CurrencyAccount destination, long amount)
        {
            _source = source; _destination = destination; _amount = amount;
            _sourceBalance = source.Balance; _destinationBalance = destination.Balance;
            _sourceRevision = source.Revision; _destinationRevision = destination.Revision;
        }

        internal void Install()
        {
            _source.Install(_sourceBalance - _amount, _sourceRevision + 1);
            _destination.Install(_destinationBalance + _amount, _destinationRevision + 1);
        }

        internal void Rollback()
        {
            _source.Install(_sourceBalance, _sourceRevision);
            _destination.Install(_destinationBalance, _destinationRevision);
        }
    }
}
