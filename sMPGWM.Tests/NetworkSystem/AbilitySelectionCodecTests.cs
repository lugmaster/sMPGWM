using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.NetworkSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class AbilitySelectionCodecTests
{
    [Test]
    public void RoundTripPreservesSourceSelectorsAndEmptySelection()
    {
        AbilitySelectionEntry[] entries =
        [
            new("shieldCapacityBoost", AbilitySourceKind.Equipment, "shield_generator"),
            new("shieldCapacityBoost", AbilitySourceKind.Grant, "pilot"),
            new("revive", AbilitySourceKind.AllShips, ""),
            new("heal", AbilitySourceKind.Consumable, "heal-mock-item")
        ];
        using var rows = AbilitySelectionCodec.Encode(entries);
        Assert.That(AbilitySelectionCodec.TryDecode(rows, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(entries));
        using var empty = new Array();
        Assert.That(AbilitySelectionCodec.TryDecode(empty, out decoded), Is.True);
        Assert.That(decoded, Is.Empty);
    }

    [TestCase("scalar")]
    [TestCase("extra field")]
    [TestCase("kind overflow")]
    [TestCase("unknown kind")]
    [TestCase("empty slot")]
    [TestCase("named global")]
    [TestCase("oversized id")]
    [TestCase("too many")]
    public void MalformedPlayerSelectionIsRejected(string fault)
    {
        using var row = new Array { "shieldCapacityBoost", (int)AbilitySourceKind.Equipment, "shield_generator" };
        using var rows = new Array { row };
        switch (fault)
        {
            case "scalar": rows[0] = 1; break;
            case "extra field": row.Add(1); break;
            case "kind overflow": row[1] = (long)uint.MaxValue + 1; break;
            case "unknown kind": row[1] = -1; break;
            case "empty slot": row[2] = ""; break;
            case "named global": row[1] = (int)AbilitySourceKind.AllShips; break;
            case "oversized id": row[0] = new string('x', 65); break;
            case "too many": for (var i = 0; i < 10; i++) rows.Add(row); break;
        }
        Assert.That(AbilitySelectionCodec.TryDecode(rows, out var entries), Is.False);
        Assert.That(entries, Is.Empty);
    }
}
