using HarmonyLib;

namespace Chemistry
{
    /// <summary>把仪器图标作为电池槽的拖放目标，并复用原版的物品转移流程。</summary>
    [HarmonyPatch(typeof(GameItem), nameof(GameItem.MayHaveValidInventorySlot))]
    internal static class DirectEquipmentBatteryDropAvailability
    {
        private static bool Prefix(GameItem __instance, GameItem item, ref bool __result)
        {
            if (!LabEquipmentPanel.TryGetDirectBatterySlot(__instance, item, create: false, out _))
                return true;

            __result = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(GameItem), nameof(GameItem.TryFindOneValidInventorySlot))]
    internal static class DirectEquipmentBatteryDropSlot
    {
        private static bool Prefix(GameItem __instance, GameItem item, ref SlotMarker __result)
        {
            if (!LabEquipmentPanel.TryGetDirectBatterySlot(__instance, item, create: true, out GameSlotInventory slot))
                return true;

            __result = slot.TryFindOneValidInventorySlot(item);
            return false;
        }
    }
}
