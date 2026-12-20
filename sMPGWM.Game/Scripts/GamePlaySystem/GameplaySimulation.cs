using sMPGWM.Scripts.NetworkSystem;
using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Scripts.GamePlaySystem;

public sealed class GameplaySimulation : IDisposable
{
    private const int MaxTransfers = 32;
    private readonly GameWorld _world;
    private readonly AbilityRuntime _abilities;
    private readonly Queue<PendingEconomyCommand> _economyTransactions = new(MaxTransfers);
    private readonly PendingEconomyCommand[] _executingEconomyCommands = new PendingEconomyCommand[MaxTransfers];
    private readonly Queue<PendingTransfer> _transfers = new(MaxTransfers);
    private readonly PendingTransfer[] _completedTransfers = new PendingTransfer[MaxTransfers];
    private readonly TransferResult[] _transferResults = new TransferResult[MaxTransfers];
    private readonly (int Peer, long Request, AbilityActivationResult Result)[] _abilityResults = new (int, long, AbilityActivationResult)[AbilityCommandProcessor.Capacity];
    private readonly Action<int, long, AbilityActivationResult> _recordAbility;
    private int _completedAbilities;
    private bool _disposed;
    private bool _stepping;
    public AbilityCommandProcessor AbilityCommandProcessor { get; } = new();
    public long CompletedTick { get; private set; } = -1;
    internal long TransactionTick { get; private set; } = -1;
    public WeaponSystem.WeaponSimulation WeaponSimulation { get; }
    public ToolSystem.ToolSimulation ToolSimulation { get; }

    public GameplaySimulation(GameWorld world, AbilityRuntime abilities)
    {
        _world = world;
        WeaponSimulation = new(world, abilities);
        ToolSimulation = new(world);
        _abilities = abilities;
        abilities.Bind(world);
        _recordAbility = RecordAbility;
        if (world.IsRestored) CompletedTick = world.InitialCompletedTick;
    }

    public RestoredWorldState CaptureState(long completedTick, ItemHotbarSnapshot? localHotbar = null)
    {
        if (_disposed || _stepping || CompletedTick >= 0 && completedTick != CompletedTick)
            throw new InvalidOperationException("Capture requires a completed, idle simulation step.");
        return _world.CaptureState(completedTick, _abilities.CaptureSequence(), localHotbar);
    }

    internal bool QueueEconomyTransaction(PendingEconomyCommand transaction)
    {
        if (_disposed || _economyTransactions.Count >= MaxTransfers) return false;
        _economyTransactions.Enqueue(transaction);
        return true;
    }

    public bool QueueTransfer(int peer, string entity, long generation, TransferRequest request,
        Action<TransferResult> completed)
    {
        if (_disposed || _transfers.Count >= MaxTransfers) return false;
        _transfers.Enqueue(new PendingTransfer(peer, entity, generation, request, completed));
        return true;
    }

    public void Step(long tick, Func<int, bool> ready, Action<int, long, AbilityActivationResult> completed)
        => Step(new SimulationStep(tick), ready, completed);

