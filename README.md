# Melvor Pilot | Melvor Idle 2 Skilling Automation

Cook through the fish in your bank, then automatically switch to Fishing. Melvor Pilot is an unofficial Windows companion for Melvor Idle 2 that can follow your Action queue, work through Mastery Guild tasks, or plan skilling progression while minimized.

**[Download Melvor Pilot 1.2.0 for Windows (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.2.0/MelvorPilot-1.2.0.zip)**

[Project website](https://rtzlr.github.io/Melvor-Pilot/) · [Action queue tutorial](https://rtzlr.github.io/Melvor-Pilot/action-queue/) · [User guide](docs/USER_GUIDE.md) · [What's new in 1.2.0](https://github.com/rtzlr/Melvor-Pilot/releases/tag/v1.2.0) · [Source package (.zip)](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.2.0/MelvorPilot-1.2.0-Source.zip)

**Requirements** · Windows x64, the latest Steam version of Melvor Idle 2, and [Melvor Mod Loader](https://www.nexusmods.com/melvoridle2/mods/2).

<img width="984" height="378" alt="The Melvor Pilot dashboard showing the current goal, activity, and next step" src="https://github.com/user-attachments/assets/63c6b711-f1c0-4716-8b72-ec524b3f77ca" />

## Start in four steps

1. Install Melvor Mod Loader in your game folder.
2. Extract the Windows ZIP and open **Melvor Pilot.exe**.
3. Close Melvor if it is open, then click **Start Melvor** in Pilot. This installs the matching mod and launches the game through Steam.
4. Select your character in Melvor if prompted. Check the character name on the Pilot dashboard.

To review everything before automation starts, set **More > Setup and startup > Start Melvor with the bot paused** before clicking **Start Melvor**. If you already have Pilot installed, use **More > Check for updates**. After updating, close Melvor and use **Start Melvor** to load the new mod.

## Pick how much to automate

| I want to… | What to set |
| --- | --- |
| Let Pilot choose my goals | Use **Progression** with **All skills** and **Queue only** off. Pilot plans training, unlocks, upgrades, and supplies. |
| Train one skill | Choose a **Skill focus**. Pilot can use other skills to gather or make the supplies it needs. **XP per hour** and **GP per hour** use that focus. |
| Do a list of goals in order | Open **Action queue**, add your goals, enable **Queue only**, and click **Save queue**. By default, Pilot waits on a blocked goal and idles when the list is finished. |
| Mix my goals with free progression | Use **All skills** with **Queue only** off. Check the priority and finish settings under **Preferences > Goals**. |
| Work on Mastery Guild tasks | Choose **Mastery** and select a skill or **All skills**. Pilot compares tasks and prepares their supplies. |
| See what Pilot would do | Turn on **Preferences > Safety > Dry run**, then open **Action queue > Live plan** in an active Pilot session. |

For a first queue, add **Stockpile** for an item you want, then add a **Reach a level** goal. Open **Preview plan** before saving to see which ingredients and activities Pilot expects to need. Once it's running, **Live plan** shows what it picked, what's holding it up, and when it'll check again.

## Updates and support

- View the [user guide](docs/USER_GUIDE.md) for queue examples, spending controls, passive skills, Mastery, and troubleshooting.
- If something goes wrong, use **More > Copy diagnostics** and include your goal, mode, and what happened. Review the copied text before sharing.
- To reconnect while Melvor is open, click **Start bot** with a matching mod loaded. If Pilot reports a mismatch, close Melvor and click **Start Melvor**.

## Build from source

Use PowerShell 7 on Windows with the .NET Framework compiler and the supported game and loader installed. From the repository root:

```powershell
$game = 'D:\SteamLibrary\steamapps\common\Melvor Idle 2'
pwsh -File ./work/compile.ps1 -GameDirectory $game
pwsh -File ./work/desktop/build.ps1 -Test -GameDirectory $game
```

The desktop build writes `work/desktop/Melvor Pilot.exe` and embeds the matching mod. **-Test** runs the unit, supply-planner, dashboard, and updater checks. For the unit suite alone, run `pwsh -File ./work/test.ps1`. The build uses game and loader assemblies from your installation.

[Version history](work/desktop/CHANGELOG.txt)
