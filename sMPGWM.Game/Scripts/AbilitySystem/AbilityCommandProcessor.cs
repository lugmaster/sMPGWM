using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class AbilityCommandProcessor
{
    internal const int Capacity = 32;
    private readonly Queue<(int Peer, long Request, string Caster, long Generation, string Target, string Ability, AbilitySource Source, Vector2? Destination)> _queue = new(Capacity);
    public int Count => _queue.Count;
    public void Clear() => _queue.Clear();
    public void RemovePeer(int peer)
    {
        var count = _queue.Count;
        for (var i = 0; i < count; i++)
        {
            var command = _queue.Dequeue();
            if (command.Peer != peer) _queue.Enqueue(command);
        }
    }
    public void Enqueue((int Peer, long Request, string Caster, long Generation, string Target, string Ability, AbilitySource Source) command,
        Vector2? destination = null)
    {
        if (_queue.Count >= Capacity) throw new InvalidOperationException("Ability queue is full.");
        _queue.Enqueue((command.Peer, command.Request, command.Caster, command.Generation, command.Target,
            command.Ability, command.Source, destination));
    }
    public void Step(long tick, GameWorld world, AbilityRuntime abilities,
        Func<int, bool> isReady,
        Action<int, long, AbilityActivationResult> complete)
    {
        var count = _queue.Count;
        for (var i = 0; i < count; i++)
        {
            if (!_queue.TryDequeue(out var request)) break;
            var result = AbilityActivationResult.Accepted;
            if (!isReady(request.Peer) || !world.Players.TryGetValue(request.Peer, out var player) ||
                player.ControlledShip?.EntityId != request.Caster || player.ControlGeneration != request.Generation)
                result = AbilityActivationResult.CasterChanged;
            else
            {
                world.Entities.TryGetValue(request.Target, out var target);
                result = player.ControlledShip.RequestAbility(abilities, request.Ability, request.Source, target, tick, world, request.Destination);
            }
            complete(request.Peer, request.Request, result);
        }
    }
}
