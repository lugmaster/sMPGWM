using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    internal const int MaximumAreas = 64;
    internal readonly List<TemporaryArea> Areas = new(MaximumAreas);
    internal bool CanCreateArea => AuthoritativeItems && Areas.Count < MaximumAreas;
    internal long AreaRevision { get; private set; }
    private AreaOverlay? _areaOverlay;

    internal void CreateArea(CreateAreaEffect effect, Vector2 point, ShipController caster, long identity,
        long tick, GameplayCatalogues data, TargetCategories affectedTargets, EffectSource sourceId = EffectSource.None,
        AbilityDefinition? ability = null)
    {
        var radius = (float)data.Targeting.GetById(effect.TargetingId).Radius!.Value;
        Areas.Add(new(identity, data.Effects.GetIndexById(effect.Id), point, radius,
            checked(tick + SimulationTiming.MillisecondsToTicks(effect.DurationMs)), caster.ShipRuntime.FactionId, caster.EntityId,
            affectedTargets) { SourceId = sourceId, Ability = ability });
        AreasChanged();
    }

    internal void AreasChanged()
    {
        AreaRevision++;
        RedrawAreas();
    }

    internal void ReplaceAreas(ReadOnlySpan<TemporaryArea> areas, ReadOnlySpan<DeployedOrb> orbs, long revision)
    {
        Areas.Clear();
        Areas.AddRange(areas);
        var refreshOrbs = Orbs.Count != 0 || !orbs.IsEmpty;
        Orbs.Clear();
        Orbs.AddRange(orbs);
        AreaRevision = revision;
        RedrawAreas();
        if (refreshOrbs) OrbsChanged?.Invoke();
    }

    private void RedrawAreas()
    {
        if (_areaOverlay == null && Areas.Count > 0)
        {
            _areaOverlay = new AreaOverlay(Areas);
            AddChild(_areaOverlay);
        }
        if (IsInstanceValid(_areaOverlay)) _areaOverlay!.QueueRedraw();
    }
}
