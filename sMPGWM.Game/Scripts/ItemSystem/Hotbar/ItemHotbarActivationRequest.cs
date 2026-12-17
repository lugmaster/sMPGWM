namespace sMPGWM.Scripts.ItemSystem.Hotbar;

public sealed record ItemHotbarActivationRequest(int Position, HotbarBinding Binding, string DefinitionId, long? Quantity);
