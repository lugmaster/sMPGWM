namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct BehaviourInstance(string DefinitionId, long RuntimeId, long Deadline)
{
    public BehaviourSource Source { get; init; }
    public bool IsSourceBound => Source.Kind != BehaviourSourceKind.None;
    public bool HasValidLifetime => Source.IsValid && (IsSourceBound ? Deadline == 0 : Deadline > 0);
}
