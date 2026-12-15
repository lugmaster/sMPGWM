using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.UiSystem.Items;

internal readonly record struct ShipStatRow(string Section, string Label, string Value, bool Available,
    string Id, string Unit, ShipStat? Stat = null, ItemEntity? Item = null, double BaseValue = 0);
