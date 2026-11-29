# Melvor Pilot

Melvor Pilot is an unofficial Windows companion that automates skilling in Melvor Idle 2. It uses an in-game mod to read character state and start activities in the background, including while the dashboard is minimized.

## Download Melvor Pilot 1.0.2

- **[Download for Windows (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.0.2/MelvorPilot-1.0.2.zip)**. Extract the ZIP and open `Melvor Pilot.exe`.
- [Download the source code (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.0.2/MelvorPilot-1.0.2-Source.zip) if you want to inspect or build the project.

Pilot checks GitHub Releases for updates at startup. Use **More → Check for updates** to install v1.0.2 from an updater-enabled build. Automatic installation can be enabled in the update window and waits for Melvor to close.

[User guide](docs/USER_GUIDE.md) · [Quick installation](#install-and-start) · [Release notes](https://github.com/rtzlr/Melvor-Pilot/releases/tag/v1.0.2)

<img width="984" height="378" alt="image" src="https://github.com/user-attachments/assets/63c6b711-f1c0-4716-8b72-ec524b3f77ca" />


## What it can do

- Train a specific skill and acquire its supplies, or let Pilot plan progression across skilling.
- Queue skill levels, shop purchases, item targets, recipe unlocks, Mastery Guild goals, quest preparation, and Thieving loot. Quest dialogue and turn-ins are handled in the game.
- Unlock reachable skills, plan shop upgrades, and compare funding routes. Pilot prefers eligible processed goods when funding upgrades and can use raw materials when the processed route is unavailable.
- Gather inputs for Hunting traps, keep Agility and Thieving supplied with healing food, and set up Farming plots, herbs, and compost.
- Set independent controls for Farming upkeep, Farming upgrades, Ranching upkeep, and Ranching upgrades. Buying Ranching animals is a separate opt-in.
- Configure spending floors, item reserves, sale approval, training priorities, and character profiles. Use Dry run to review plans before enabling actions.
- See the current goal, activity, funding stock, progress, and next step. The activity log shows transitions and transactions.

## Install and start

1. Use Windows x64 and the Steam version of Melvor Idle 2. Pilot 1.0 targets game version **v0.11.7-alpha**.
2. Install [Melvor Mod Loader](https://www.nexusmods.com/melvoridle2/mods/2) in the game directory.
3. Extract the release ZIP and open **Melvor Pilot.exe**. The dashboard opens idle.
4. Close Melvor if it is already open and click **Start Melvor** in Pilot to install the matching automation mod and launch through Steam. If discovery fails, choose `Melvor2.exe` under **More > Setup and startup**.
5. Select your character in the game if prompted. To review options before starting automation, enable **Start Melvor with the bot paused** under **More > Setup and startup**.

Use **All skills** for the goal queue and autonomous progression. Runnable queued goals take precedence by default. Turn that preference off to put reachable unlocks and passive projects first. Specific skill focus limits training to that skill and supporting activities. Routine Farming and Ranching upkeep can continue during focus. Change this under **Preferences > Passive**.

Minimizing Pilot keeps automation running. Closing Pilot ends the automation session. To reconnect while Melvor is running, open Pilot and click **Start bot**. If the dashboard reports a mismatched mod, close the game and use **Start Melvor** again.

## Goals and decisions

Queue targets such as skill levels, item stock, and shop upgrades. Enable **Queue only** and click **Save queue** to run your goals in order and idle if the next goal is blocked or the list is finished. Use **Live plan** to see route comparisons, blockers, and recovery steps. Save or load reusable queues under **Queue actions**. The [Goals and decisions walkthrough](docs/USER_GUIDE.md#goals-and-decisions) explains both queue modes and all eight goal types.

## Preferences and support

Review bank sale and item protection settings before enabling sale automation. Use the in-game bank lock for items you want to protect. Settings and progress are stored locally. Combat is outside the scope of this release.

For a bug report, copy **More > Copy diagnostics** and include the Pilot version, game version, skill focus, and what you expected to happen. Review the copied text before posting it.

To remove Pilot, close the game, remove `mods\SkillAdvisor` from the game installation, and delete the Pilot executable. Other mods may still need Melvor Mod Loader.

## Build from source

Install PowerShell 7, the Windows .NET Framework compiler, and a local copy of the supported game with the loader installed. From the repository root, run:

```powershell
pwsh -File ./work/compile.ps1 -GameDirectory 'D:\SteamLibrary\steamapps\common\Melvor Idle 2'
pwsh -File ./work/desktop/build.ps1 -Test
```

The desktop build writes `work/desktop/Melvor Pilot.exe` and embeds the matching mod. The test switch runs the unit tests, dashboard smoke test, and updater tests. Proprietary game and loader binaries are obtained from your installation.

Run `pwsh -File ./work/test.ps1` for the unit tests alone. These use PowerShell's bundled compiler and do not require a game installation.

See [Version history](work/desktop/CHANGELOG.txt) for the 0.x development milestones and the 1.0 release.
