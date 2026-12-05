using System;
using System.Collections.Generic;
namespace sMPGWM.Scripts.AsteroidSystem;
public sealed class AsteroidFieldArrangementBank
{
    public int FieldId { get; }
    public IReadOnlyList<IReadOnlyList<AsteroidInstanceRecord>> Variants { get; }
    private readonly AsteroidInstanceRecord[][] _records;
    private readonly int[] _cycle;
    internal AsteroidFieldArrangementBank(int fieldId, AsteroidInstanceRecord[][] variants, ulong seed)
    {
        if (variants.Length == 0) throw new ArgumentException("An arrangement bank requires variants.");
        for (var variant = 0; variant < variants.Length; variant++)
        {
            if (variants[variant].Length != variants[0].Length) throw new ArgumentException("Arrangement counts differ.");
            for (var slot = 0; slot < variants[variant].Length; slot++)
                if (variants[variant][slot].FieldId != fieldId ||
                    variants[variant][slot].InstanceId != variants[0][slot].InstanceId)
                    throw new ArgumentException("Arrangement variants must retain field and slot identity.");
        }
        FieldId = fieldId;
        _records = new AsteroidInstanceRecord[variants.Length][];
        var views = new IReadOnlyList<AsteroidInstanceRecord>[variants.Length];
        for (var i = 0; i < variants.Length; i++)
        {
            _records[i] = (AsteroidInstanceRecord[])variants[i].Clone();
            views[i] = Array.AsReadOnly(_records[i]);
        }
        Variants = Array.AsReadOnly(views);
        _cycle = new int[variants.Length];
        for (var i = 0; i < _cycle.Length; i++) _cycle[i] = i;
        var random = new AsteroidRandom(AsteroidSeed.Derive(seed, fieldId, 0, 5));
        for (var i = _cycle.Length - 1; i > 0; i--)
        {
            var other = random.Integer(i + 1);
            (_cycle[i], _cycle[other]) = (_cycle[other], _cycle[i]);
        }
    }
    internal AsteroidInstanceRecord[] GetRecords(int variant) => _records[variant];

    public int NextVariant(int current)
    {
        if (Variants.Count < 2) throw new InvalidOperationException("Regeneration requires at least two arrangements.");
        for (var i = 0; i < _cycle.Length; i++)
            if (_cycle[i] == current) return _cycle[(i + 1) % _cycle.Length];
        throw new ArgumentOutOfRangeException(nameof(current));
    }
}
