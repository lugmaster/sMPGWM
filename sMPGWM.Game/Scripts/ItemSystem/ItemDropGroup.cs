using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem;

public sealed record ItemDropGroup(string? DropTexturePath, IReadOnlyList<ItemDropMember> Members);
