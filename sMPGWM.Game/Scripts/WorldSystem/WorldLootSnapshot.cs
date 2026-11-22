using Godot;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.WorldSystem;

public readonly record struct WorldLootSnapshot(long Id, ItemContainerState Items, Vector2 Position, Vector2 Drift, long Revision);
