# Melvor Pilot

Melvor Pilot is an unofficial Windows companion that automates skilling in Melvor Idle 2. It uses an in-game mod to read character state and start activities in the background, including while the dashboard is minimized.

## Download Melvor Pilot 1.0.0

- **[Download for Windows (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.0.0/MelvorPilot-1.0.0.zip)**. Extract the ZIP and open `Melvor Pilot.exe`.
- [Download the source code (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.0.0/MelvorPilot-1.0.0-Source.zip) if you want to inspect or build the project.

[Installation instructions](#install-and-start) · [Release notes](https://github.com/rtzlr/Melvor-Pilot/releases/tag/v1.0.0)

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
4. Close Melvor if it is already open and click **Start Melvor** in Pilot to install the matching automation mod and launch through Steam. If discovery fails, choose `Melvor2.exe` in Settings.
5. Select your character in the game if prompted. To review options before starting automation, enable **Start Melvor with the bot paused** in Settings.

Use **All skills** for the goal queue and autonomous progression. Runnable queued goals take precedence by default. Turn that preference off to put reachable unlocks and passive projects first. Specific skill focus limits work to that skill and supporting activities.

Minimizing Pilot keeps automation running. Closing Pilot ends the automation session. To reconnect while Melvor is running, open Pilot and click **Start bot**. If the dashboard reports a mismatched mod, close the game and use **Start Melvor** again.

## Goals and decisions

Open **Goals and decisions** from the dashboard to give Pilot a list of targets and see how it plans to reach them.

1. Set **Skill focus** to **All skills** and connect a character.
2. In **Goals and decisions**, choose a goal type, search for a target by name, and enter a level, rank, or quantity where applicable.
3. Click **Add goal**. Use **Move up**, **Move down**, or **Remove** to edit the queue, then click **Save queue** to apply your changes.

### Goal types

| Goal | What to choose |
| --- | --- |
| **Skill level** | A skill and the level to reach. |
| **Item stock** | An item and the total quantity to keep in your bank. Existing stock counts toward the target. |
| **Purchase** | A single-purchase shop upgrade. Pilot can plan supported prerequisites, materials, and GP funding. |
| **Recipe unlock** | The item the recipe produces. The goal is complete once a production recipe for that item is unlocked. Use **Item stock** to make a quantity of it. |
| **Guild points** | A skill and a target number of Mastery Guild points. |
| **Guild rank** | A skill and its target Mastery Guild rank. Enter `1` for the first rank. |
| **Thieving loot** | An item and the quantity you want to obtain from eligible Thieving targets. |
| **Quest preparation** | A quest whose supported prerequisites or supplies you want Pilot to prepare. Complete dialogue and turn-ins in the game. |

For example, add **Purchase → Copper Axe Head** and **Skill level → Woodcutting → 20**. Move the purchase to the top and save. Pilot can work on the upgrade's prerequisites or funding when a route is available. If the purchase is blocked, it can work on the next runnable goal while the purchase stays in the queue.

### How Pilot uses the queue

- Runnable queued goals take priority by default. In **Preferences → Goals**, turn off **Run queued goals before automatic progression** to prioritize reachable skill unlocks and passive upgrades.
- Selecting a specific skill puts the queue on hold. Switch back to **All skills** to resume it.
- **Waiting** means a goal is blocked for now, and **Needs you** flags a step that requires your input, such as quest dialogue or a protected ingredient. Read the goal's status for the reason. **Done** means the target was reached.
- **Resume automation after the queue completes** controls whether Pilot returns to automatic progression once all queued targets are reached.

### Reading the decision panel

The panel shows the active queue target and, when available, the alternatives Pilot considered. For a funding goal, it can show your GP shortfall, what eligible bank stock could cover, and estimated times for different routes. It also shows upcoming passive deliveries, reserved items, and when deferred routes will be retried.

Enable **Dry run** in Preferences if you want to inspect proposed actions before letting Pilot act. If a choice surprises you, **More → Copy diagnostics** captures the current goal, decision, and queue status for a bug report.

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

The desktop build writes `work/desktop/Melvor Pilot.exe` and embeds the matching mod. The test switch runs the dashboard smoke test. Proprietary game and loader binaries are obtained from your installation.

See [Version history](work/desktop/CHANGELOG.txt) for the 0.x development milestones and the 1.0 release.
