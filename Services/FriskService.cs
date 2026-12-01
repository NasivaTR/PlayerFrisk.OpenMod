using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using OpenMod.API.Ioc;
using OpenMod.API.Permissions;
using OpenMod.Unturned.Users;
using PlayerFrisk.OpenMod.Models;
using PlayerFrisk.OpenMod.Patches;
using SDG.Unturned;
using Steamworks;
using UnityEngine;

namespace PlayerFrisk.OpenMod.Services
{
    [Service]
    public interface IFriskService
    {
        Task TryFriskLookTargetAsync(UnturnedUser viewer, bool suppressNoTargetMessage = false);
        Task TryGestureFriskAsync(ulong viewerId);
        Task SendFriskRequestAsync(UnturnedUser viewer, UnturnedUser target);
        Task AcceptFriskRequestAsync(UnturnedUser target);
        Task DenyFriskRequestAsync(UnturnedUser target);
        Task TryFriskSpecificAsync(UnturnedUser viewer, UnturnedUser target, bool silentAdmin);
        Task NotifyFriskPlayerNotFoundAsync(UnturnedUser viewer, string query);
        Task NotifyAdminUsageAsync(UnturnedUser viewer);
        Task NotifyPlayerNotFoundAsync(UnturnedUser viewer, string query);
        void HandlePlayerDisconnected(ulong steamId);
        void HandlePlayerDied(ulong steamId);
        void Shutdown();
    }

    [PluginServiceImplementation(Lifetime = ServiceLifetime.Singleton)]
    public sealed class FriskService : IFriskService, IDisposable
    {
        private static readonly int LineOfSightMask =
            RayMasks.PLAYER | RayMasks.STRUCTURE | RayMasks.BARRICADE | RayMasks.LARGE |
            RayMasks.MEDIUM | RayMasks.GROUND | RayMasks.ENVIRONMENT | RayMasks.VEHICLE;

        private static readonly Dictionary<string, byte> PageMap = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase)
        {
            ["PRIMARY"] = 0,
            ["SECONDARY"] = 1,
            ["SLOTS"] = PlayerInventory.SLOTS,
            ["BACKPACK"] = PlayerInventory.BACKPACK,
            ["VEST"] = PlayerInventory.VEST,
            ["SHIRT"] = PlayerInventory.SHIRT,
            ["PANTS"] = PlayerInventory.PANTS
        };

        private static readonly byte[] EmptyState = Array.Empty<byte>();
        private static readonly RaycastHit[] RaycastBuffer = new RaycastHit[32];
        private static readonly IComparer<RaycastHit> RaycastHitComparer = Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

        private const string CheckPermission = "playerfrisk.check";
        private const string OpenModCheckCommandPermission = "PlayerFrisk.OpenMod:commands.frisk";
        private const string AdminPermission = "playerfrisk.admin";
        private const string OpenModAdminCommandPermission = "PlayerFrisk.OpenMod:commands.friskadmin";
        private const double RequestTimeoutSeconds = 30.0;

        private readonly IConfiguration _configuration;
        private readonly IStringLocalizer _localizer;
        private readonly ILogger<FriskService> _logger;
        private readonly IPermissionChecker _permissionChecker;
        private readonly IUnturnedUserDirectory _userDirectory;

        private readonly ConcurrentDictionary<ulong, FriskSession> _sessionsByViewer = new ConcurrentDictionary<ulong, FriskSession>();
        private readonly ConcurrentDictionary<ulong, ulong> _viewerByTarget = new ConcurrentDictionary<ulong, ulong>();
        private readonly ConcurrentDictionary<ulong, byte> _openingViewers = new ConcurrentDictionary<ulong, byte>();
        private readonly ConcurrentDictionary<ulong, DateTime> _lastCheckByViewer = new ConcurrentDictionary<ulong, DateTime>();
        private readonly ConcurrentDictionary<ulong, FriskRequest> _pendingRequestsByTarget = new ConcurrentDictionary<ulong, FriskRequest>();
        private readonly List<FriskSession> _watchdogScratch = new List<FriskSession>();

        private FriskSettings _cachedSettings;
        private CancellationTokenSource? _watchdogCts;
        private readonly DiscordWebhookLogger _webhookLogger;
        private readonly IDisposable _configReloadSubscription;

        public FriskService(
            IConfiguration configuration,
            IStringLocalizer localizer,
            ILogger<FriskService> logger,
            IPermissionChecker permissionChecker,
            IUnturnedUserDirectory userDirectory)
        {
            _configuration = configuration;
            _localizer = localizer;
            _logger = logger;
            _permissionChecker = permissionChecker;
            _userDirectory = userDirectory;
            _webhookLogger = new DiscordWebhookLogger(logger);
            _cachedSettings = LoadSettings();
            _configReloadSubscription = ChangeToken.OnChange(_configuration.GetReloadToken, () => _cachedSettings = LoadSettings());

            FriskStoragePatches.SessionLookup = viewerId =>
                _sessionsByViewer.TryGetValue(viewerId, out FriskSession? s) ? s : null;
            FriskStoragePatches.PrepareTakeItem = PrepareTakeItem;
            FriskStoragePatches.CommitTakeItem = CommitTakeItem;
            FriskStoragePatches.TryPutItem = TryPutItem;
            FriskStoragePatches.NotifyStorageClosed = viewerId => CloseSession(viewerId, notifyViewer: true, alreadyClosedByClient: true);
            FriskStoragePatches.NotifyActionBlocked = NotifyActionBlocked;
        }

        public async Task TryGestureFriskAsync(ulong viewerId)
        {
            FriskSettings cfg = _cachedSettings;
            if (!cfg.CrouchSurrenderShortcut)
            {
                return;
            }

            UnturnedUser? viewer = _userDirectory.FindUser(new CSteamID(viewerId));
            if (viewer == null)
            {
                return;
            }

            bool allowed = await HasPermissionAsync(viewer, OpenModCheckCommandPermission) ||
                await HasPermissionAsync(viewer, CheckPermission) ||
                await HasPermissionAsync(viewer, AdminPermission) ||
                await HasPermissionAsync(viewer, OpenModAdminCommandPermission);
            if (!allowed)
            {
                return;
            }

            await TryFriskLookTargetAsync(viewer, suppressNoTargetMessage: true);
        }

