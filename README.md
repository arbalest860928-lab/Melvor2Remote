# Melvor2Remote

Clean-room, MIT-licensed mobile browser remote control mod for **Melvor Idle 2** (tested against Early Access v0.11.9).

> **繁體中文簡介**：專為《Melvor Idle 2》打造的全新開源（MIT）手機遠端操作模組，支援家用 Wi-Fi 與 Tailscale，可安裝至 iPhone 主畫面全螢幕開啟。

## Features

- **In-game Control Panel (`F4` or `Mods` menu)** — Network selector (Tailscale prioritized over LAN), `Start`/`Stop`, crisp pure-C# QR code, one-time 6-char pairing code, `Allow phone controls`, `Auto-start`, `Keep controls & paired phones on restart`, and `Sign out all phones`.
- **Zero-Admin HTTP/1.1 Server** — Built directly on `TcpListener` (no Windows Administrator rights or `netsh urlacl` needed) with strict remote IP filtering (loopback + Tailscale CGNAT / matching private LAN subnet).
- **Standalone iPhone Home Screen App (PWA)** — One-time install ticket bridges Safari and standalone Home Screen storage; dedicated 6-char pairing code entry if a token expires.
- **Several devices in one app** — With [Tailscale](https://tailscale.com/), run `tailscale serve --bg 17842` once on each device that runs the game, then press `F4` in the game and scan the QR code, which now uses the `https://….ts.net` address. Pair, and add the others under More. The app then asks which device to use, and still opens when the one it was installed from is off. The page on the phone updates itself from whichever device has the newest mod, and says so when the device in use has an older one. HTTPS puts each device's Tailscale name in the public certificate log.
- **Slate & Glass UI** — Colours taken from the game's own panels, and button colours that show what they do (green starts, red stops or removes); bottom bar stays at the bottom edge on every phone size, including iOS Home Screen mode; dynamic header titles (`總覽`/`Overview`, `技能`/`Skills`, `戰鬥`/`Combat`, dynamic Hub titles `倉庫`/`商店`/`任務`/`完成度`, `更多`/`More`); top non-blocking toast (`pointer-events: none`).
- **Locked State Parity** — Locked skills, subcategories, recipes, areas, enemies, slayer masters, shop items, and quests are dimmed/blocked with exact localized unlock conditions and zero Start/Fight buttons. Names and details the game hides until you unlock them are hidden on the phone too.
- **Game Default / Optimal / Custom Auto-Eat** — Follows the game's own eating rules by default. `Optimal` and `Custom` are extra modes added by this mod, marked with a warning sign and available at `Lv.2`. `Optimal` dynamically adjusts threshold to the enemy's hardest attack, special attacks and critical hits included (at least 5% of max HP), during combat and eats only enough food to clear the threshold without wasting food; restores vanilla threshold cleanly on stop.
- **Running Out of Food** (`Lv.2`) — Two switches in the food menu, for combat, Agility and Thieving. `Optimal` takes the next food when the chosen one is used up, in the order of the game's own food list (favourites first; hidden food is never used). `Stop without food` stops the action when no food is left and health is at the eating line. Both also work while the game catches up on offline time.
- **Extra Mod Content Level** (`更多`/`More`) — `Lv.0` shows only what the game itself provides, `Lv.1` adds this mod's information (food and idle alerts, how many you can make, gains, bank sorting) and `Lv.2` adds features that can affect gameplay (eating strategies, automatic next food, stopping without food, harvest all, water all, telling when an enclosure repair is worth most and repairing, equipping the gear a locked entry needs). Below `Lv.2` those features are switched off in the game, not just hidden, so they stay out of the way of other mods. New installations start at `Lv.0`; updating keeps everything on.
- **5 Focused Tabs**:
  - **總覽 / Overview**: Alerts, active combat/skill cards with live item counts, Farming and Ranching summary with one-tap harvest, petting and enclosure repair at the best moment (cost shown first), rolling-window Gains/hr tracker (the game's own tracker at `Lv.0`).
  - **技能 / Skills**: Native subcategories only, each ingredient with how many you can make or have left, level progress, fishing catch chances with priority fish and bait, Agility path choice with success chance and rewards, Astrology progress, bonuses and node unlocking, a trap choice for each Hunting target, a marker on the entry with the most XP per second (`Lv.1`), a `+` on each card for its detailed numbers, food and health for Agility and Thieving, each skill's own gear, full Farming controls (watering is free, compost uses one item per plot), and a Ranching page with the state of every enclosure.
  - **戰鬥 / Combat**: Dual HP bars (Enemy top, Player bottom, Max-Hit left, Auto-Eat right), `Eat ▼` split selector, both sides' hit chance, damage and attack interval under `+`, collapsible Stance rows with skill icons & XP %, hit chance per stance (`Lv.1`), automatic stance choice (`Lv.2`), collapsible Combat XP (trained skills first), native area categories, lazy-loaded Gear comparison with worn and bank quantities, Buffs, Slayer with task progress.
  - **總管 / Hub**: Output-classified dynamic Bank (your own in-game bank tabs at `Lv.0`; no Ingredients/Quests tabs; empty tabs vanish), Shop, Quests (with delivery confirm), Completion (6 categories; undefeated enemies and unknown pets stay hidden, as in the game), bank actions as in the game (open chests with contents and chances, bury, upgrade), cumulative Sell/Buy modals (`−`/`+`, hold-to-repeat, `+10`..`+10,000`, `Clear`, `All but one`, `All`/`Max`).
  - **更多 / More**: Home Screen App install guide, **Discord Webhook background alerts** (works even when the phone page is closed), extra mod content level, alert vibration toggle, Reload, connection info.

## Requirements

- Melvor Idle 2 (Steam, Windows or Linux/Proton)
- [Melvor Mod Loader](https://www.nexusmods.com/melvoridle2/mods/2) (`0.3.x+`) — not bundled in this repository.
- Optional: [Tailscale](https://tailscale.com/) for encrypted remote access outside your home Wi-Fi.

## Installation (Players)

1. Install **Melvor Mod Loader** into your Melvor Idle 2 folder.
2. Close the game, download `Melvor2Remote-v<version>.zip` from [Releases](https://github.com/arbalest860928-lab/Melvor2Remote/releases/latest) and extract it into your game folder so you have:
   ```text
   <Melvor Idle 2>/mods/Melvor2Remote/Melvor2Remote.dll
   ```
3. Launch the game from Steam and press **F4** (or open **Mods** `F1`).

**Updating:** close the game and extract the new zip over the old files. Your settings are stored separately in `remote-config.json` and are kept. Paired phones are also kept if `Keep controls & paired phones on restart` is on.

**Urgent updates:** a version whose third number is above 0 (such as `v1.3.1`) fixes something that can cost you items or your character. If one newer than yours is out, the mod says so on the phone, in the `F4` window and, if set up, on Discord. Regular updates (such as `v1.4.0`) are not announced. To find out, the mod reads this repository's public release list from GitHub one minute after launch and every 6 hours. It sends nothing about you or your game (like any website, GitHub sees your IP address), never downloads or installs anything, and stays silent when offline.

## Building from Source

Requires **.NET 10 SDK**. No proprietary game DLLs or `MelvorModLoader.dll` are committed to this repo.

```bash
# Against your local Steam installation (builds straight into mods/Melvor2Remote/):
dotnet build Melvor2Remote.sln -c Release

# Or against an explicit directory containing GodotSharp.dll & GamesByMalcs.Melvor2.dll:
dotnet build Melvor2Remote.sln -c Release -p:Melvor2RefsDir=/path/to/game_data
```

When `MelvorModLoader.dll` is not installed locally, the build compiles against the clean-room `MelvorModLoader.RefStub` contract stub (`Private=false`, never shipped).

## License

MIT License. See [LICENSE](LICENSE).
Melvor Idle 2 is created by Games by Malcs and published by Jagex; this unofficial open-source mod is not affiliated with them and includes none of the game's files.
