using System;
using System.Collections.Generic;
using SDG.Unturned;

namespace PlayerFrisk.OpenMod.Models
{
    public sealed class FriskSettings
    {
        public bool DebugMode { get; set; } = false;
        public bool WriteSearchLogs { get; set; }
        public bool LogTakenItems { get; set; } = true;
        public bool LogPlacedItems { get; set; } = true;
        public bool EnableWebhook { get; set; }
        public string WebhookUrl { get; set; } = string.Empty;
        public bool WarnTarget { get; set; } = true;
        public bool PoliceAlerts { get; set; } = true;
        public bool StaffAlerts { get; set; } = true;
        public bool IncludeLocationInAlerts { get; set; } = true;
        public bool CrouchSurrenderShortcut { get; set; } = true;
        public bool CheckCuffs { get; set; } = true;
        public bool CheckSurrender { get; set; } = true;
        public float ReachMeters { get; set; } = 2.5f;
        public int SearchDelaySeconds { get; set; } = 3;
        public bool AllowTakeItems { get; set; } = true;
        public bool AllowPutItems { get; set; }
        public byte PanelColumns { get; set; } = 8;
        public byte PanelRows { get; set; } = 40;
        public List<byte> InventorySections { get; set; } = new List<byte> { 0, 1, 2, 5, 6, 4, 3 };
        public string ItemFilterMode { get; set; } = "None";
        public HashSet<ushort> ItemFilterIds { get; set; } = new HashSet<ushort>();
        public HashSet<EItemType> ItemFilterTypes { get; set; } = new HashSet<EItemType>();
        public string PolicePermission { get; set; } = "playerfrisk.police";
        public string StaffPermission { get; set; } = "playerfrisk.staff";
        public string ItemAccessPermission { get; set; } = "playerfrisk.items";
        public string HiddenItemsPermission { get; set; } = "playerfrisk.hidden";
        public string ChatIcon { get; set; } = "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f50d.png";
        public string PoliceIcon { get; set; } = "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png";
        public string StaffIcon { get; set; } = "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png";
    }

    public sealed class OriginSlot
    {
        public byte Page { get; set; }
        public ItemJar TargetJar { get; set; } = null!;
    }

    public sealed class FriskRequest
    {
        public ulong RequesterId { get; set; }
        public ulong TargetId { get; set; }
        public DateTime CreatedUtc { get; set; }
    }

    public sealed class FriskSession
    {
        public ulong ViewerId { get; set; }
        public ulong TargetId { get; set; }
        public Player Viewer { get; set; } = null!;
        public Player Target { get; set; } = null!;
        public Items VirtualStorage { get; set; } = null!;
        public bool CanTake { get; set; }
        public bool CanPut { get; set; }
        public bool IsConsent { get; set; }
        public bool IsAdminSilent { get; set; }
        public bool CanBypassFilter { get; set; }
        public bool IsUpdating { get; set; }
        public bool RefreshQueued { get; set; }
        public DateTime NextBlockNoticeUtc { get; set; }
        public Dictionary<ItemJar, OriginSlot> JarMap { get; } = new Dictionary<ItemJar, OriginSlot>();
        public InventoryAdded? OnTargetAdded { get; set; }
        public InventoryRemoved? OnTargetRemoved { get; set; }
        public InventoryUpdated? OnTargetUpdated { get; set; }
        public InventoryResized? OnTargetResized { get; set; }
    }
}
