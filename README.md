# Melvor Pilot

Melvor Pilot is an unofficial Windows companion for Melvor Idle 2 skilling. Let Pilot plan and run your progression, give it a list of goals, work through Mastery Guild tasks, or preview its next decision. Automation runs in the background through an in-game mod, including while the dashboard is minimized.

## Download Melvor Pilot 1.1.0

- **[Download for Windows (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.1.0/MelvorPilot-1.1.0.zip)**. Extract the ZIP and open `Melvor Pilot.exe`.
- [Download the source code (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.1.0/MelvorPilot-1.1.0-Source.zip) if you want to inspect or build the project.

Pilot checks GitHub Releases for updates at startup. Use **More > Check for updates** to install v1.1.0 from an updater-enabled build. Automatic installation can be enabled in the update window and waits for Melvor to close.

[User guide](docs/USER_GUIDE.md) / [Quick installation](#install-and-start) / [Release notes](https://github.com/rtzlr/Melvor-Pilot/releases/tag/v1.1.0)

<img width="984" height="378" alt="image" src="https://github.com/user-attachments/assets/63c6b711-f1c0-4716-8b72-ec524b3f77ca" />


## Choose how much to automate

| How you want to play | What to set in Pilot |
| --- | --- |
| **Let Pilot run progression** | Select **All skills**, turn off **Queue only**, and leave the queue empty. Pilot chooses goals and works on the skills, unlocks, upgrades, and supplies needed for them according to your preferences. Pick a specific **Skill focus** to narrow training to that skill and the activities that support it. |
| **Work through your own goals** | In **Action queue > Queue**, add targets such as a skill level, an item stockpile, or a shop upgrade. Enable **Queue only** and click **Save queue**. Pilot handles prerequisites and works through your goals in order. The default is to wait when blocked and idle when finished. |
| **Mix your goals with automatic progression** | Use **All skills** and leave **Queue only** off. Pilot normally prioritizes runnable queued goals and can continue with automatic progression if none are runnable. Change that priority under **Preferences > Goals**. |
| **Work on Mastery Guild tasks** | Choose **Mode > Mastery** on the dashboard and select a skill or **All skills**. Pilot works on the Guild's tasks and can train, gather, or craft in other skills to prepare. |
| **Preview decisions with Dry run** | Enable **Preferences > Safety > Dry run** and apply preferences. Start or resume Pilot with your character loaded, then open **Action queue > Live plan**. Inspect the goal Pilot would pick, its next step, route comparisons, and blockers where available. Dry run works with automatic progression, Mastery, or your own queue and previews decisions without carrying them out. |

[Mastery mode walkthrough](docs/USER_GUIDE.md#use-mastery-mode)

## What it can do

- Train a specific skill and acquire its supplies, or let Pilot plan progression across skilling.
- Queue skill levels, shop purchases, stockpiles, newly gathered items, activity counts, raw upgrade materials, recipe unlocks, Mastery Guild goals, quest preparation, and Thieving loot. Quest dialogue and turn-ins are handled in the game.
- Unlock reachable skills, plan shop upgrades, and compare funding routes. Pilot prefers eligible processed goods when funding upgrades and can use raw materials when the processed route is unavailable.
- Gather inputs for Hunting traps, keep Agility and Thieving supplied with healing food, and set up Farming plots, herbs, and compost.
- Set independent controls for Farming upkeep, Farming upgrades, Ranching upkeep, and Ranching upgrades. Buying Ranching animals is a separate opt-in.
- Configure spending floors, item reserves, sale approval, training priorities, and character profiles. Use Dry run to review plans before enabling actions.
- See the current goal, activity, funding stock, progress, and next step. The activity log shows transitions and transactions.

## Install and start

1. Use Windows x64 and the Steam version of Melvor Idle 2. Pilot 1.1.0 targets game version **v0.11.7-alpha**.
2. Install [Melvor Mod Loader](https://www.nexusmods.com/melvoridle2/mods/2) in the game directory.
3. Extract the release ZIP and open **Melvor Pilot.exe**. The dashboard opens idle.
4. Close Melvor if it is already open and click **Start Melvor** in Pilot to install the matching automation mod and launch through Steam. If discovery fails, choose `Melvor2.exe` under **More > Setup and startup**.
5. Select your character in the game if prompted. To review options before starting automation, enable **Start Melvor with the bot paused** under **More > Setup and startup**.

Routine Farming and Ranching upkeep can continue during skill focus. Change this under **Preferences > Passive**.

Minimizing Pilot keeps automation running. Closing Pilot ends the automation session. To reconnect while Melvor is running, open Pilot and click **Start bot**. If the dashboard reports a mismatched mod, close the game and use **Start Melvor** again.

## Action queue

Use **Queue** to build your plan. Set targets such as gathering 500 new items, running a recipe 100 times, or gathering raw materials for telescope upgrades. Click **Apply goal edit** after editing a row, then **Save queue** to apply the draft. **Preview plan** estimates the gathering, crafting, requirements, and GP needed. Use **Queue actions** to save named queues, share codes, start at a selected goal, and set fallback, repeat, or stop rules.

Open **Live plan** to see what Pilot is working toward, compare routes, or find out how to resolve a blocker. See the [Action queue walkthrough](docs/USER_GUIDE.md#action-queue) for examples and all available goal types.

## Preferences and support

Review bank sale and item protection settings before enabling sale automation. Use the in-game bank lock for items you want to protect. Settings and progress are stored locally. Combat prerequisites such as the Fletching and Runecrafting unlocks are completed in Melvor.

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

See [Version history](work/desktop/CHANGELOG.txt) for development milestones and public releases.
