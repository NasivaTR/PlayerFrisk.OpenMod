using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using PlayerFrisk.OpenMod.Models;
using SDG.Unturned;

namespace PlayerFrisk.OpenMod.Patches
{
    internal sealed class PendingTransfer
    {
        public FriskSession Session { get; set; } = null!;
        public byte SourceX { get; set; }
        public byte SourceY { get; set; }
        public OriginSlot Origin { get; set; } = null!;
        public ushort ItemId { get; set; }
        public byte Amount { get; set; }
        public string ItemName { get; set; } = string.Empty;
    }

    [HarmonyPatch]
    internal static class FriskStoragePatches
    {
        internal static Func<ulong, FriskSession?>? SessionLookup;
        internal static Func<FriskSession, byte, byte, byte, byte, byte, byte, PendingTransfer?>? PrepareTakeItem;
        internal static Action<PendingTransfer>? CommitTakeItem;
        internal static Func<FriskSession, byte, byte, byte, bool>? TryPutItem;
        internal static Action<ulong>? NotifyStorageClosed;
        internal static Action<FriskSession, bool>? NotifyActionBlocked;

        internal static void Reset()
        {
            SessionLookup = null;
            PrepareTakeItem = null;
            CommitTakeItem = null;
            TryPutItem = null;
            NotifyStorageClosed = null;
            NotifyActionBlocked = null;
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.ReceiveDragItem))]
        private static bool PrefixReceiveDragItem(
            PlayerInventory __instance,
            byte page_0, byte x_0, byte y_0,
            byte page_1, byte x_1, byte y_1, byte rot_1,
            out PendingTransfer? __state)
        {
            __state = null;
            if (page_0 != PlayerInventory.STORAGE && page_1 != PlayerInventory.STORAGE)
            {
                return true;
            }

            FriskSession? session = SessionLookup?.Invoke(GetSteamId(__instance));
            if (session == null)
            {
                return true;
            }

            if (session.IsUpdating || (page_0 == PlayerInventory.STORAGE && page_1 == PlayerInventory.STORAGE))
            {
                return false;
            }

            if (page_0 != PlayerInventory.STORAGE && page_1 == PlayerInventory.STORAGE)
            {
                if (!session.CanPut)
                {
                    NotifyActionBlocked?.Invoke(session, false);
                    return false;
                }

                TryPutItem?.Invoke(session, page_0, x_0, y_0);
                return false;
            }

            if (!session.CanTake)
            {
                NotifyActionBlocked?.Invoke(session, true);
                return false;
            }

            __state = PrepareTakeItem?.Invoke(session, x_0, y_0, page_1, x_1, y_1, rot_1);
            return __state != null;
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.ReceiveDragItem))]
        private static void PostfixReceiveDragItem(PlayerInventory __instance, PendingTransfer? __state)
        {
            if (__state == null)
            {
                return;
            }

            // Commit removal on target only if Unturned actually moved the item out of virtual storage
            if (__state.Session.VirtualStorage.getIndex(__state.SourceX, __state.SourceY) == byte.MaxValue)
            {
                CommitTakeItem?.Invoke(__state);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.ReceiveSwapItem))]
        private static bool PrefixReceiveSwapItem(PlayerInventory __instance, byte page_0, byte page_1)
        {
            if (page_0 != PlayerInventory.STORAGE && page_1 != PlayerInventory.STORAGE)
            {
                return true;
            }

            return !IsInspectingInventory(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.ReceiveDropItem))]
        private static bool PrefixReceiveDropItem(PlayerInventory __instance, byte page)
        {
            return page != PlayerInventory.STORAGE || !IsInspectingInventory(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch(typeof(PlayerInventory), nameof(PlayerInventory.closeStorage))]
        private static void PostfixCloseStorage(PlayerInventory __instance)
        {
            ulong steamId = GetSteamId(__instance);
            FriskSession? session = SessionLookup?.Invoke(steamId);
            if (session == null || session.IsUpdating)
            {
                return;
            }

            NotifyStorageClosed?.Invoke(steamId);
        }

        [HarmonyPrefix]
        [HarmonyPatch(typeof(PlayerCrafting), nameof(PlayerCrafting.ReceiveStripAttachments))]
        private static bool PrefixStripAttachments(PlayerCrafting __instance, byte page)
        {
            return page != PlayerInventory.STORAGE || !IsInspecting(__instance.player);
        }

        internal static bool IsInspecting(Player? player)
        {
            return player != null && IsInspectingInventory(player.inventory);
        }

        private static bool IsInspectingInventory(PlayerInventory? inventory)
        {
            return SessionLookup?.Invoke(GetSteamId(inventory)) != null;
        }

        internal static void Attach()
        {
            ItemManager.onTakeItemRequested += OnTakeItemRequested;
        }

        internal static void Detach()
        {
            ItemManager.onTakeItemRequested -= OnTakeItemRequested;
        }

        // Ground pickups must never land in the virtual storage page (items would be destroyed).
        private static void OnTakeItemRequested(Player player, byte x, byte y, uint instanceID, byte to_x, byte to_y, byte to_rot, byte to_page, ItemData itemData, ref bool shouldAllow)
        {
            if (to_page == PlayerInventory.STORAGE && IsInspecting(player))
            {
                shouldAllow = false;
            }
        }

        private static ulong GetSteamId(PlayerInventory? inv)
        {
            return inv?.player?.channel?.owner?.playerID.steamID.m_SteamID ?? 0;
        }
    }

    [HarmonyPatch]
    internal static class CraftingGuardPatch
    {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(typeof(PlayerCrafting)))
            {
                if (method.Name == nameof(PlayerCrafting.ReceiveCraft))
                {
                    yield return method;
                }
            }
        }

        [HarmonyPrefix]
        private static bool Prefix(PlayerCrafting __instance)
        {
            return !FriskStoragePatches.IsInspecting(__instance.player);
        }
    }

    // Gun attachments and the housing planner read items straight from the storage page.
    [HarmonyPatch]
    internal static class ItemUseGuardPatch
    {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            // Compile-time checked: the build fails if the engine renames or removes any of these.
            yield return AccessTools.Method(typeof(UseableGun), nameof(UseableGun.ReceiveAttachSight));
            yield return AccessTools.Method(typeof(UseableGun), nameof(UseableGun.ReceiveAttachTactical));
            yield return AccessTools.Method(typeof(UseableGun), nameof(UseableGun.ReceiveAttachGrip));
            yield return AccessTools.Method(typeof(UseableGun), nameof(UseableGun.ReceiveAttachBarrel));
            yield return AccessTools.Method(typeof(UseableGun), nameof(UseableGun.ReceiveAttachMagazine));
            yield return AccessTools.Method(typeof(UseableHousingPlanner), nameof(UseableHousingPlanner.ReceivePlaceHousingItem));
        }

        [HarmonyPrefix]
        private static bool Prefix(Useable __instance)
        {
            return !FriskStoragePatches.IsInspecting(__instance.player);
        }
    }

    [HarmonyPatch]
    internal static class ClothingSwapGuardPatch
    {
        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapShirtRequest));
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapPantsRequest));
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapHatRequest));
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapBackpackRequest));
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapVestRequest));
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapMaskRequest));
            yield return AccessTools.Method(typeof(PlayerClothing), nameof(PlayerClothing.ReceiveSwapGlassesRequest));
        }

        [HarmonyPrefix]
        private static bool Prefix(PlayerClothing __instance, byte page)
        {
            return page != PlayerInventory.STORAGE || !FriskStoragePatches.IsInspecting(__instance.player);
        }
    }
}
