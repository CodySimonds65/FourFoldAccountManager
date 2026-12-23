# FourFold Account Manager

A Windows client for running several FourFold accounts side by side, each in its own browser session.

<details>
<summary><strong>Screenshots</strong></summary>

| Class Comparison | XP Calculator |
|---|---|
| <img src="./docs/showcase/class-comparison.png" alt="Class Comparison" width="320"> | <img src="./docs/showcase/xp-calculator.png" alt="XP Calculator" width="320"> |
| **Workspace Settings** |  |
| <img src="./docs/showcase/settings.png" alt="Workspace Settings" width="360"> |  |

</details>

## Features

- **Accounts**: saved logins (stored in Windows Credential Manager), favorites and custom order.
- **Layouts**: run up to five games in a grid, or give each account its own tab.
- **Theatre mode and full screen**: hide everything but the games.
- **Plugins** include XP tracker, stats, XP calculator, Timer, Arena speedruns and Quest helper. Click an icon to open its panel, drag icons to reorder them, and use the wrench to switch plugins off or change the Timer's keys. The button at the right of the toolbar hides or shows the strip.
- **Community plugins**: open the plugin list (the wrench) and choose **Plugin hub** to search and install plugins made by the community. Every plugin is reviewed before it is listed, runs in a sandbox, and updates itself. To make one, see [PLUGIN_AUTHORS.md](PLUGIN_AUTHORS.md).
- **Overlays**: drag XP/hr, stats, XP calculator and timer cards anywhere over the game.
- **Second monitor**: pop the tools panel into its own window, or float individual cards on any screen.
- **XP leaderboard**: daily, weekly and monthly XP gains, read from [ffdb.info](https://ffdb.info).
- **Store blocking**: optionally stop the in-game store and gold buttons from opening (Settings → Display).

## Planning fights and following quests

The three tools below are built in. They use an offline snapshot of [FourfoldDB](https://ffdb.info/) for encounters, quests and map coordinates. For automatic tracking, turn on **Send live game events to plugins** in Settings before opening the game. Reconnect an already open account after switching the feed on.

### XP calc

Leave the target blank to follow the next level, or enter a level. **Auto** follows the current area and battle. Choose a specific arena or dungeon to plan from its first fight. Set the party size (1–5) and double XP manually. **Compare areas by fights** ranks the available runs for that target.

The offline catalog covers 573 fights across 68 dungeons and five arenas, including Bleakwoods. The estimate assumes catalog order, including repeated clears, and at most one level per win. Actual progress updates after each victory. Once the account has won two fights in the area, recent win times give a time estimate. The XP calculator overlay also shows the fight count and destination.

### Runs

In tabbed mode, Arena Runs follows the active game tab. Set the party size before starting. The clock starts with the first battle. After the last win, exit the dungeon or return through the arena entrance portal to stop it. Arenas split by floor and dungeons by fight, with a separate Exit split for the return trip. Earlier times are listed under **Final reward** and kept separate from exit-based personal bests. Records are separate for each account, area, class and party size. Browse the last ten clears or compare a live run with the personal best and the sum of the fastest segments.

If you miss a fight while your party moves ahead, the clock keeps running. When you return through the entrance, the panel shows the elapsed time and the wins your account received. Runs with missing wins are marked **Incomplete**. Only full clears update history and personal bests.

### Quests

Quests are grouped by their starting region. Choose a region from **All regions** to narrow the list, or type a quest name with the quest picker focused. Active quests appear first within their region. If you browse a different region, your current quest stays visible under **Tracking** until you pick another quest.

Enable the live game feed and reconnect the game. **Follow latest activity** tracks the last quest you started or progressed on that account. The first journal has no timestamps, so the helper starts with the last active quest listed. Pick any quest to pin it, or uncheck **Follow latest activity** to pin the current one. Pinned quests still update automatically through conversations, fights and turn-in. **Stop** pauses tracking until you select a quest or switch automatic selection back on.

To keep the guide visible in fullscreen, open **Overlays** from the right edge and turn on **Quest helper** for the account. If the tab is hidden, press Ctrl+Alt+Shift+O to reveal it. Drag or resize the card, then select **Done**. It shows the destination, next portal or action, and a checklist with the current step highlighted.

A blue outline follows the next portal or NPC, yellow marks a dungeon entrance and green marks the return NPC. The outline lets clicks through to the game. The route updates as you travel, including through Bleakwoods to Tsukanasti. For Father Wildfire it marks the dungeon entrance.

For monster hunts, the helper prefers an accessible regular dungeon over an arena. Arena wins still count. On maps divided by cliffs, the helper uses the arrival point or previous tile to find reachable portals. If it cannot tell which side you are on, move to an adjacent tile to resume guidance.

With the live journal connected, Quest Helper checks portal requirements against your completed quests. It prefers an open route. When a prerequisite blocks the way, **Unlock order** shows which quest to finish first. Pin your destination to keep it selected through the detour. For example, reaching Bellroot G1 for **The Evil to the East** can require **Storm the Lighthouse** followed by **The Puppet**.

Use **Manual steps** to override the journal. Confirm conversations and turn-in with the step buttons. Recognized battle wins still count automatically. Switching manual mode off restores game progress. The built-in helper keeps the journal in memory during the session and saves progress for tracked quests locally. Community plugins do not receive journal data.

Maintainers can refresh the bundled data with Python 3.10 or later using `python tools/import-fights.py` and `python tools/QuestCatalog.py`. Run both before testing so the battle IDs agree. To update NPC outlines and portal positions after a map change, run `uv run --with UnityPy==1.25.4 python tools/QuestMarkers.py "Fourfold Online.zip"` with the Windows client ZIP. This refreshes map coordinates, quest unlocks and rewards for quests supplied by the client.

## Shortcuts

App shortcuts can be changed on the **Shortcuts** tab in Settings; the Timer's keys are in its plugin settings (wrench → Timer cog).

| Action | Default |
|---|---|
| Toggle theatre mode | Ctrl+Alt+Shift+T |
| Next / previous tab | Ctrl+Alt+Shift+Right / Left |
| Timer split / finish / reset | Ctrl+Alt+Shift+S / F / R |
| Reveal overlays tab | Ctrl+Alt+Shift+O |
| Toggle divider resizing | Ctrl+Alt+Shift+L |

A shortcut can be a key, the middle or a side mouse button, or the scroll wheel, each with or without Ctrl, Alt or Shift. A mouse shortcut still reaches the game and only works while FourFold is the window in front.

**Esc** leaves full screen or theatre mode. **F5** reloads a game panel and can't be rebound.

## Install

Download the latest release from [GitHub Releases](https://github.com/CodySimonds65/FourFoldAccountManager/releases). It needs Windows (x64) and the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

### Run from source

Requires the .NET 10 SDK.

```powershell
dotnet build FourFoldAccountManager.sln -c Release
dotnet run --project src/FourFoldAccountManager.Desktop/FourFoldAccountManager.Desktop.csproj
```

<details>
<summary><strong>Leaderboard service (maintainers)</strong></summary>

The desktop reads rankings from `https://ffdb.info/api/leaderboards`; override the host with `FOURFOLD_LEADERBOARD_URL`. It sends nothing, so it needs no server of ours. The service below is no longer used by the desktop.

**Backup:** use PostgreSQL 16+ tools against Neon's direct TLS endpoint, with credentials in `PG*` environment variables. Dumps contain profile IDs and XP data, so keep them private.

```powershell
pg_dump --format=custom --no-owner --no-acl --file=leaderboard.dump
pg_restore --list leaderboard.dump
```

**Restore:** into a new empty database, then check table counts and `/health/ready` before switching the service. Rolling back code doesn't undo migrations, so only deploy images compatible with the current schema.

**Erase:** disconnect clients, disable collection, then purge the four application tables, the provider backups and local caches.

</details>

## Contributors

See [CONTRIBUTORS.md](CONTRIBUTORS.md) for the people whose work has gone into FourFold.

## License

Copyright 2026 Cody Simonds. Licensed under the [Apache License 2.0](LICENSE).
