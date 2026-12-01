# PlayerFrisk.OpenMod

![Game](https://img.shields.io/badge/Game-Unturned-2ea44f?style=flat-square)
![Framework](https://img.shields.io/badge/Framework-OpenMod%203.8%2B-38bdf8?style=flat-square)
![Category](https://img.shields.io/badge/Category-Moderation%20%2F%20RP%20Plugin-c084fc?style=flat-square)

**Tags:** `OpenMod` · `OpenMod Plugin` · `Unturned` · `Inventory Inspection` · `Roleplay` · `U3DS`

> **Quick Summary:** **PlayerFrisk.OpenMod** lets authorized players and admins search another player's inventory in real time on OpenMod Unturned servers. Use **`/frisk`** (or **Crouch `X` + Surrender `V`**) to pat down cuffed/surrendered players and take items (placing items requires permission), **`/frisk <player>`** to send a consent search request (full take/place with no police alert), or **`/friskadmin <player>`** as an admin to silently take and place items anywhere. Looking for RocketMod? See **[PlayerFrisk](https://github.com/NasivaTR/PlayerFrisk)**.

---

## Download

- Click **[Releases](https://github.com/NasivaTR/PlayerFrisk.OpenMod/releases/latest)** on GitHub (or open the **[release/](./release)** folder) to download **`PlayerFrisk.OpenMod.dll`** or **`PlayerFrisk.OpenMod-v1.0.0.zip`**.
- Only **`PlayerFrisk.OpenMod.dll`** is needed (OpenMod includes Harmony built-in).

---

## Features

- **In-Game Search (`/frisk`) & Crouch-Surrender Trigger:** Pat down the player in front of you when they are handcuffed or surrendered (`X` + `V` quick trigger included). Regular players can take items (`allowTakeItems: true`) while placing items into a target's inventory stays blocked unless permitted (`allowPutItems: false`).
- **Consent Search Requests (`/frisk <player>`):** Send a mutual search request (`30s` expiry) within range so friends can take and place items willingly via `/friskaccept` or `/friskdeny` — the target is explicitly warned that accepting allows taking/placing items and will **not** alert police.
- **Silent Admin Inspection (`/friskadmin <player>`):** Open a hidden search on any online player from anywhere without alerts or posture checks, with full item taking and placement.
- **Anti-Dupe & Space Validation:** Checks target inventory space before placing items, rolls back failed transfers cleanly, and blocks attachment, housing planner, crafting, swap, strip, and ground-pickup exploits while inspecting.
- **Police & Staff Alerts (`policeAlerts` / `staffAlerts`):** Notifies online police (`playerfrisk.police`) when non-police players start a forced `/frisk`, skips police alerts on police/consent searches, and sends staff alerts (`playerfrisk.staff`) without duplicate messages per recipient.
- **Rich Text Chat, Logs & Discord Webhook:** Color-formatted alerts with customizable `chatIcon`, `policeIcon`, and `staffIcon` URLs (or player Steam avatars when left empty), independent `true`/`false` logs for searches, taken items, and placed items, plus non-blocking Discord webhook logging (`enableWebhook`) with a short `5s` timeout and `120s` auto-pause circuit breaker if Discord is blocked/unreachable so the server never lags.
- **Async-Safe Lifecycle:** Cleans up sessions and pending requests automatically on disconnect, death, distance break, or posture change, with `silentMode: true` by default.

---

## Installation

### Option 1: OpenMod Console (Recommended)

Run the following command in your server console or RCon:

```text
openmod install PlayerFrisk.OpenMod
```

*(You can also use the short alias `om install PlayerFrisk.OpenMod`, then run `openmod reload` or restart your server.)*

### Option 2: Manual Installation

1. Download **`PlayerFrisk.OpenMod.dll`** from the **[Releases](https://github.com/NasivaTR/PlayerFrisk.OpenMod/releases/latest)** page (or [`release/`](./release)).
2. Copy **`PlayerFrisk.OpenMod.dll`** into:
   ```text
   U3DS/Servers/<YourServer>/OpenMod/plugins/PlayerFrisk.OpenMod.dll
   ```
3. Start your server (or run `openmod reload`).
4. Edit `OpenMod/plugins/PlayerFrisk.OpenMod/config.yaml` and `translations.yaml` as needed.

---

## Commands & Permissions

| Command | Permission | Caller | Description |
| --- | --- | --- | --- |
| `/frisk` | `PlayerFrisk.OpenMod:commands.frisk` | Player | Pat down the player in your crosshair (takes items, blocks placing unless allowed). Also works via **Crouch (`X`) + Surrender**. |
| `/frisk <player>` | `PlayerFrisk.OpenMod:commands.frisk` | Player | Send a consent search request to a nearby player (full take/place, no police alert if accepted). |
| `/friskaccept` | `PlayerFrisk.OpenMod:commands.friskaccept` | Player | Accept a pending consent search request. |
| `/friskdeny` | `PlayerFrisk.OpenMod:commands.friskdeny` | Player | Decline a pending consent search request. |
| `/friskadmin <player>` | `PlayerFrisk.OpenMod:commands.friskadmin` | Player | Open a hidden search on any online player by name or SteamID64 with full item taking and placement. |

### Permission Reference & Role Examples (`openmod.roles.yaml`)

| Permission | What It Grants |
| --- | --- |
| `PlayerFrisk.OpenMod:commands.frisk` | Allows `/frisk`, `/frisk <player>`, and **Crouch (`X`) + Surrender** searches (`playerfrisk.check` also enables the crouch+surrender shortcut). Can take items when `allowTakeItems` is `true`; cannot place items unless permitted or accepted via `/friskaccept`. |
| `PlayerFrisk.OpenMod:commands.friskaccept` | Allows `/friskaccept` to accept a pending consent search request. |
| `PlayerFrisk.OpenMod:commands.friskdeny` | Allows `/friskdeny` to decline a pending consent search request. |
| `PlayerFrisk.OpenMod:commands.friskadmin` | Allows `/friskadmin` AND grants full item take/place access and hidden-item visibility across both `/friskadmin` and `/frisk` (`playerfrisk.admin` also works). |
| `playerfrisk.police` | Marks the player as police (configurable via `policePermission`). Receives `[Police Alert]` notifications when non-police players run forced `/frisk`; searches started by police or via consent do not trigger police alerts. |
| `playerfrisk.staff` | Receives `[Staff Alert]` notifications whenever non-admin `/frisk` searches start (configurable via `staffPermission`). Players holding both `playerfrisk.police` and `playerfrisk.staff` receive only one alert (police alert if applicable, otherwise staff alert). |
| `playerfrisk.items` | Allows both taking and placing items during `/frisk` regardless of `allowTakeItems` / `allowPutItems` (configurable via `itemAccessPermission`). |
| `playerfrisk.hidden` | Shows all items even when `itemFilterMode` hides specific IDs or item types (configurable via `hiddenItemsPermission`). |

> **Note:** Players with `"*"` or full admin permissions in OpenMod automatically match `policePermission`, so they are treated as police (meaning their own `/frisk` searches will not trigger police alerts, and they will receive `[Police Alert]` instead of `[Staff Alert]` when non-police players start a forced `/frisk`).

### Recommended Role Permissions & Examples (`openmod.roles.yaml`)

- **Normal Player (`default`):**
  - `PlayerFrisk.OpenMod:commands.friskaccept` — Accept consent search requests (`/friskaccept`)
  - `PlayerFrisk.OpenMod:commands.friskdeny` — Decline consent search requests (`/friskdeny`)
  - `PlayerFrisk.OpenMod:commands.frisk` *(optional — include if regular players/robbers should be able to initiate `/frisk`, `X + V`, and `/frisk <player>`)*
- **Police (`police`):**
  - `PlayerFrisk.OpenMod:commands.frisk`, `PlayerFrisk.OpenMod:commands.friskaccept`, `PlayerFrisk.OpenMod:commands.friskdeny`, `playerfrisk.police`, `playerfrisk.items` *(add `playerfrisk.hidden` if police should see filtered items)*
- **Moderator / Staff (`moderator`):**
  - `PlayerFrisk.OpenMod:commands.frisk`, `PlayerFrisk.OpenMod:commands.friskaccept`, `PlayerFrisk.OpenMod:commands.friskdeny`, `playerfrisk.staff`, `playerfrisk.hidden` *(add `playerfrisk.items` if staff should also place items during `/frisk`)*
- **Admin (`admin`):**
  - `PlayerFrisk.OpenMod:commands.friskadmin`, `PlayerFrisk.OpenMod:commands.frisk`, `PlayerFrisk.OpenMod:commands.friskaccept`, `PlayerFrisk.OpenMod:commands.friskdeny` *(or `*` — full silent inspect, full take/place, sees hidden items)*

```yaml
roles:
  default:
    priority: 0
    isAutoAssigned: true
    permissions:
      - PlayerFrisk.OpenMod:commands.friskaccept
      - PlayerFrisk.OpenMod:commands.friskdeny
      - PlayerFrisk.OpenMod:commands.frisk

  police:
    priority: 1
    parents:
      - default
    permissions:
      - playerfrisk.police
      - playerfrisk.items

  moderator:
    priority: 2
    parents:
      - default
    permissions:
      - playerfrisk.staff
      - playerfrisk.hidden

  admin:
    priority: 3
    parents:
      - default
    permissions:
      - PlayerFrisk.OpenMod:commands.friskadmin
```

---

## Configuration (`config.yaml`)

| Option | Default | Description |
| --- | --- | --- |
| `silentMode` | `true` | Suppresses startup/unload console logs (`true` = silent). |
| `writeSearchLogs` | `false` | Logs search session starts (`Admin`, `Consent`, or `Frisk`) when `true`. |
| `logTakenItems` | `true` | Logs every item taken during a search (`true`/`false`). |
| `logPlacedItems` | `true` | Logs every item placed during a search (`true`/`false`). |
| `enableWebhook` | `false` | Sends enabled search/taken/placed logs to Discord asynchronously (`true`/`false`). |
| `webhookUrl` | `""` | Discord webhook URL (auto-pauses `120s` off-thread if blocked or unreachable). |
| `warnTarget` | `true` | Notifies the target player when a forced `/frisk` opens their inventory. |
| `policeAlerts` | `true` | Sends `[Police Alert]` notifications to online police when non-police players start forced `/frisk` (never sent on consent requests). |
| `staffAlerts` | `true` | Sends `[Staff Alert]` notifications to online staff when non-admin searches start. |
| `includeLocationInAlerts` | `true` | Includes the nearest map location in police and staff alerts. |
| `crouchSurrenderShortcut` | `true` | Allows searching the player you look at by crouching (`X`) and pressing Surrender (`V`). |
| `checkCuffs` | `true` | Allows forced `/frisk` when the target is handcuffed. |
| `checkSurrender` | `true` | Allows forced `/frisk` when the target is surrendered (hands up). |
| `reachMeters` | `2.5` | Maximum distance (meters) for `/frisk` and consent requests. |
| `searchDelaySeconds` | `3` | Cooldown in seconds between `/frisk` uses (`0` = disabled). |
| `allowTakeItems` | `true` | Allows taking items during normal `/frisk` (`false` restricts taking to `itemAccessPermission`, admin, or consent searches). |
| `allowPutItems` | `false` | Allows placing items during normal `/frisk` (`false` restricts placing to `itemAccessPermission`, admin, or consent searches). |
| `panelColumns` | `8` | Virtual storage panel width (columns). |
| `panelRows` | `40` | Virtual storage panel height (rows). |
| `inventorySections` | `PRIMARY, SECONDARY, SLOTS, SHIRT, PANTS, VEST, BACKPACK` | Inventory sections included in the virtual search panel. |
| `itemFilterMode` | `None` | `None`, `Blacklist`, or `Whitelist`. |
| `itemFilterIds` | `363, 519` | Example/target Item IDs used when `itemFilterMode` is `Blacklist` or `Whitelist`. |
| `itemFilterTypes` | `GUN, MAGAZINE` | Example/target Item Types used when `itemFilterMode` is `Blacklist` or `Whitelist`. |
| `policePermission` | `playerfrisk.police` | Permission identifying police officers for alerts. |
| `staffPermission` | `playerfrisk.staff` | Permission receiving staff alerts. |
| `itemAccessPermission` | `playerfrisk.items` | Permission allowing both taking and placing items regardless of `allowTakeItems` / `allowPutItems`. |
| `hiddenItemsPermission` | `playerfrisk.hidden` | Permission allowing viewing filtered items. |
| `chatIcon` | `https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f50d.png` | Custom icon URL for general chat messages (leave empty to show player Steam avatar). |
| `policeIcon` | `https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png` | Custom icon URL for police alerts (leave empty to show target Steam avatar). |
| `staffIcon` | `https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png` | Custom icon URL for staff alerts (leave empty to show target Steam avatar). |

### Example `config.yaml`

```yaml
# General
silentMode: true
writeSearchLogs: true
logTakenItems: true
logPlacedItems: true
enableWebhook: true
webhookUrl: "https://discord.com/api/webhooks/YOUR_ID/YOUR_TOKEN"

# Alerts
warnTarget: true
policeAlerts: true
staffAlerts: true
includeLocationInAlerts: true

# Search rules
crouchSurrenderShortcut: true
checkCuffs: true
checkSurrender: true
reachMeters: 2.5
searchDelaySeconds: 3
allowTakeItems: true
allowPutItems: false

# Search panel
panelColumns: 8
panelRows: 40
inventorySections:
  - PRIMARY
  - SECONDARY
  - SLOTS
  - SHIRT
  - PANTS
  - VEST
  - BACKPACK

# Item filter
itemFilterMode: Blacklist
itemFilterIds:
  - 363
  - 519
itemFilterTypes:
  - GUN
  - MAGAZINE

# Permissions
policePermission: playerfrisk.police
staffPermission: playerfrisk.staff
itemAccessPermission: playerfrisk.items
hiddenItemsPermission: playerfrisk.hidden

# Icons
chatIcon: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f50d.png"
policeIcon: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png"
staffIcon: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png"
```

### Valid `itemFilterTypes` (`EItemType`) & `inventorySections` Values

- **Valid `inventorySections`:** `PRIMARY`, `SECONDARY`, `SLOTS`, `SHIRT`, `PANTS`, `VEST`, `BACKPACK`
- **Valid `itemFilterTypes`:**
  - **Weapons & Attachments:** `GUN`, `MELEE`, `THROWABLE`, `MAGAZINE`, `SIGHT`, `TACTICAL`, `GRIP`, `BARREL`, `OPTIC`, `DETONATOR`, `CHARGE`
  - **Clothing & Gear:** `HAT`, `PANTS`, `SHIRT`, `MASK`, `BACKPACK`, `VEST`, `GLASSES`, `COMPASS`, `MAP`
  - **Medical & Consumables:** `FOOD`, `WATER`, `MEDICAL`, `FILTER`
  - **Tools, Base & Vehicles:** `TOOL`, `FUEL`, `BARRICADE`, `STORAGE`, `BEACON`, `FARM`, `TRAP`, `STRUCTURE`, `SUPPLY`, `GROWER`, `REFILL`, `FISHER`, `KEY`, `BOX`, `TANK`, `GENERATOR`, `SENTRY`, `VEHICLE_REPAIR_TOOL`, `TIRE`, `OIL_PUMP`, `VEHICLE_PAINT_TOOL`, `LIBRARY`, `ARREST_START`, `ARREST_END`, `CLOUD`

---

## Support & Contact

- **Discord:** `nasiva`
- **Source & Issues:** [GitHub Repository](https://github.com/NasivaTR/PlayerFrisk.OpenMod)

## License & Disclaimer

- Licensed under the **[MIT License](./LICENSE)**. Provided **"as is"**, without warranty or liability of any kind.
- Default chat badge icons use **[Twemoji](https://github.com/twitter/twemoji)** graphics licensed under **CC-BY 4.0**.
