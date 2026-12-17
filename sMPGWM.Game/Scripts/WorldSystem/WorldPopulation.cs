using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class WorldPopulation
{
    private readonly ILoadout[] _playerLoadouts;
    public WorldPopulationDefinition Definition { get; }

    internal WorldPopulation(WorldPopulationDefinition definition)
    {
        Definition = definition;
        _playerLoadouts = new ILoadout[definition.Players.Count];
        for (var i = 0; i < _playerLoadouts.Length; i++)
        {
            var player = definition.Players[i];
            _playerLoadouts[i] = CreateLoadout(player.LoadoutId);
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
}
