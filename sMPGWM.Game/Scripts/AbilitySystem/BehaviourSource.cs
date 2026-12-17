namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct BehaviourSource(BehaviourSourceKind Kind, int Index)
{
    public static BehaviourSource Area(int index) => new(BehaviourSourceKind.Area, index);
    public bool IsValid => Kind == BehaviourSourceKind.None ? Index == 0 : Kind is BehaviourSourceKind.Area or BehaviourSourceKind.Cloud && Index > 0;
}
