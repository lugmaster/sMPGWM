using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public readonly record struct WeaponGroupBinding(int Slot, ItemEntityId Item, bool Primary, bool Secondary)
{
    internal byte Mask => (byte)((Primary ? 1 : 0) | (Secondary ? 2 : 0));
}