        public async Task NotifyFriskPlayerNotFoundAsync(UnturnedUser viewer, string query)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();
            SendRichMessage(viewer.Player?.Player, _localizer["commands:frisk:not_found", new { Query = SanitizeRichText(query) }], Color.red, cfg.ChatIcon, viewer.Player?.Player?.channel?.owner);
        }

        public async Task NotifyAdminUsageAsync(UnturnedUser viewer)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();
            SendRichMessage(viewer.Player?.Player, _localizer["commands:friskadmin:usage"], Color.white, cfg.ChatIcon, viewer.Player?.Player?.channel?.owner);
        }

        public async Task NotifyPlayerNotFoundAsync(UnturnedUser viewer, string query)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();
            SendRichMessage(viewer.Player?.Player, _localizer["commands:friskadmin:not_found", new { Query = SanitizeRichText(query) }], Color.red, cfg.ChatIcon, viewer.Player?.Player?.channel?.owner);
        }

        public async Task TryFriskLookTargetAsync(UnturnedUser viewer, bool suppressNoTargetMessage = false)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();

            Player? viewerPlayer = viewer.Player?.Player;
            if (viewerPlayer == null || viewerPlayer.life.isDead)
            {
                return;
            }

            ulong viewerId = viewer.SteamId.m_SteamID;
            if (_sessionsByViewer.ContainsKey(viewerId))
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:already_inspecting"], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            if (cfg.SearchDelaySeconds > 0 && _lastCheckByViewer.TryGetValue(viewerId, out DateTime lastUse))
            {
                double elapsed = (DateTime.UtcNow - lastUse).TotalSeconds;
                if (elapsed < cfg.SearchDelaySeconds)
                {
                    int remaining = (int)Math.Ceiling(cfg.SearchDelaySeconds - elapsed);
                    SendRichMessage(viewerPlayer, _localizer["commands:frisk:cooldown", new { Seconds = remaining }], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                    return;
                }
            }

            Player? targetPlayer = RaycastLookTarget(viewerPlayer, cfg.ReachMeters, out bool foundOutOfRange);
            if (targetPlayer == null || targetPlayer.life.isDead)
            {
                if (!foundOutOfRange && suppressNoTargetMessage)
                {
                    return;
                }

                string key = foundOutOfRange ? "commands:frisk:too_far" : "commands:frisk:no_target";
                SendRichMessage(viewerPlayer, _localizer[key], Color.red, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            if (!ValidateTargetPosture(targetPlayer, cfg, out string? errorKey))
            {
                SendRichMessage(viewerPlayer, _localizer[errorKey!], Color.red, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            UnturnedUser? targetUser = _userDirectory.FindUser(targetPlayer.channel.owner.playerID.steamID);
            if (targetUser == null)
            {
                return;
            }

            await OpenFriskSessionInternalAsync(viewer, targetUser, silentAdmin: false, isConsent: false, cfg);
        }

        public async Task SendFriskRequestAsync(UnturnedUser viewer, UnturnedUser target)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();

            Player? viewerPlayer = viewer.Player?.Player;
            Player? targetPlayer = target.Player?.Player;
            if (viewerPlayer == null || viewerPlayer.life.isDead || targetPlayer == null || targetPlayer.life.isDead)
            {
                return;
            }

            if (viewer.SteamId == target.SteamId)
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:cannot_inspect_self"], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            ulong viewerId = viewer.SteamId.m_SteamID;
            ulong targetId = target.SteamId.m_SteamID;
            if (_sessionsByViewer.ContainsKey(viewerId))
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:already_inspecting"], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            if (_viewerByTarget.ContainsKey(targetId))
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:target_occupied"], Color.yellow, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            if (cfg.SearchDelaySeconds > 0 && _lastCheckByViewer.TryGetValue(viewerId, out DateTime lastUse))
            {
                double elapsed = (DateTime.UtcNow - lastUse).TotalSeconds;
                if (elapsed < cfg.SearchDelaySeconds)
                {
                    int remaining = (int)Math.Ceiling(cfg.SearchDelaySeconds - elapsed);
                    SendRichMessage(viewerPlayer, _localizer["commands:frisk:cooldown", new { Seconds = remaining }], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                    return;
                }
            }

            float maxDistSq = cfg.ReachMeters * cfg.ReachMeters;
            if ((viewerPlayer.transform.position - targetPlayer.transform.position).sqrMagnitude > maxDistSq)
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:request_too_far"], Color.red, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            string safeTarget = SanitizeRichText(target.DisplayName);
            if (_pendingRequestsByTarget.TryGetValue(targetId, out FriskRequest? existing) &&
                existing.RequesterId == viewerId &&
                (DateTime.UtcNow - existing.CreatedUtc).TotalSeconds < RequestTimeoutSeconds)
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:request_already_pending", new { Target = safeTarget }], Color.yellow, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            _pendingRequestsByTarget[targetId] = new FriskRequest
            {
                RequesterId = viewerId,
                TargetId = targetId,
                CreatedUtc = DateTime.UtcNow
            };

            string safeViewer = SanitizeRichText(viewer.DisplayName);
            SendRichMessage(viewerPlayer, _localizer["commands:frisk:request_sent", new { Target = safeTarget }], Color.cyan, cfg.ChatIcon, targetPlayer.channel?.owner);
            SendRichMessage(targetPlayer, _localizer["commands:frisk:request_received", new { Viewer = safeViewer }], Color.cyan, cfg.ChatIcon, viewerPlayer.channel?.owner);
        }

        public async Task AcceptFriskRequestAsync(UnturnedUser target)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();

            Player? targetPlayer = target.Player?.Player;
            if (targetPlayer == null || targetPlayer.life.isDead)
            {
                return;
            }

            ulong targetId = target.SteamId.m_SteamID;
            if (!_pendingRequestsByTarget.TryRemove(targetId, out FriskRequest? request) ||
                (DateTime.UtcNow - request.CreatedUtc).TotalSeconds > RequestTimeoutSeconds)
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:request_none"], Color.yellow, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            UnturnedUser? viewer = _userDirectory.FindUser(new CSteamID(request.RequesterId));
            Player? viewerPlayer = viewer?.Player?.Player;
            if (viewer == null || viewerPlayer == null || viewerPlayer.life.isDead || viewerPlayer.animator.gesture == EPlayerGesture.ARREST_START)
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:request_none"], Color.yellow, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            if (_sessionsByViewer.ContainsKey(request.RequesterId) || _viewerByTarget.ContainsKey(targetId))
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:target_occupied"], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            float maxDistSq = cfg.ReachMeters * cfg.ReachMeters;
            if ((viewerPlayer.transform.position - targetPlayer.transform.position).sqrMagnitude > maxDistSq)
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:request_too_far"], Color.red, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            await OpenFriskSessionInternalAsync(viewer, target, silentAdmin: false, isConsent: true, cfg);
        }

        public async Task DenyFriskRequestAsync(UnturnedUser target)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();

            Player? targetPlayer = target.Player?.Player;
            if (targetPlayer == null)
            {
                return;
            }

            ulong targetId = target.SteamId.m_SteamID;
            if (!_pendingRequestsByTarget.TryRemove(targetId, out FriskRequest? request) ||
                (DateTime.UtcNow - request.CreatedUtc).TotalSeconds > RequestTimeoutSeconds)
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:request_none"], Color.yellow, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            SendRichMessage(targetPlayer, _localizer["commands:frisk:request_denied_target"], Color.gray, cfg.ChatIcon, targetPlayer.channel?.owner);

            UnturnedUser? requester = _userDirectory.FindUser(new CSteamID(request.RequesterId));
            Player? requesterPlayer = requester?.Player?.Player;
            if (requesterPlayer != null)
            {
                string safeTarget = SanitizeRichText(target.DisplayName);
                SendRichMessage(requesterPlayer, _localizer["commands:frisk:request_denied_requester", new { Target = safeTarget }], Color.red, cfg.ChatIcon, targetPlayer.channel?.owner);
            }
        }

        public async Task TryFriskSpecificAsync(UnturnedUser viewer, UnturnedUser target, bool silentAdmin)
        {
            FriskSettings cfg = _cachedSettings;
            await UniTask.SwitchToMainThread();

            Player? viewerPlayer = viewer.Player?.Player;
            Player? targetPlayer = target.Player?.Player;
            if (viewerPlayer == null || viewerPlayer.life.isDead || targetPlayer == null || targetPlayer.life.isDead)
            {
                return;
            }

            if (viewer.SteamId == target.SteamId)
            {
                SendRichMessage(viewerPlayer, _localizer["commands:friskadmin:cannot_inspect_self"], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
                return;
            }

            if (_sessionsByViewer.ContainsKey(viewer.SteamId.m_SteamID))
            {
                CloseSession(viewer.SteamId.m_SteamID, notifyViewer: false, alreadyClosedByClient: false);
            }

            await OpenFriskSessionInternalAsync(viewer, target, silentAdmin, isConsent: false, cfg);
        }

        private async Task OpenFriskSessionInternalAsync(
            UnturnedUser viewer,
            UnturnedUser target,
            bool silentAdmin,
            bool isConsent,
            FriskSettings cfg)
        {
            // Blocks a second open for the same viewer while permission checks are still awaiting.
            ulong viewerKey = viewer.SteamId.m_SteamID;
            if (!_openingViewers.TryAdd(viewerKey, 0))
            {
                return;
            }

            try
            {
                await OpenFriskSessionCoreAsync(viewer, target, silentAdmin, isConsent, cfg);
            }
            finally
            {
                _openingViewers.TryRemove(viewerKey, out _);
            }
        }

        private async Task OpenFriskSessionCoreAsync(
            UnturnedUser viewer,
            UnturnedUser target,
            bool silentAdmin,
            bool isConsent,
            FriskSettings cfg)
        {
            ulong viewerId = viewer.SteamId.m_SteamID;
            ulong targetId = target.SteamId.m_SteamID;

            if (viewerId == targetId)
            {
                return;
            }

            bool isAdmin = silentAdmin ||
                await HasPermissionAsync(viewer, AdminPermission) ||
                await HasPermissionAsync(viewer, OpenModAdminCommandPermission);
            bool hasItemAccess = isAdmin || await HasPermissionAsync(viewer, cfg.ItemAccessPermission);
            bool canTake = isConsent || hasItemAccess || cfg.AllowTakeItems;
            bool canPut = isConsent || hasItemAccess || cfg.AllowPutItems;
            bool canBypassFilter = isAdmin || await HasPermissionAsync(viewer, cfg.HiddenItemsPermission);

            await UniTask.SwitchToMainThread();

            if (_userDirectory.FindUser(viewer.SteamId) == null || _userDirectory.FindUser(target.SteamId) == null)
            {
                return;
            }

            Player? viewerPlayer = viewer.Player?.Player;
            Player? targetPlayer = target.Player?.Player;
            if (viewerPlayer == null || targetPlayer == null ||
                viewerPlayer.channel?.owner == null || targetPlayer.channel?.owner == null ||
                viewerPlayer.life.isDead || targetPlayer.life.isDead)
            {
                return;
            }

            if (!silentAdmin)
            {
                float maxDistSq = cfg.ReachMeters * cfg.ReachMeters;
                if ((viewerPlayer.transform.position - targetPlayer.transform.position).sqrMagnitude > maxDistSq)
                {
                    string distKey = isConsent ? "commands:frisk:request_too_far" : "commands:frisk:too_far";
                    SendRichMessage(viewerPlayer, _localizer[distKey], Color.red, cfg.ChatIcon, viewerPlayer.channel?.owner);
                    return;
                }

                if (!isConsent && !ValidateTargetPosture(targetPlayer, cfg, out string? errorKey))
                {
                    SendRichMessage(viewerPlayer, _localizer[errorKey!], Color.red, cfg.ChatIcon, targetPlayer.channel?.owner);
                    return;
                }
            }

            if (!_viewerByTarget.TryAdd(targetId, viewerId))
            {
                SendRichMessage(viewerPlayer, _localizer["commands:frisk:target_occupied"], Color.yellow, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            var virtualItems = new Items(PlayerInventory.STORAGE);
            virtualItems.resize(cfg.PanelColumns, cfg.PanelRows);

            var session = new FriskSession
            {
                ViewerId = viewerId,
                TargetId = targetId,
                Viewer = viewerPlayer,
                Target = targetPlayer,
                VirtualStorage = virtualItems,
                CanTake = canTake,
                CanPut = canPut,
                IsConsent = isConsent,
                IsAdminSilent = silentAdmin,
                CanBypassFilter = canBypassFilter
            };

            if (!_sessionsByViewer.TryAdd(viewerId, session))
            {
                _viewerByTarget.TryRemove(targetId, out _);
                return;
            }

            PopulateVirtualStorage(session, cfg);
            HookTargetInventory(session, hook: true);

            session.IsUpdating = true;
            try
            {
                // Safely open virtual storage without calling openStorage(null) which dereferences InteractableStorage
                viewerPlayer.inventory.closeStorageAndNotifyClient();
                viewerPlayer.inventory.isStoring = true;
                viewerPlayer.inventory.isStorageTrunk = false;
                viewerPlayer.inventory.storage = null;
                viewerPlayer.inventory.updateItems(PlayerInventory.STORAGE, virtualItems);
                viewerPlayer.inventory.sendStorage();
            }
            finally
            {
                session.IsUpdating = false;
            }

            if (!silentAdmin)
            {
                _lastCheckByViewer[viewerId] = DateTime.UtcNow;
            }

            EnsureWatchdogRunning();

            if (cfg.WriteSearchLogs)
            {
                string mode = silentAdmin ? "Admin" : (isConsent ? "Consent" : "Frisk");
                _logger.LogInformation("Search started: {Viewer} ({ViewerId}) -> {Target} ({TargetId}) [Mode={Mode}, CanTake={CanTake}, CanPut={CanPut}]",
                    viewer.DisplayName, viewerId, target.DisplayName, targetId, mode, canTake, canPut);

                if (cfg.EnableWebhook && !string.IsNullOrWhiteSpace(cfg.WebhookUrl))
                {
                    string? location = cfg.IncludeLocationInAlerts ? FindNearestLocationName(targetPlayer.transform.position) : null;
                    _webhookLogger.Enqueue(new WebhookLogEntry
                    {
                        WebhookUrl = cfg.WebhookUrl,
                        SilentMode = cfg.SilentMode,
                        Title = "PlayerFrisk — Search Started",
                        Color = 3849208,
                        ActorLabel = "Searcher",
                        ActorText = $"{viewer.DisplayName} ({viewerId})",
                        TargetText = $"{target.DisplayName} ({targetId})",
                        Mode = mode,
                        DetailLabel = string.IsNullOrWhiteSpace(location) ? "Access" : "Location / Access",
                        DetailText = string.IsNullOrWhiteSpace(location)
                            ? $"Take: {(canTake ? "Yes" : "No")}, Put: {(canPut ? "Yes" : "No")}"
                            : $"{location} (Take: {(canTake ? "Yes" : "No")}, Put: {(canPut ? "Yes" : "No")})",
                        TimestampUtc = DateTime.UtcNow
                    });
                }
            }

            string safeTarget = SanitizeRichText(target.DisplayName);
            string safeViewer = SanitizeRichText(viewer.DisplayName);

            if (silentAdmin)
            {
                SendRichMessage(viewerPlayer, _localizer["commands:friskadmin:opened_admin", new { Target = safeTarget }], Color.cyan, cfg.ChatIcon, targetPlayer.channel?.owner);
                return;
            }

            SendRichMessage(viewerPlayer, _localizer["commands:frisk:opened_viewer", new { Target = safeTarget }], Color.green, cfg.ChatIcon, targetPlayer.channel?.owner);

            if (isConsent)
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:request_accepted_target", new { Viewer = safeViewer }], Color.green, cfg.ChatIcon, viewerPlayer.channel?.owner);
            }
            else if (cfg.WarnTarget)
            {
                SendRichMessage(targetPlayer, _localizer["commands:frisk:opened_target", new { Viewer = safeViewer }], Color.yellow, cfg.ChatIcon, viewerPlayer.channel?.owner);
            }

            await NotifyAlertsAsync(viewer, safeViewer, target, safeTarget, targetPlayer.transform.position, isConsent, cfg);
        }

        private void PopulateVirtualStorage(FriskSession session, FriskSettings cfg)
        {
            // Remove through removeItem so a mounted storage page notifies the client of each removal.
            for (int r = session.VirtualStorage.getItemCount() - 1; r >= 0; r--)
            {
                session.VirtualStorage.removeItem((byte)r);
            }
            session.JarMap.Clear();

            Items?[]? targetPages = session.Target?.inventory?.items;
            if (targetPages == null)
            {
                return;
            }

            for (int p = 0; p < cfg.InventorySections.Count; p++)
            {
                byte page = cfg.InventorySections[p];
                if (page >= targetPages.Length)
                {
                    continue;
                }

                Items? pageItems = targetPages[page];
                if (pageItems == null)
                {
                    continue;
                }

                for (int i = 0; i < pageItems.getItemCount(); i++)
                {
                    ItemJar? srcJar = pageItems.getItem((byte)i);
                    if (srcJar?.item == null || !IsItemVisible(srcJar.item.id, session.CanBypassFilter, cfg))
                    {
                        continue;
                    }

                    var copy = new Item(srcJar.item.id, srcJar.item.amount, srcJar.item.quality, CloneState(srcJar.item.state));
                    if (!session.VirtualStorage.tryAddItem(copy))
                    {
                        continue;
                    }

                    ItemJar? addedJar = FindLastMatchingJar(session.VirtualStorage, copy);
                    if (addedJar != null)
                    {
                        session.JarMap[addedJar] = new OriginSlot { Page = page, TargetJar = srcJar };
                    }
                }
            }
        }

        private PendingTransfer? PrepareTakeItem(
            FriskSession session,
            byte x0, byte y0,
            byte page1, byte x1, byte y1, byte rot1)
        {
            if (!session.CanTake || session.IsUpdating || !IsSessionEnvironmentValid(session, _cachedSettings))
            {
                return null;
            }

            // Validate destination page and space on viewer BEFORE allowing Unturned to move the virtual item
            if (page1 >= PlayerInventory.AREA || session.Viewer.inventory.getItemCount(page1) >= 200)
            {
                return null;
            }

            if (session.Viewer.equipment != null && session.Viewer.equipment.isBusy)
            {
                return null;
            }

            byte idx = session.VirtualStorage.getIndex(x0, y0);
            if (idx == byte.MaxValue)
            {
                return null;
            }

            ItemJar? virtualJar = session.VirtualStorage.getItem(idx);
            if (virtualJar?.item == null || !session.JarMap.TryGetValue(virtualJar, out OriginSlot? origin))
            {
                return null;
            }

            if (origin.Page < PlayerInventory.AREA && session.Target.equipment != null &&
                session.Target.equipment.isBusy &&
                session.Target.equipment.checkSelection(origin.Page, origin.TargetJar.x, origin.TargetJar.y))
            {
                return null;
            }

            if (Assets.find(EAssetType.ITEM, virtualJar.item.id) is not ItemAsset asset)
            {
                return null;
            }

            if (page1 < PlayerInventory.SLOTS && !asset.slot.canEquipInPage(page1))
            {
                return null;
            }

            if (!session.Viewer.inventory.checkSpaceDrag(page1, byte.MaxValue, byte.MaxValue, 0, x1, y1, rot1, asset.size_x, asset.size_y, false))
            {
                return null;
            }

            Items?[] targetPages = session.Target.inventory.items;
            if (targetPages == null || origin.Page >= targetPages.Length)
            {
                return null;
            }

            Items? targetItems = targetPages[origin.Page];
            if (targetItems == null)
            {
                return null;
            }

            byte targetIdx = targetItems.getIndex(origin.TargetJar.x, origin.TargetJar.y);
            if (targetIdx == byte.MaxValue)
            {
                return null;
            }

            ItemJar? liveTargetJar = targetItems.getItem(targetIdx);
            if (liveTargetJar == null || liveTargetJar != origin.TargetJar ||
                liveTargetJar.item.id != virtualJar.item.id ||
                liveTargetJar.item.amount != virtualJar.item.amount ||
                liveTargetJar.item.quality != virtualJar.item.quality ||
                !ByteArraysEqual(liveTargetJar.item.state, virtualJar.item.state))
            {
                RefreshSessionStorage(session);
                return null;
            }

            return new PendingTransfer
            {
                Session = session,
                SourceX = x0,
                SourceY = y0,
                Origin = origin,
                ItemId = virtualJar.item.id,
                Amount = virtualJar.item.amount,
                ItemName = asset.itemName
            };
        }

        private void CommitTakeItem(PendingTransfer transfer)
        {
            FriskSession session = transfer.Session;
            Player target = session.Target;
            if (target == null || target.inventory == null)
            {
                return;
            }

            Items? targetItems = target.inventory.items[transfer.Origin.Page];
            if (targetItems == null)
            {
                return;
            }

            byte targetIdx = targetItems.getIndex(transfer.Origin.TargetJar.x, transfer.Origin.TargetJar.y);
            if (targetIdx == byte.MaxValue || targetItems.getItem(targetIdx) != transfer.Origin.TargetJar)
            {
                return;
            }

            session.IsUpdating = true;
            try
            {
                RemoveInventoryItemSafely(target, transfer.Origin.Page, targetIdx, transfer.Origin.TargetJar.x, transfer.Origin.TargetJar.y);
            }
            finally
            {
                session.IsUpdating = false;
            }

            RefreshSessionStorage(session);

            if (_cachedSettings.LogTakenItems)
            {
                LogItemTransfer(session, isTake: true, transfer.ItemId, transfer.Amount, transfer.ItemName);
            }
        }

        private bool TryPutItem(FriskSession session, byte sourcePage, byte sourceX, byte sourceY)
        {
            FriskSettings cfg = _cachedSettings;
            if (!session.CanPut || session.IsUpdating || session.ViewerId == session.TargetId || !IsSessionEnvironmentValid(session, cfg))
            {
                return false;
            }

            if (sourcePage >= PlayerInventory.STORAGE || session.Viewer.inventory.items == null)
            {
                return false;
            }

            if (session.Viewer.equipment != null && session.Viewer.equipment.isBusy)
            {
                return false;
            }

            Items? viewerItems = session.Viewer.inventory.items[sourcePage];
            byte viewerIdx = viewerItems != null ? viewerItems.getIndex(sourceX, sourceY) : byte.MaxValue;
            if (viewerIdx == byte.MaxValue)
            {
                return false;
            }

            ItemJar? viewerJar = viewerItems!.getItem(viewerIdx);
            if (viewerJar?.item == null || Assets.find(EAssetType.ITEM, viewerJar.item.id) is not ItemAsset asset)
            {
                return false;
            }

            if (!TryFindTargetDepositSlot(session.Target.inventory, asset, out byte destPage, out byte destX, out byte destY, out byte destRot))
            {
                NotifyViewerNoSpace(session);
                return false;
            }

            ushort itemId = viewerJar.item.id;
            byte amount = viewerJar.item.amount;
            byte quality = viewerJar.item.quality;
            byte[] clonedState = CloneState(viewerJar.item.state);
            byte origX = viewerJar.x;
            byte origY = viewerJar.y;
            byte origRot = viewerJar.rot;

            session.IsUpdating = true;
            try
            {
                byte countBefore = viewerItems.getItemCount();
                RemoveInventoryItemSafely(session.Viewer, sourcePage, viewerIdx, origX, origY);

                // Abort before adding to target if removal did not decrement viewer's item count
                if (viewerItems.getItemCount() >= countBefore)
                {
                    return false;
                }

                var targetItem = new Item(itemId, amount, quality, clonedState);
                if (!session.Target.inventory.tryAddItem(targetItem, destX, destY, destPage, destRot))
                {
                    var restoreItem = new Item(itemId, amount, quality, CloneState(clonedState));
                    if (!session.Viewer.inventory.tryAddItem(restoreItem, origX, origY, sourcePage, origRot))
                    {
                        session.Viewer.inventory.forceAddItem(restoreItem, auto: false);
                    }
                    if (sourcePage < PlayerInventory.SLOTS && session.Viewer.equipment != null)
                    {
                        session.Viewer.equipment.sendSlot(sourcePage);
                    }
                    return false;
                }
            }
            finally
            {
                session.IsUpdating = false;
            }

            RefreshSessionStorage(session);

            if (cfg.LogPlacedItems)
            {
                LogItemTransfer(session, isTake: false, itemId, amount, asset.itemName);
            }

            return true;
        }

        private static bool IsSessionEnvironmentValid(FriskSession session, FriskSettings cfg)
        {
            if (session.Viewer == null || session.Target == null ||
                session.Viewer.inventory == null || session.Target.inventory == null ||
                session.Viewer.life.isDead || session.Target.life.isDead ||
                session.Viewer.animator.gesture == EPlayerGesture.ARREST_START)
            {
                return false;
            }

            if (session.IsAdminSilent)
            {
                return true;
            }

            float maxRange = cfg.ReachMeters + 0.75f;
            float distSq = (session.Viewer.transform.position - session.Target.transform.position).sqrMagnitude;
            if (distSq > maxRange * maxRange)
            {
                return false;
            }

            return session.IsConsent || ValidateTargetPosture(session.Target, cfg, out _);
        }

        private static void RemoveInventoryItemSafely(Player owner, byte page, byte index, byte x, byte y)
        {
            if (page < PlayerInventory.SLOTS && owner.equipment != null)
            {
                if (owner.equipment.checkSelection(page, x, y))
                {
                    owner.equipment.dequip();
                }
                owner.inventory.removeItem(page, index);
                owner.equipment.sendSlot(page);
            }
            else
            {
                owner.inventory.removeItem(page, index);
            }
        }

        private static bool ByteArraysEqual(byte[]? a, byte[]? b)
        {
            int lenA = a?.Length ?? 0;
            int lenB = b?.Length ?? 0;
            if (lenA != lenB)
            {
                return false;
            }

            for (int i = 0; i < lenA; i++)
            {
                if (a![i] != b![i])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryFindTargetDepositSlot(
            PlayerInventory targetInventory,
            ItemAsset asset,
            out byte destPage,
            out byte destX,
            out byte destY,
            out byte destRot)
        {
            destPage = 0;
            destX = 0;
            destY = 0;
            destRot = 0;

            if (targetInventory?.items == null)
            {
                return false;
            }

            for (byte page = PlayerInventory.SLOTS; page < PlayerInventory.STORAGE; page++)
            {
                Items? container = targetInventory.items[page];
                if (container == null || container.width == 0 || container.height == 0 || container.getItemCount() >= 200)
                {
                    continue;
                }

                if (container.tryFindSpace(asset.size_x, asset.size_y, out destX, out destY, out destRot))
                {
                    destPage = page;
                    return true;
                }
            }

            return false;
        }

        private void NotifyViewerNoSpace(FriskSession session)
        {
            if (session.Viewer != null)
            {
                SendRichMessage(session.Viewer, _localizer["commands:frisk:no_space"], Color.yellow, _cachedSettings.ChatIcon, session.Viewer.channel?.owner);
            }
        }

        private void HookTargetInventory(FriskSession session, bool hook)
        {
            PlayerInventory? inv = session.Target?.inventory;
            if (inv == null)
            {
                return;
            }

            if (hook)
            {
                void OnMutated(byte page, byte index, ItemJar jar) => OnTargetInventoryMutated(session.TargetId, page);

                session.OnTargetAdded = OnMutated;
                session.OnTargetRemoved = OnMutated;
                session.OnTargetUpdated = OnMutated;
                session.OnTargetResized = (page, width, height) => OnTargetInventoryMutated(session.TargetId, page);

                inv.onInventoryAdded += session.OnTargetAdded;
                inv.onInventoryRemoved += session.OnTargetRemoved;
                inv.onInventoryUpdated += session.OnTargetUpdated;
                inv.onInventoryResized += session.OnTargetResized;
            }
            else
            {
                if (session.OnTargetAdded != null) inv.onInventoryAdded -= session.OnTargetAdded;
                if (session.OnTargetRemoved != null) inv.onInventoryRemoved -= session.OnTargetRemoved;
                if (session.OnTargetUpdated != null) inv.onInventoryUpdated -= session.OnTargetUpdated;
                if (session.OnTargetResized != null) inv.onInventoryResized -= session.OnTargetResized;

                session.OnTargetAdded = null;
                session.OnTargetRemoved = null;
                session.OnTargetUpdated = null;
                session.OnTargetResized = null;
            }
        }

        private void OnTargetInventoryMutated(ulong targetId, byte page)
        {
            if (page == PlayerInventory.STORAGE || !_viewerByTarget.TryGetValue(targetId, out ulong viewerId))
            {
                return;
            }

            if (!_sessionsByViewer.TryGetValue(viewerId, out FriskSession? session) || session.IsUpdating)
            {
                return;
            }

            // Unturned raises inventory events before the change is applied; refresh on the next frame.
            if (session.RefreshQueued)
            {
                return;
            }

            session.RefreshQueued = true;
            UniTask.Void(async () =>
            {
                await UniTask.Yield();
                session.RefreshQueued = false;
                RefreshSessionStorage(session);
            });
        }

        private void RefreshSessionStorage(FriskSession session)
        {
            if (session.Viewer?.inventory == null || session.IsUpdating ||
                !_sessionsByViewer.TryGetValue(session.ViewerId, out FriskSession? active) || !ReferenceEquals(active, session))
            {
                return;
            }

            session.IsUpdating = true;
            try
            {
                // The storage page is mounted, so item changes are streamed to the client individually.
                PopulateVirtualStorage(session, _cachedSettings);
            }
            finally
            {
                session.IsUpdating = false;
            }
        }

        private void CloseSession(ulong viewerId, bool notifyViewer, bool alreadyClosedByClient)
        {
            if (!_sessionsByViewer.TryRemove(viewerId, out FriskSession? session))
            {
                return;
            }

            _viewerByTarget.TryRemove(session.TargetId, out _);
            HookTargetInventory(session, hook: false);

            if (session.Viewer != null && session.Viewer.inventory != null)
            {
                session.IsUpdating = true;
                try
                {
                    session.VirtualStorage.clear();
                    if (!alreadyClosedByClient)
                    {
                        session.Viewer.inventory.closeStorageAndNotifyClient();
                    }
                }
                catch
                {
                    // Ignore cleanup errors if player already disconnected
                }
                finally
                {
                    session.IsUpdating = false;
                }
            }

            if (notifyViewer && !session.IsAdminSilent && session.Viewer != null)
            {
                SendRichMessage(session.Viewer, _localizer["commands:frisk:closed"], Color.yellow, _cachedSettings.ChatIcon, session.Viewer.channel?.owner);
            }
        }

        public void HandlePlayerDisconnected(ulong steamId)
        {
            _pendingRequestsByTarget.TryRemove(steamId, out _);
            if (!_pendingRequestsByTarget.IsEmpty)
            {
                foreach (KeyValuePair<ulong, FriskRequest> kvp in _pendingRequestsByTarget)
                {
                    if (kvp.Value.RequesterId == steamId)
                    {
                        _pendingRequestsByTarget.TryRemove(kvp.Key, out _);
                    }
                }
            }

            if (_sessionsByViewer.ContainsKey(steamId))
            {
                CloseSession(steamId, notifyViewer: false, alreadyClosedByClient: false);
            }

            if (_viewerByTarget.TryGetValue(steamId, out ulong viewerId))
            {
                CloseSession(viewerId, notifyViewer: true, alreadyClosedByClient: false);
            }
        }

        public void HandlePlayerDied(ulong steamId)
        {
            HandlePlayerDisconnected(steamId);
        }

        public void Shutdown()
        {
            _watchdogCts?.Cancel();
            _watchdogCts = null;
            _webhookLogger.Shutdown();
            _pendingRequestsByTarget.Clear();

            _watchdogScratch.Clear();
            foreach (KeyValuePair<ulong, FriskSession> kvp in _sessionsByViewer)
            {
                _watchdogScratch.Add(kvp.Value);
            }

            for (int i = 0; i < _watchdogScratch.Count; i++)
            {
                CloseSession(_watchdogScratch[i].ViewerId, notifyViewer: false, alreadyClosedByClient: false);
            }

            _watchdogScratch.Clear();
        }

        public void Dispose()
        {
            _configReloadSubscription.Dispose();
            FriskStoragePatches.Reset();
            Shutdown();
        }

        private void EnsureWatchdogRunning()
        {
            if (_watchdogCts != null && !_watchdogCts.IsCancellationRequested)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            _watchdogCts = cts;
            _ = RunWatchdogLoopAsync(cts);
        }

        private async UniTaskVoid RunWatchdogLoopAsync(CancellationTokenSource cts)
        {
            CancellationToken token = cts.Token;
            try
            {
                while (!token.IsCancellationRequested && !_sessionsByViewer.IsEmpty)
                {
                    await UniTask.Delay(300, cancellationToken: token);

                    FriskSettings cfg = _cachedSettings;
                    _watchdogScratch.Clear();
                    foreach (KeyValuePair<ulong, FriskSession> kvp in _sessionsByViewer)
                    {
                        _watchdogScratch.Add(kvp.Value);
                    }

                    for (int i = 0; i < _watchdogScratch.Count; i++)
                    {
                        FriskSession session = _watchdogScratch[i];
                        if (!IsSessionEnvironmentValid(session, cfg))
                        {
                            CloseSession(session.ViewerId, notifyViewer: true, alreadyClosedByClient: false);
                        }
                    }

                    _watchdogScratch.Clear();
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on shutdown or cancellation
            }
            catch (ObjectDisposedException)
            {
                // Token source was released during shutdown
            }
            finally
            {
                if (ReferenceEquals(_watchdogCts, cts))
                {
                    _watchdogCts = null;
                }
                cts.Dispose();
            }
        }

        private void NotifyActionBlocked(FriskSession session, bool isTake)
        {
            DateTime now = DateTime.UtcNow;
            if (now < session.NextBlockNoticeUtc || session.Viewer == null)
            {
                return;
            }

            session.NextBlockNoticeUtc = now.AddSeconds(2);
            string key = isTake ? "commands:frisk:take_not_allowed" : "commands:frisk:put_not_allowed";
            SendRichMessage(session.Viewer, _localizer[key], Color.red, _cachedSettings.ChatIcon, session.Viewer.channel?.owner);
        }

        private void LogItemTransfer(FriskSession session, bool isTake, ushort itemId, byte amount, string itemName)
        {
            FriskSettings cfg = _cachedSettings;
            string mode = session.IsAdminSilent ? "Admin" : (session.IsConsent ? "Consent" : "Frisk");
            string viewerName = session.Viewer?.channel?.owner?.playerID.characterName ?? session.ViewerId.ToString();
            string targetName = session.Target?.channel?.owner?.playerID.characterName ?? session.TargetId.ToString();
            string label = string.IsNullOrWhiteSpace(itemName) ? itemId.ToString() : $"{itemName} ({itemId})";

            if (isTake)
            {
                _logger.LogInformation("Item taken: {ViewerName} ({ViewerId}) took {Item} x{Amount} from {TargetName} ({TargetId}) [Mode={Mode}]",
                    viewerName, session.ViewerId, label, amount, targetName, session.TargetId, mode);
            }
            else
            {
                _logger.LogInformation("Item placed: {ViewerName} ({ViewerId}) placed {Item} x{Amount} into {TargetName} ({TargetId}) [Mode={Mode}]",
                    viewerName, session.ViewerId, label, amount, targetName, session.TargetId, mode);
            }

            if (cfg.EnableWebhook && !string.IsNullOrWhiteSpace(cfg.WebhookUrl))
            {
                _webhookLogger.Enqueue(new WebhookLogEntry
                {
                    WebhookUrl = cfg.WebhookUrl,
                    SilentMode = cfg.SilentMode,
                    Title = isTake ? "PlayerFrisk — Item Taken" : "PlayerFrisk — Item Placed",
                    Color = isTake ? 15749188 : 4906622,
                    ActorLabel = isTake ? "Taken By" : "Placed By",
                    ActorText = $"{viewerName} ({session.ViewerId})",
                    TargetText = $"{targetName} ({session.TargetId})",
                    ItemText = $"{label} x{amount}",
                    Mode = mode,
                    TimestampUtc = DateTime.UtcNow
                });
            }
        }

        private enum AlertKind
        {
            None = 0,
            Police = 1,
            Staff = 2
        }

        private async Task NotifyAlertsAsync(UnturnedUser viewer, string safeViewer, UnturnedUser target, string safeTarget, Vector3 position, bool isConsent, FriskSettings cfg)
        {
            bool checkPolice = !isConsent && cfg.PoliceAlerts && !string.IsNullOrWhiteSpace(cfg.PolicePermission);
            bool staffEnabled = cfg.StaffAlerts && !string.IsNullOrWhiteSpace(cfg.StaffPermission);
            if (!checkPolice && !staffEnabled)
            {
                return;
            }

            // Capture Unity location and online user list on the main thread before async permission checks.
            string? location = cfg.IncludeLocationInAlerts ? FindNearestLocationName(position) : null;
            string safeLocation = SanitizeRichText(location ?? string.Empty);
            bool hasLocation = !string.IsNullOrEmpty(safeLocation);
            List<UnturnedUser> onlineUsers = _userDirectory.GetOnlineUsers().ToList();

            bool viewerIsPolice = checkPolice && await HasPermissionAsync(viewer, cfg.PolicePermission);
            bool policeEnabled = checkPolice && !viewerIsPolice;
            if (!policeEnabled && !staffEnabled)
            {
                return;
            }

            string? policeMessage = null;
            string? staffMessage = null;
            if (policeEnabled)
            {
                policeMessage = hasLocation
                    ? _localizer["commands:frisk:police_alert_location", new { Viewer = safeViewer, Target = safeTarget, Location = safeLocation }]
                    : _localizer["commands:frisk:police_alert_plain", new { Viewer = safeViewer, Target = safeTarget }];
            }

            if (staffEnabled)
            {
                staffMessage = hasLocation
                    ? _localizer["commands:frisk:staff_notify_location", new { Viewer = safeViewer, Target = safeTarget, Location = safeLocation }]
                    : _localizer["commands:frisk:staff_notify_plain", new { Viewer = safeViewer, Target = safeTarget }];
            }

            var deliveries = new List<(UnturnedUser Recipient, AlertKind Kind)>();
            foreach (UnturnedUser user in onlineUsers)
            {
                if (user.SteamId == viewer.SteamId || user.SteamId == target.SteamId)
                {
                    continue;
                }

                AlertKind kind = await ResolveAlertKindAsync(user, cfg, policeEnabled, staffEnabled);
                if (kind != AlertKind.None)
                {
                    deliveries.Add((user, kind));
                }
            }

            if (deliveries.Count == 0)
            {
                return;
            }

            await UniTask.SwitchToMainThread();
            Player? targetPlayer = target.Player?.Player;
            SteamPlayer? targetAvatar = targetPlayer != null && targetPlayer.channel != null ? targetPlayer.channel.owner : null;
            for (int i = 0; i < deliveries.Count; i++)
            {
                (UnturnedUser recipient, AlertKind kind) = deliveries[i];
                Player? recipientPlayer = recipient.Player?.Player;
                if (recipientPlayer == null)
                {
                    continue;
                }

                if (kind == AlertKind.Police && policeMessage != null)
                {
                    SendRichMessage(recipientPlayer, policeMessage, Color.red, cfg.PoliceIcon, targetAvatar);
                }
                else if (kind == AlertKind.Staff && staffMessage != null)
                {
                    SendRichMessage(recipientPlayer, staffMessage, Color.cyan, cfg.StaffIcon, targetAvatar);
                }
            }
        }

        private async Task<AlertKind> ResolveAlertKindAsync(UnturnedUser candidate, FriskSettings cfg, bool policeEnabled, bool staffEnabled)
        {
            if (policeEnabled && await HasPermissionAsync(candidate, cfg.PolicePermission))
            {
                return AlertKind.Police;
            }

            if (staffEnabled && await HasPermissionAsync(candidate, cfg.StaffPermission))
            {
                return AlertKind.Staff;
            }

            return AlertKind.None;
        }

        private static void SendRichMessage(Player? recipient, string message, Color fallbackColor, string? iconUrl, SteamPlayer? avatarFallback = null)
        {
            if (recipient == null || recipient.channel == null || recipient.channel.owner == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            string? resolvedIcon = string.IsNullOrWhiteSpace(iconUrl) ? null : iconUrl.Trim();
            SteamPlayer? fromPlayer = resolvedIcon == null ? avatarFallback : null;
            ChatManager.serverSendMessage(message, fallbackColor, fromPlayer, recipient.channel.owner, EChatMode.SAY, resolvedIcon, useRichTextFormatting: true);
        }

        private static byte[] CloneState(byte[]? state)
        {
            return state != null && state.Length > 0 ? (byte[])state.Clone() : EmptyState;
        }

        private static string SanitizeRichText(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.IndexOf('<') < 0 && value.IndexOf('>') < 0
                ? value
                : value.Replace("<", string.Empty).Replace(">", string.Empty);
        }

        private async Task<bool> HasPermissionAsync(UnturnedUser user, string permission)
        {
            if (string.IsNullOrWhiteSpace(permission))
            {
                return false;
            }

            return await _permissionChecker.CheckPermissionAsync(user, permission) == PermissionGrantResult.Grant;
        }

        private static Player? RaycastLookTarget(Player viewer, float maxDistance, out bool foundOutOfRange)
        {
            foundOutOfRange = false;
            int hitCount = Physics.RaycastNonAlloc(viewer.look.aim.position, viewer.look.aim.forward, RaycastBuffer, 25f, LineOfSightMask, QueryTriggerInteraction.Ignore);
            if (hitCount <= 0)
            {
                return null;
            }

            if (hitCount > 1)
            {
                Array.Sort(RaycastBuffer, 0, hitCount, RaycastHitComparer);
            }

            float maxDistSq = maxDistance * maxDistance;

            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit hit = RaycastBuffer[i];
                if (hit.transform == null)
                {
                    continue;
                }

                Player? hitPlayer = hit.transform.GetComponent<Player>() ?? hit.transform.GetComponentInParent<Player>();
                if (hitPlayer == viewer)
                {
                    continue;
                }

                if (hitPlayer != null)
                {
                    if ((viewer.transform.position - hitPlayer.transform.position).sqrMagnitude > maxDistSq)
                    {
                        foundOutOfRange = true;
                        return null;
                    }
                    return hitPlayer;
                }

                // Blocked by solid wall, barricade, structure, vehicle, or terrain
                return null;
            }

            return null;
        }

        private static bool ValidateTargetPosture(Player target, FriskSettings cfg, out string? errorKey)
        {
            errorKey = null;
            bool cuffed = target.animator.gesture == EPlayerGesture.ARREST_START;
            bool handsUp = target.animator.gesture == EPlayerGesture.SURRENDER_START;

            if (cfg.CheckCuffs && cfg.CheckSurrender)
            {
                if (!cuffed && !handsUp)
                {
                    errorKey = "commands:frisk:must_cuff_or_surrender";
                    return false;
                }
                return true;
            }

            if (cfg.CheckCuffs && !cuffed)
            {
                errorKey = "commands:frisk:must_be_cuffed";
                return false;
            }

            if (cfg.CheckSurrender && !handsUp)
            {
                errorKey = "commands:frisk:must_raise_hands";
                return false;
            }

            return true;
        }

        private static bool IsItemVisible(ushort itemId, bool bypassFilter, FriskSettings cfg)
        {
            if (bypassFilter || string.Equals(cfg.ItemFilterMode, "None", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            bool idListed = cfg.ItemFilterIds.Contains(itemId);
            bool typeListed = false;
            if (cfg.ItemFilterTypes.Count > 0 && Assets.find(EAssetType.ITEM, itemId) is ItemAsset asset)
            {
                typeListed = cfg.ItemFilterTypes.Contains(asset.type);
            }

            bool matched = idListed || typeListed;
            if (string.Equals(cfg.ItemFilterMode, "Blacklist", StringComparison.OrdinalIgnoreCase))
            {
                return !matched;
            }

            if (string.Equals(cfg.ItemFilterMode, "Whitelist", StringComparison.OrdinalIgnoreCase))
            {
                return matched;
            }

            return true;
        }

        private static ItemJar? FindLastMatchingJar(Items container, Item item)
        {
            for (int i = container.getItemCount() - 1; i >= 0; i--)
            {
                ItemJar? jar = container.getItem((byte)i);
                if (jar != null && jar.item == item)
                {
                    return jar;
                }
            }
            return null;
        }

        private static string? FindNearestLocationName(Vector3 position)
        {
            IReadOnlyList<LocationDevkitNode>? nodes = LocationDevkitNodeSystem.Get()?.GetAllNodes();
            if (nodes == null || nodes.Count == 0)
            {
                return null;
            }

            string? nearest = null;
            float bestDistSq = float.MaxValue;

            for (int i = 0; i < nodes.Count; i++)
            {
                LocationDevkitNode node = nodes[i];
                if (node == null || string.IsNullOrWhiteSpace(node.locationName))
                {
                    continue;
                }

                float dSq = (node.transform.position - position).sqrMagnitude;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    nearest = node.locationName;
                }
            }

            return nearest;
        }

        private FriskSettings LoadSettings()
        {
            var cfg = new FriskSettings
            {
                SilentMode = _configuration.GetValue("silentMode", true),
                WriteSearchLogs = _configuration.GetValue("writeSearchLogs", false),
                LogTakenItems = _configuration.GetValue("logTakenItems", true),
                LogPlacedItems = _configuration.GetValue("logPlacedItems", true),
                EnableWebhook = _configuration.GetValue("enableWebhook", false),
                WebhookUrl = _configuration.GetValue<string>("webhookUrl") ?? string.Empty,
                WarnTarget = _configuration.GetValue("warnTarget", true),
                PoliceAlerts = _configuration.GetValue("policeAlerts", true),
                StaffAlerts = _configuration.GetValue("staffAlerts", true),
                IncludeLocationInAlerts = _configuration.GetValue("includeLocationInAlerts", true),
                CrouchSurrenderShortcut = _configuration.GetValue("crouchSurrenderShortcut", true),
                CheckCuffs = _configuration.GetValue("checkCuffs", true),
                CheckSurrender = _configuration.GetValue("checkSurrender", true),
                ReachMeters = _configuration.GetValue("reachMeters", 2.5f),
                SearchDelaySeconds = _configuration.GetValue("searchDelaySeconds", 3),
                AllowTakeItems = _configuration.GetValue("allowTakeItems", true),
                AllowPutItems = _configuration.GetValue("allowPutItems", false),
                PanelColumns = (byte)Math.Clamp(_configuration.GetValue("panelColumns", 8), 1, 20),
                PanelRows = (byte)Math.Clamp(_configuration.GetValue("panelRows", 40), 1, 100),
                ItemFilterMode = _configuration.GetValue<string>("itemFilterMode") ?? "None",
                PolicePermission = _configuration.GetValue<string>("policePermission") ?? "playerfrisk.police",
                StaffPermission = _configuration.GetValue<string>("staffPermission") ?? "playerfrisk.staff",
                ItemAccessPermission = _configuration.GetValue<string>("itemAccessPermission") ?? "playerfrisk.items",
                HiddenItemsPermission = _configuration.GetValue<string>("hiddenItemsPermission") ?? "playerfrisk.hidden",
                ChatIcon = _configuration.GetValue<string>("chatIcon") ?? "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f50d.png",
                PoliceIcon = _configuration.GetValue<string>("policeIcon") ?? "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png",
                StaffIcon = _configuration.GetValue<string>("staffIcon") ?? "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png"
            };

            foreach (IConfigurationSection child in _configuration.GetSection("itemFilterIds").GetChildren())
            {
                if (ushort.TryParse(child.Value, out ushort id))
                {
                    cfg.ItemFilterIds.Add(id);
                }
            }

            foreach (IConfigurationSection child in _configuration.GetSection("itemFilterTypes").GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(child.Value) &&
                    Enum.TryParse<EItemType>(child.Value.Trim(), ignoreCase: true, out EItemType itemType))
                {
                    cfg.ItemFilterTypes.Add(itemType);
                }
            }

            var resolvedPages = new List<byte>();
            foreach (IConfigurationSection child in _configuration.GetSection("inventorySections").GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(child.Value) &&
                    PageMap.TryGetValue(child.Value.Trim(), out byte pageId) &&
                    !resolvedPages.Contains(pageId))
                {
                    resolvedPages.Add(pageId);
                }
            }

            if (resolvedPages.Count > 0)
            {
                cfg.InventorySections = resolvedPages;
            }

            return cfg;
        }
    }
}
