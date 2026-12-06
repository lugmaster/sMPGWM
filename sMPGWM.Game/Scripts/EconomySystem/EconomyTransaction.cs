using System;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EconomySystem;

internal ref struct EconomyTransaction
{
    private ItemStore? _store;
    internal Exception? PublicationError { get; private set; }

    internal static bool TryBegin(ItemStore store, out EconomyTransaction transaction)
    {
        transaction = default;
        if (!store.TryEnterAggregateMutation()) return false;
        transaction._store = store;
        return true;
    }

    internal bool TryInstall(ItemStore.PreparedItemChange? items, PreparedAccountChange first = default,
        PreparedAccountChange second = default, Action<int>? installationStage = null)
    {
        try
        {
            items?.Install();
            // TEST-SUPPORT: ECONOMY-INSTALL-ITEMS-1
            // Tests: sMPGWM.Tests.CraftingSystem.CraftingServiceTests
            // Tests: sMPGWM.Tests.EconomySystem.TradingServiceTests
            installationStage?.Invoke(1);
            first.Install();
            // TEST-SUPPORT: ECONOMY-INSTALL-FIRST-ACCOUNT-1
            // Tests: sMPGWM.Tests.CraftingSystem.CraftingServiceTests
            // Tests: sMPGWM.Tests.EconomySystem.TradingServiceTests
            if (first.HasChange) installationStage?.Invoke(2);
            second.Install();
            // TEST-SUPPORT: ECONOMY-INSTALL-SECOND-ACCOUNT-1
            // Tests: sMPGWM.Tests.EconomySystem.TradingServiceTests
            if (second.HasChange) installationStage?.Invoke(3);
            return true;
        }
        catch
        {
            second.Rollback();
            first.Rollback();
            items?.Rollback();
            return false;
        }
    }

    internal void Notify(Action? notification)
    {
        try { notification?.Invoke(); }
        catch (Exception exception) { PublicationError ??= exception; }
    }

    internal void Notify<T>(Action<T>? notification, T value)
    {
        try { notification?.Invoke(value); }
        catch (Exception exception) { PublicationError ??= exception; }
    }

    public void Dispose()
    {
        _store?.ExitAggregateMutation();
        _store = null;
    }
}
