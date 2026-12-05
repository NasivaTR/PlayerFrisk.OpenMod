# 🔍 PlayerFrisk.OpenMod

**Search another player's inventory live: roleplay frisking, consent searches and silent admin checks.**

![OpenMod](https://img.shields.io/badge/OpenMod-3.8%2B-7c3aed?style=for-the-badge) [![NuGet](https://img.shields.io/nuget/v/PlayerFrisk.OpenMod?style=for-the-badge&color=16a34a)](https://www.nuget.org/packages/PlayerFrisk.OpenMod) [![License](https://img.shields.io/badge/License-MIT-64748b?style=for-the-badge)](https://github.com/NasivaTR/PlayerFrisk.OpenMod/blob/main/LICENSE)

[**⬇️ Download**](https://github.com/NasivaTR/PlayerFrisk.OpenMod/releases/latest) · [RocketMod version](https://github.com/NasivaTR/PlayerFrisk)

## ✨ Features

- `/frisk` cuffed or surrendered players, or crouch + surrender while looking at them.
- Consent requests with `/frisk <player>`, and silent `/friskadmin` for staff.
- Item blacklist / whitelist, take and put rules, anti-dupe checks.
- Police and staff alerts, console logs and optional Discord logging.

## ⚡ Setup

```text
openmod install PlayerFrisk.OpenMod
openmod reload
```

Settings are created in `OpenMod/plugins/PlayerFrisk.OpenMod/`. Manual install: put the DLL files from [Releases](https://github.com/NasivaTR/PlayerFrisk.OpenMod/releases/latest) into `OpenMod/plugins/`.

## 🎮 Commands

| Command | Permission | What it does |
| --- | --- | --- |
| `/frisk` | `PlayerFrisk.OpenMod:commands.frisk` | Searches the player you are looking at. |
| `/frisk <player>` | `PlayerFrisk.OpenMod:commands.frisk` | Sends a consent search request. |
| `/friskaccept` | `PlayerFrisk.OpenMod:commands.friskaccept` | Accepts a request. |
| `/friskdeny` | `PlayerFrisk.OpenMod:commands.friskdeny` | Declines a request. |
| `/friskadmin <player>` | `PlayerFrisk.OpenMod:commands.friskadmin` | Silent search from anywhere. |
| *(permission)* | `playerfrisk.police` | Counts as police and receives police alerts. |
| *(permission)* | `playerfrisk.staff` | Receives staff alerts. |
| *(permission)* | `playerfrisk.items` | May always take and place items. |
| *(permission)* | `playerfrisk.hidden` | Sees items hidden by the filter. |

Permission example:

```yaml
# Players
- PlayerFrisk.OpenMod:commands.frisk
- PlayerFrisk.OpenMod:commands.friskaccept
- PlayerFrisk.OpenMod:commands.friskdeny

# Staff only
- PlayerFrisk.OpenMod:commands.friskadmin
```

## ⚙️ Configuration

`config.yaml`

```yaml
# Print startup and diagnostic logs
debugMode: false
# Log search starts
writeSearchLogs: false
# Log taken items
logTakenItems: true
# Log placed items
logPlacedItems: true
# Send logs to Discord
enableWebhook: false
# Discord webhook URL
webhookUrl: ""
# Tell the target they are searched
warnTarget: true
# Alert police
policeAlerts: true
# Alert staff
staffAlerts: true
# Add the nearest location
includeLocationInAlerts: true
# Crouch + surrender starts a search
crouchSurrenderShortcut: true
# Allow on cuffed players
checkCuffs: true
# Allow on surrendered players
checkSurrender: true
# Maximum distance
reachMeters: 2.5
# Cooldown, 0 = off
searchDelaySeconds: 3
# Normal searches may take
allowTakeItems: true
# Normal searches may place
allowPutItems: false
# Search panel width
panelColumns: 8
# Search panel height
panelRows: 40
# Sections shown
inventorySections:
  - PRIMARY
  - SECONDARY
  - SLOTS
  - SHIRT
  - PANTS
  - VEST
  - BACKPACK
# None, Blacklist or Whitelist
itemFilterMode: None
# Filtered item IDs
itemFilterIds:
  - 363
  - 519
# Filtered item types
itemFilterTypes:
  - GUN
  - MAGAZINE
# Police permission
policePermission: playerfrisk.police
# Staff permission
staffPermission: playerfrisk.staff
# Item access permission
itemAccessPermission: playerfrisk.items
# Hidden items permission
hiddenItemsPermission: playerfrisk.hidden
# Empty = Steam avatar
chatIcon: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f50d.png"
# Police alert icon
policeIcon: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png"
# Staff alert icon
staffIcon: "https://cdn.jsdelivr.net/gh/twitter/twemoji@14.0.2/assets/72x72/1f6e1.png"
```

## 💬 Translations

`translations.yaml`

```yaml
commands:
  frisk:
    no_target: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Look directly at a player within range to search their inventory.</color>"
    too_far: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>The target player is too far away.</color>"
    must_be_cuffed: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Restrain this player before searching.</color>"
    must_raise_hands: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Wait until this player raises their hands.</color>"
    must_cuff_or_surrender: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Search requires restraints or a surrender.</color>"
    cooldown: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Next search available in</color> <color=#38bdf8><b>{Seconds}</b></color><color=#e2e8f0>s.</color>"
    already_inspecting: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>You already have a search open.</color>"
    target_occupied: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Someone else is already searching them.</color>"
    no_space: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>The target player's inventory does not have enough space.</color>"
    opened_viewer: "<color=#4ade80><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Search started on</color> <color=#38bdf8><b>{Target}</b></color><color=#e2e8f0>.</color>"
    opened_target: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#38bdf8><b>{Viewer}</b></color> <color=#e2e8f0>started searching you.</color>"
    closed: "<color=#94a3b8><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Search ended.</color>"
    take_not_allowed: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Taking items is disabled for this search.</color>"
    put_not_allowed: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Placing items requires permission or an accepted frisk request.</color>"
    request_sent: "<color=#38bdf8><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Consent search request sent to</color> <color=#facc15><b>{Target}</b></color><color=#e2e8f0>.</color>"
    request_already_pending: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>A consent search request is already pending for</color> <color=#facc15><b>{Target}</b></color><color=#e2e8f0>.</color>"
    request_received: "<color=#38bdf8><b>[PlayerFrisk]</b></color> <color=#facc15><b>{Viewer}</b></color> <color=#e2e8f0>wants to search your inventory. If you accept, they can take or place items and</color> <color=#4ade80><b>police will not be alerted</b></color><color=#e2e8f0>. Type</color> <color=#4ade80>/friskaccept</color> <color=#e2e8f0>or</color> <color=#f87171>/friskdeny</color><color=#e2e8f0>.</color>"
    request_none: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>You have no active search request.</color>"
    request_too_far: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Move closer to accept or send a search request.</color>"
    request_accepted_target: "<color=#4ade80><b>[PlayerFrisk]</b></color> <color=#e2e8f0>You accepted</color> <color=#38bdf8><b>{Viewer}</b></color><color=#e2e8f0>'s consent search (police not alerted).</color>"
    request_denied_target: "<color=#94a3b8><b>[PlayerFrisk]</b></color> <color=#e2e8f0>You declined the search request.</color>"
    request_denied_requester: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#facc15><b>{Target}</b></color> <color=#e2e8f0>declined your search request.</color>"
    not_found: "<color=#f87171><b>[PlayerFrisk]</b></color> <color=#e2e8f0>Player</color> <color=#facc15><b>{Query}</b></color> <color=#e2e8f0>was not found.</color>"
    cannot_inspect_self: "<color=#facc15><b>[PlayerFrisk]</b></color> <color=#e2e8f0>You cannot inspect yourself.</color>"
    police_alert_location: "<color=#ef4444><b>[Police Alert]</b></color> <color=#38bdf8><b>{Viewer}</b></color> <color=#e2e8f0>is robbing</color> <color=#facc15><b>{Target}</b></color> <color=#94a3b8>near</color> <color=#4ade80><b>{Location}</b></color><color=#94a3b8>.</color>"
    police_alert_plain: "<color=#ef4444><b>[Police Alert]</b></color> <color=#38bdf8><b>{Viewer}</b></color> <color=#e2e8f0>is robbing</color> <color=#facc15><b>{Target}</b></color><color=#94a3b8>.</color>"
    staff_notify_location: "<color=#f59e0b><b>[Staff Alert]</b></color> <color=#38bdf8><b>{Viewer}</b></color> <color=#e2e8f0>is searching</color> <color=#facc15><b>{Target}</b></color> <color=#94a3b8>near</color> <color=#4ade80><b>{Location}</b></color><color=#94a3b8>.</color>"
    staff_notify_plain: "<color=#f59e0b><b>[Staff Alert]</b></color> <color=#38bdf8><b>{Viewer}</b></color> <color=#e2e8f0>is searching</color> <color=#facc15><b>{Target}</b></color><color=#94a3b8>.</color>"
  friskadmin:
    usage: "<color=#a855f7><b>[PlayerFrisk Admin]</b></color> <color=#e2e8f0>Usage:</color> <color=#38bdf8>/friskadmin &lt;player&gt;</color>"
    not_found: "<color=#f87171><b>[PlayerFrisk Admin]</b></color> <color=#e2e8f0>Player</color> <color=#facc15><b>{Query}</b></color> <color=#e2e8f0>was not found.</color>"
    cannot_inspect_self: "<color=#facc15><b>[PlayerFrisk Admin]</b></color> <color=#e2e8f0>You cannot inspect yourself.</color>"
    opened_admin: "<color=#a855f7><b>[PlayerFrisk Admin]</b></color> <color=#e2e8f0>Silently inspecting</color> <color=#38bdf8><b>{Target}</b></color><color=#e2e8f0>'s inventory.</color>"
```

## 📌 Good to Know

- Full admins count as police, so their own searches do not alert police.

## 🤝 Support & Contact

Discord: `nasiva` · [Report an issue](https://github.com/NasivaTR/PlayerFrisk.OpenMod/issues)

MIT licensed, provided "as is" without warranty. Default chat icons are [Twemoji](https://github.com/twitter/twemoji) graphics, CC-BY 4.0.
