using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.GameplayDataSystem;

public class DefinitionSet<T> where T : GameplayDefinition
{
    private readonly Dictionary<string, int> _byId;
    private readonly CatalogueSource? _source;
    private readonly Dictionary<string, CatalogueSource>? _sources;

    public IReadOnlyList<T> All { get; }

    internal DefinitionSet(T[] definitions, string file, IReadOnlyDictionary<string, CatalogueSource>? sources = null)
    {
        var owned = (T[])definitions.Clone();
        _byId = new Dictionary<string, int>(owned.Length, StringComparer.Ordinal);
        for (var index = 0; index < owned.Length; index++)
        {
            var definition = owned[index];
            if (string.IsNullOrWhiteSpace(definition.Id) || !_byId.TryAdd(definition.Id, index))
                throw new ArgumentException($"{file}: blank or duplicate Id '{definition.Id}'.");
        }
        All = Array.AsReadOnly(owned);
        if (sources != null) _sources = new Dictionary<string, CatalogueSource>(sources, StringComparer.Ordinal);
    }

    internal DefinitionSet(T[] definitions, CatalogueSource source) : this(definitions, source.UserPath)
    {
        _source = source;
    }

    public T GetById(string id) => _byId.TryGetValue(id, out var index) ? All[index] :
        throw new KeyNotFoundException($"Unknown {typeof(T).Name} '{id}'.");

    public bool TryGetById(string id, out T definition)
    {
        if (_byId.TryGetValue(id, out var index)) { definition = All[index]; return true; }
        definition = null!;
        return false;
    }

    public int GetIndexById(string id) => _byId.TryGetValue(id, out var index) ? index :
        throw new KeyNotFoundException($"Unknown {typeof(T).Name} '{id}'.");

    internal CatalogueSource? SourceFor(string id) => _byId.ContainsKey(id)
        ? _source ?? (_sources != null && _sources.TryGetValue(id, out var source) ? source : null)
        : null;
}
