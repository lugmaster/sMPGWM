namespace sMPGWM.Scripts.AbilitySystem;

public readonly record struct BehaviourSource(BehaviourSourceKind Kind, long Index)
{
    public static BehaviourSource Area(int index) => new(BehaviourSourceKind.Area, index);
    public bool IsValid => Kind switch
    {
        BehaviourSourceKind.None => Index == 0,
        BehaviourSourceKind.Area => Index is > 0 and <= int.MaxValue,
        BehaviourSourceKind.Cloud => Index is > 0 and < long.MaxValue,
        _ => false
    };
}
