

using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public interface IItemTransfers
{
    TransferResult Validate(TransferRequest request, Action<IReadOnlyList<ItemEntity?>>? previewEquipment = null);
    TransferResult Transfer(TransferRequest request);
}