    public void Step(SimulationStep step, Func<int, bool> ready, Action<int, long, AbilityActivationResult> completed)
    {
        var tick = step.Tick;
        if (_disposed) throw new ObjectDisposedException(nameof(GameplaySimulation));
        if (_stepping || tick <= CompletedTick) throw new InvalidOperationException("Gameplay ticks must advance exactly once.");
        _stepping = true;
        TransactionTick = tick;
        try
        {
            // Recycle only after publication so every death reaches a gameplay delta.
            if (tick % SimulationTiming.StepsPerNetworkTick == 1)
                _world.StepAgentSpawners(step.DeltaSeconds * SimulationTiming.StepsPerNetworkTick);
            _world.StepStationDocking(step);
            _world.StepTraders(tick);
            _world.StepCrafting(tick);
            var transactionCount = _economyTransactions.Count;
            for (var i = 0; i < transactionCount; i++) _executingEconomyCommands[i] = _economyTransactions.Dequeue();
            for (var i = 0; i < transactionCount; i++)
            {
                var command = _executingEconomyCommands[i];
                _executingEconomyCommands[i] = default;
                command.Execute();
            }
            var count = _transfers.Count;
            for (var i = 0; i < count; i++)
            {
                var command = _transfers.Dequeue();
                var result = TransferResult.InvalidSession;
                if (ready(command.Peer) && _world.Players.TryGetValue(command.Peer, out var player) &&
                    player.ControlGeneration == command.Generation &&
                    (player.ControlledShip?.EntityId ?? "") == command.Entity)
                    result = player.Transfer(command.Request, tick);
                _completedTransfers[i] = command;
                _transferResults[i] = result;
            }
            foreach (var ship in _world.Ships)
            {
                ship.ShipRuntime.ShipEffectState.Runtime = _abilities;
                ship.CommitConfiguration(step);
                ship.ControllingPlayer?.ApplyWeaponRequests(tick);
            }
            _completedAbilities = 0;
            _world.StepOrbs(_abilities, tick);
            AbilityCommandProcessor.Step(tick, _world, _abilities, ready, _recordAbility);
            ToolSimulation.PrepareEnergy(tick, ready);
            foreach (var ship in _world.Ships)
            {
                ship.AdvanceResources(step);
            }
            _world.ShipNeighbours.Rebuild(_world);
            foreach (var ship in _world.Ships)
                if (_world.AuthoritativeItems && ship.ControllingPlayer == null) ship.Agent?.Step(_world, _abilities, tick);
            WeaponSimulation.MaintainReloads(tick);
            foreach (var player in _world.Participants)
                if (ready(player.ControllingPeerId)) player.ControlledShip?.Simulate(step);
            foreach (var ship in _world.Ships)
                if (_world.AuthoritativeItems && ship.ControllingPlayer == null && ship.Agent != null && _world.AreAsteroidsReadyAt(ship.Position)) ship.Simulate(step);
            _world.StepCelestialAreas(_abilities, step);
            AreaEffectSimulation.StepTemporary(_world, _abilities, tick);
            _world.StepSpaceStations(step);
            WeaponSimulation.Step(tick, ready);
            ToolSimulation.Step(tick, ready);
            _world.StepAsteroids(tick);
            _world.StepLoot(step.DeltaSeconds, ready);
            _world.StepPlayerRespawns(tick, ready);
            CompletedTick = tick;
            for (var i = 0; i < count; i++)
            {
                var command = _completedTransfers[i];
                _completedTransfers[i] = default;
                command.Completed(_transferResults[i]);
            }
            for (var i = 0; i < _completedAbilities; i++)
            {
                var result = _abilityResults[i];
                completed(result.Peer, result.Request, result.Result);
            }
        }
        finally
        {
            Array.Clear(_executingEconomyCommands);
            _stepping = false;
        }
    }

    private void RecordAbility(int peer, long request, AbilityActivationResult result) =>
        _abilityResults[_completedAbilities++] = (peer, request, result);

    public void RemovePeer(int peer)
    {
        AbilityCommandProcessor.RemovePeer(peer);
        if (_world.Players.TryGetValue(peer, out var owner)) owner.ClearWeaponRequests();
        for (var i = 0; i < _executingEconomyCommands.Length; i++)
            if (_executingEconomyCommands[i].Peer == peer) _executingEconomyCommands[i] = default;
        var economyCount = _economyTransactions.Count;
        for (var i = 0; i < economyCount; i++)
        {
            var transaction = _economyTransactions.Dequeue();
            if (transaction.Peer != peer) _economyTransactions.Enqueue(transaction);
        }
        var count = _transfers.Count;
        for (var i = 0; i < count; i++)
        {
            var command = _transfers.Dequeue();
            if (command.Peer != peer) _transfers.Enqueue(command);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _world.ReleaseCelestialAreaSimulation();
        _transfers.Clear();
        _economyTransactions.Clear();
        Array.Clear(_executingEconomyCommands);
        Array.Clear(_completedTransfers);
        AbilityCommandProcessor.Clear();
        WeaponSimulation.Dispose();
        ToolSimulation.Dispose();
    }

    private readonly record struct PendingTransfer(int Peer, string Entity, long Generation,
        TransferRequest Request, Action<TransferResult> Completed);
}

