using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EconomySystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly Dictionary<string, CurrencyAccount> _accounts = new(StringComparer.Ordinal);
    private readonly Dictionary<int, CurrencyAccount> _accountBindings = new();
    private readonly Dictionary<string, string> _reconnectIdentities = new(StringComparer.Ordinal);
    internal CurrencyAccount CreateTraderAccount(long startingBalance) => new(checked(++_nextAccountId), startingBalance);
    internal string ResolveLanAccount(string credential, out string issuedCredential)
    {
        if (credential.Length != 0)
        {
            if (!_reconnectIdentities.TryGetValue(credential, out var identity))
                throw new InvalidOperationException("Invalid reconnect credential.");
            issuedCredential = credential;
            return identity;
        }
        issuedCredential = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var created = "lan:" + Guid.NewGuid().ToString("N");
        _reconnectIdentities.Add(issuedCredential, created);
        return created;
    }
    private long _nextAccountId;
    public string EconomyWorldIdentity { get; private set; } = Guid.NewGuid().ToString("N");

    internal void EnrollPlayer(int peer, string verifiedIdentity)
    {
        if (!AuthoritativeItems || string.IsNullOrEmpty(verifiedIdentity))
            throw new InvalidOperationException("Account enrollment requires an authenticated host identity.");
        if (_accountBindings.TryGetValue(peer, out var bound))
        {
            if (_accounts.TryGetValue(verifiedIdentity, out var existing) && ReferenceEquals(bound, existing)) return;
            throw new InvalidOperationException("Peer is already bound to another account.");
        }
        if (!_accounts.TryGetValue(verifiedIdentity, out var account))
        {
            var loadout = Population?.PlayerLoadout(_spawnIndex) ?? Loadout;
            account = new CurrencyAccount(checked(++_nextAccountId), loadout?.StartingCurrency ?? 0);
            _accounts.Add(verifiedIdentity, account);
        }
        foreach (var binding in _accountBindings.Values)
            if (ReferenceEquals(binding, account)) throw new InvalidOperationException("Account already has a live session.");
        _accountBindings.Add(peer, account);
        _discoveryAccounts.Add(peer, verifiedIdentity);
        if (_players.TryGetValue(peer, out var player)) player.Account = account;
    }

    private IReadOnlyDictionary<string, (long Id, long Balance, long Revision, int Peer)> CaptureAccounts()
    {
        var saved = new Dictionary<string, (long, long, long, int)>(_accounts.Count, StringComparer.Ordinal);
        foreach (var (identity, account) in _accounts)
        {
            var peer = 0;
            foreach (var (id, bound) in _accountBindings)
                if (ReferenceEquals(bound, account) && _players.ContainsKey(id)) { peer = id; break; }
            saved.Add(identity, (account.RuntimeId, account.Balance, account.Revision, peer));
        }
        return saved;
    }

    private void RestoreAccounts(RestoredWorldState state, Dictionary<int, PlayerSession> players)
    {
        if (state.Accounts == null) return;
        // Keep account IDs stable for outstanding fines and projectiles still in flight.
        foreach (var (identity, saved) in state.Accounts)
        {
            var account = new CurrencyAccount(saved.Id, saved.Balance);
            account.Install(saved.Balance, saved.Revision);
            _accounts.Add(identity, account);
            _nextAccountId = Math.Max(_nextAccountId, saved.Id);
            if (saved.Peer == 0) continue;
            EnrollPlayer(saved.Peer, identity);
            players[saved.Peer].Account = account;
        }
    }

    private CurrencyAccount? AccountForPeer(int peer) => _accountBindings.GetValueOrDefault(peer);
    private void ReleaseAccountBinding(int peer) { _accountBindings.Remove(peer); _discoveryAccounts.Remove(peer); }
    private void ClearPlayerAccounts()
    {
        _reconnectIdentities.Clear();
        _accounts.Clear();
        _accountBindings.Clear();
        _discoveryAccounts.Clear();
        _nextAccountId = 0;
        EconomyWorldIdentity = Guid.NewGuid().ToString("N");
    }
}
