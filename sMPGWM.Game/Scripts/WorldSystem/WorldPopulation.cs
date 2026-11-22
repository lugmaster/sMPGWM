using System;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class WorldPopulation
{
    private readonly GameWorld _world;
    private readonly ILoadout[] _playerLoadouts;
    private readonly ILoadout[] _agentLoadouts;
    private bool _agentsActivated;
    public WorldPopulationDefinition Definition { get; }

    internal WorldPopulation(GameWorld world, WorldPopulationDefinition definition)
    {
        _world = world;
        Definition = definition;
        _playerLoadouts = new ILoadout[definition.Players.Count];
        _agentLoadouts = new ILoadout[definition.Agents.Count];
        for (var i = 0; i < _playerLoadouts.Length; i++)
        {
            var player = definition.Players[i];
            _playerLoadouts[i] = CreateLoadout(player.LoadoutId);
        }
        for (var i = 0; i < _agentLoadouts.Length; i++)
        {
            var agent = definition.Agents[i];
            _ = GameplayDefinitions.Current.Ships.GetById(agent.ShipId);
            _agentLoadouts[i] = CreateLoadout(agent.LoadoutId);
        }
    }

    private static ILoadout CreateLoadout(string loadoutId)
    {
        var loadout = new DefinitionLoadout(loadoutId);
        loadout.ValidateDefinitions(GameplayDefinitions.Current.Items);
        return loadout;
    }

    internal ShipSpawnRecord CreatePlayer(int peer, PlayerStartupData startup, int index)
    {
        var spawner = Definition.Players[index % Definition.Players.Count];
        return NewWorldState.CreatePlayer(peer, startup, index / Definition.Players.Count, spawner);
    }

    internal ILoadout PlayerLoadout(int index) => _playerLoadouts[index % _playerLoadouts.Length];

    public void ActivateAgentSpawners()
    {
        if (!_world.AuthoritativeItems || _world.IsRestored || !ReferenceEquals(_world.Population, this))
            throw new InvalidOperationException("Only a new authoritative world can activate its population spawners.");
        if (_agentsActivated) return;
        for (var i = 0; i < Definition.Agents.Count; i++)
        {
            var definition = Definition.Agents[i];
            var spawner = i == 0 ? _world.AgentSpawner : _world.AddAgentSpawner();
            spawner.MaximumSpawnAmount = definition.MaximumPopulation;
            spawner.SpawnInterval = definition.IntervalMs;
            spawner.Radius = definition.Radius;
            spawner.Request = new HostileSpawnRequest(definition.ShipId, definition.Position,
                definition.Rotation, definition.Faction, _agentLoadouts[i]) { SquadId = definition.SquadId };
        }
        _agentsActivated = true;
    }

    public static Task<AsteroidFieldLayout> GenerateAsteroidsAsync(WorldPopulationDefinition definition,
        AsteroidCatalogue catalogue, long nextInstanceId, Func<Task> yieldToFrame, CancellationToken cancellation = default) =>
        AsteroidFieldGenerator.GenerateAsync(catalogue, definition.Seed, CreateAsteroidRequests(definition.Asteroids, catalogue),
            nextInstanceId, yieldToFrame, cancellation);

    internal static AsteroidFieldRequest[] CreateAsteroidRequests(
        System.Collections.Generic.IReadOnlyList<AsteroidSpawnerDefinition> spawners, AsteroidCatalogue catalogue)
    {
        var requests = new AsteroidFieldRequest[spawners.Count];
        for (var i = 0; i < requests.Length; i++)
        {
            var spawner = spawners[i];
            requests[i] = new AsteroidFieldRequest(spawner.FieldId,
                FindAsteroidPreset(catalogue, spawner.PresetId).CatalogueIndex, spawner.Position);
        }
        return requests;
    }

    internal static AsteroidFieldDefinition FindAsteroidPreset(AsteroidCatalogue catalogue, string id)
    {
        foreach (var field in catalogue.Fields)
            if (field.Id == id) return field;
        throw new ArgumentException($"Unknown asteroid field preset '{id}'.");
    }
}
