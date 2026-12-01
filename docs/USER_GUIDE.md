# Melvor Pilot user guide

This guide covers **Melvor Pilot 1.1.0** for **Melvor Idle 2 v0.11.7-alpha on Windows x64**. Pilot connects to Melvor through a mod and automates skilling while the game is open.

- [Install and connect](#install-and-connect)
- [Use the dashboard](#use-the-dashboard)
- [Action queue](#action-queue)
- [Use Mastery mode](#use-mastery-mode)
- [Set your preferences](#set-your-preferences)
- [Prepare for offline play](#prepare-for-offline-play)
- [Troubleshooting](#troubleshooting)
- [Update or uninstall](#update-or-uninstall)

## Install and connect

1. Install the Steam version of Melvor Idle 2 and follow the [Melvor Mod Loader installation instructions](https://www.nexusmods.com/melvoridle2/mods/2).
2. [Download the Windows ZIP](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.1.0/MelvorPilot-1.1.0.zip), extract it to a folder, and open `Melvor Pilot.exe`.
3. Close Melvor if it's already open. In Pilot, click **Start Melvor**. Pilot installs its matching automation mod and launches the game through Steam.
4. If Pilot asks for a location, choose the folder containing `Melvor2.exe` and click **Start Melvor** again. Select your character in Melvor if prompted.
5. Check the character name in Pilot before enabling automation or editing plans.

For a first session, open **More > Setup and startup**, enable **Start Melvor with the bot paused**, and save before launching. Use **Preferences > Safety > Dry run (preview without taking actions)** to inspect plans. When you're ready, turn off Dry run, apply preferences, and resume if paused.

## Use the dashboard

| Control or display | What it does |
| --- | --- |
| **Mode** | Choose Progression, Mastery, XP per hour, GP per hour, Skill upgrades, or Passive XP. Queue only takes precedence over this setting. |
| **Skill focus** | **All skills** allows the goal queue and automatic progression. A specific skill limits progression to that skill and supporting work, such as getting supplies or meeting its unlock requirements. |
| **Goal, current activity, and next step** | Explain what Pilot is working toward, what Melvor is doing now, and what Pilot expects to do next. A gathering or crafting activity may be one step in a larger plan. |
| **More > Show session details** | Shows additional information such as progress, bank capacity, rates, and estimated time where available. Rates and times are estimates. |
| **Pause bot / Resume bot** | Stop or resume active automation. Wait for the dashboard to confirm the pause before starting a manual action. |
| **More > Activity log** | Shows recent actions, purchases, transitions, and messages. Use **Copy log** to share relevant entries. |
| **More > Setup and startup** | Choose the game folder, set a preferred character, change startup behavior, or reduce dashboard animation. |
| **More > Check for updates** | Check GitHub for a newer build, install it, or opt into automatic installation when Melvor is closed. |

Minimizing Pilot leaves automation running. Closing Pilot ends its current automation session and leaves Melvor open. When you reopen Pilot with a compatible mod already running in Melvor, click **Start bot** to begin a new session.

## Action queue

### Build a queue

1. Connect your character and open **Action queue**. For a flexible queue, set **Skill focus** to **All skills**.
2. Select a goal type. Search by name or game ID and select a result. Enter the target level, rank, or quantity where applicable.
3. Click **Add goal** for each target. Select an entry to move, edit, or remove it. Double-click or press **F2** to edit it in place. Click the highlighted **Apply goal edit** to update the draft or **Cancel edit** to discard changes to that row. **Delete** removes the selected row and **Clear completed** removes finished goals together.
4. Enable **Queue only (run goals in order)** to follow the list from top to bottom. Click **Save queue** to apply the draft to the character shown at the top of the window.

### Choose a goal type

| Goal type | What to enter | What Pilot works toward |
| --- | --- | --- |
| **Reach a level** | A skill and a level | Raise that skill to the target level. You can choose an exact training activity. |
| **Stockpile** | An item and a quantity | Reach that total in your bank. Existing stock counts. |
| **Gather more** | An item and a quantity | Gain that many new units through supported activities after the goal starts. |
| **Run an activity** | An activity and a count | Complete the selected activity the requested number of times. Pilot can acquire inputs for it. |
| **Buy an upgrade** | A single-purchase shop upgrade | Meet supported requirements, acquire materials, raise GP if needed, and buy the upgrade. |
| **Gather upgrade materials** | One shop upgrade or a supported upgrade group | Gather the missing raw inputs, including inputs for crafted ingredients. |
| **Recipe unlock** | The recipe's output item | Unlock a production recipe for the item. Add a **Stockpile** goal if you also want a quantity made. |
| **Guild points** | A skill and a points target | Work on supported Mastery Guild tasks toward the selected points total. |
| **Guild rank** | A skill and a rank number | Work toward the selected Mastery Guild rank. Enter `1` for the first rank. |
| **Thieving loot** | An item and a quantity | Reach the target quantity using eligible Thieving targets. Existing bank stock counts. |
| **Quest preparation** | A quest | Work on supported requirements and supplies. Handle quest dialogue, turn-ins, and unsupported steps in Melvor. |

Add **Buy an upgrade > Copper Axe Head**, then **Reach a level > Woodcutting > 20**. Put the upgrade first and save. With **Queue only** and its default rules, Pilot works on the upgrade or waits for its requirements before starting the level goal. A flexible queue can train Woodcutting while the upgrade is blocked.

### Preview a goal and set its rules

For a level goal, use **Exact activity** to pick the recipe or activity Pilot should use. **Use current activity** fills in the currently running activity when Pilot can identify it. Keep **Any suitable activity** to let Pilot choose the route.

Click **Preview plan** to model the draft against the connected character's bank and unlocks. It uses the goals in the editor and includes the target currently in the goal form. The preview shows estimated gathering and crafting phases, shared stock, GP shortfalls, and available prerequisite details. Wait times for manual steps can change the total. For **Gather upgrade materials**, pick a single upgrade or the telescope upgrade group. Pilot gathers reachable raw inputs and leaves crafting the upgrade ingredients, earning GP, and buying the upgrades for later.

Use **Goal rules** to add an entry condition or an early finish limit. Choose whether a false condition should wait or skip the goal for the current pass. A stop in minutes counts active Pilot time on that goal, including its supply phases.

### Control when the queue runs

Open **Queue actions > Queue behavior** to set what happens while a goal is blocked and when the queue finishes. You can idle, allow progression, or designate a separate fallback goal. Designated fallback goals are excluded from the main queue. Pilot waits if the fallback would use consumable inputs it cannot protect.

**Run from selected goal** saves the draft in Queue only mode and starts from the selected unfinished goal on an active Pilot connection. If Pilot is paused, this explicitly resumes it. **Reset starting point** returns to the first unfinished goal next time you save. **Save queue** alone applies edits without starting or resuming.

Set a queue-wide stock, level, or time limit to stop the queue. With **Repeat**, Pilot stops if a pass makes no progress. You can also choose a named queue to load after the current queue finishes. Pilot stops a chain that returns to a previously visited queue. View outcome reasons on queue rows and use **Live plan** for blocker details.

### Reuse a queue

Use **Queue actions > Save named queue** to keep a local copy with its settings. **Load named queue** replaces the draft. Set a next named queue under **Queue behavior** to run it after the current queue finishes.

Use **Copy queue code** and **Import queue code** to share a queue. Import previews the goals and appends them to the draft. **Save queue as template** and **Add goals from template** provide a text-file workflow for reusing goal rows. Click **Save queue** to apply the draft.

### Understand the order and status

With **Queue only** enabled, Pilot works on the first unfinished goal and steps needed to complete it. By default, Pilot waits and checks again if that goal is blocked, and idles when the queue is empty or complete. Use **Queue behavior** to change those defaults. Skill focus and offline preparation are inactive in this mode.

With **Queue only** turned off, Pilot gives priority to runnable goals by default and can work around a blocked entry. Turn off **Run queued goals before automatic progression** under **Preferences > Goals** to put reachable skill unlocks and passive upgrades first. A specific **Skill focus** puts the flexible queue on hold until you return to **All skills**.

| Status | What to look for |
| --- | --- |
| **Queued** | The target is saved and has no current status from the planner. |
| **Ready** | Pilot found a step it can take toward the target. |
| **Waiting** | The planner can't take a step on this goal right now. Check the goal's status for the reason. |
| **Needs you** | A step requires your attention, such as quest dialogue or a protected ingredient. |
| **Paused by focus** | Switch back to **All skills** to let Pilot work through the queue. |
| **Done** | Pilot recorded the target as reached. |

In flexible mode, use **Resume automation after the queue completes** in **Preferences > Goals** to choose whether Pilot returns to automatic progression when the list finishes.

### Read the live plan

Open the **Live plan** tab to see why Pilot chose a route. When Pilot is blocked, the dashboard and Live plan show what is missing and what to do next.

The panel fills as the session runs. **Current goal** identifies the chosen goal and current step. **Route comparison** can compare alternatives. For an upgrade purchase, it can explain the GP shortfall, what eligible bank stock could cover, and the estimated time to fund it.

**Expected deliveries** shows upcoming passive deliveries. **Reserved items** shows items Pilot is keeping for other work. **Retries** shows deferred routes and when Pilot will check them again. If a large hunt, gather, or crafting step looks unrelated, check the active goal and its prerequisites before changing the queue.

## Use Mastery mode

Choose **Mode > Mastery** on the dashboard, then pick a skill in **Skill focus**. Choose **All skills** to let Pilot compare tasks across the supported skilling guilds. Pilot reads tasks from Melvor's Mastery Guild, checks prerequisites, and works on the activity the task requires. It can switch to another skill to train, gather, or craft supplies for the selected task.

Use **Action queue > Live plan** to inspect the current task or blocker. Turn on **Preferences > Safety > Dry run** to preview the plan. Mastery pauses a flexible queue. If **Queue only** is enabled, saved goals take precedence and the dashboard mode selector is disabled. Combat unlocks for Fletching and Runecrafting must be completed in Melvor. Ranching animal purchases still require the corresponding preference.

## Set your preferences

Open **Preferences** from the dashboard and click **Apply preferences** after making changes.

| Tab | Main settings |
| --- | --- |
| **Goals** | Set your training priority, choose what happens when the queue finishes, and configure skill upgrades and Astrology. |
| **Passive** | Set upkeep and upgrade preferences for Farming and Ranching. **Tend passive skills while another skill is focused** is on by default. |
| **Spending** | Set the GP you want to keep, manage bank sales, set item reserves, and configure bank expansion. Use **Require approval for bank sales** if you want to review proposed sales on the dashboard. Use **Edit item rules** for individual items. |
| **Safety** | Allow health-risk activities, restock food, or preview decisions in Dry run. |
| **Advanced** | Configure toolbelt behavior, Thieving, preferred bait, and offline planning. Pilot plans crafting batches automatically. |
| **Profiles** | Import or export preferences for the profile shown in the window. Check the character name before applying settings. |

For an item you want to protect, open **Spending > Edit item rules**. Choose a quantity to keep, **Never sell**, or **Never consume or sell**. Use **Apply item rules** and then **Apply preferences**. You can also lock valuables in the game bank. Review your sale settings before enabling sales of unclassified items.

## Prepare for offline play

Use **Action queue > Queue actions > Prepare offline** to hand off to a supported, input-free gathering activity. Wait for Pilot to confirm the activity started, then leave it running when you exit Melvor. **Offline planning horizon (hours)** controls the estimate shown in Pilot. Melvor handles the offline activity and bank limits.

If the handoff says a manual action is running, stop that action in Melvor and try again. On your return, start or resume Pilot to continue managing goals.

## Troubleshooting

| If you see this | Try this |
| --- | --- |
| **Mod update needed** | Close Melvor and use Pilot's **Start Melvor** button to install the matching mod. |
| Pilot can't find Melvor or asks for the loader | Check **More > Setup and startup** for the folder containing `Melvor2.exe`. Install Melvor Mod Loader in that game folder. |
| Pilot is waiting for a character | Open or select your character in Melvor. If you pinned a character in **More > Setup and startup**, check that the save is available. |
| A queued target is ignored | For an edited row, click **Apply goal edit**, then **Save queue**. Read the first unfinished goal's status. For a flexible queue, select **All skills**. Check Dry run, pause state, and the relevant preferences. |
| An upgrade or stock goal stalls | Check the decision panel for reserved ingredients, sale approval, gold or bank limits, or an unmet requirement. A later goal may run while the blocked one stays queued. |
| A manual action is still running | Stop the action in Melvor if you want Pilot to take over immediately. |
| You want to report a problem | Use **More > Copy diagnostics**. Include the Pilot and game versions, the goal you queued, and what happened. Review copied text before sharing. |

## Update or uninstall

The original 1.0.0 executable needs a one-time manual update. Close Pilot and Melvor, extract the [updater-enabled Windows ZIP](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.1.0/MelvorPilot-1.1.0.zip), and open the new executable.

The updater-enabled build checks GitHub at startup. To check manually, select **More > Check for updates**. If a newer build is available, close Melvor and click **Install update**. Pilot downloads and verifies the ZIP, replaces its executable, and restarts. It restores the previous executable if the new build fails to start.

For unattended installation, enable **Automatically install updates when Melvor is closed** in the update window. If Melvor is running, Pilot waits for it to close. After Pilot restarts, click **Start Melvor** to install the matching in-game mod and start the game. Profiles and queues stay in the existing local settings folder.

To uninstall, close Melvor and Pilot, remove the `mods\SkillAdvisor` folder from the Melvor installation, and delete the Pilot executable. Keep Melvor Mod Loader installed if other mods use it.

[Back to the README](../README.md) / [Release notes](https://github.com/rtzlr/Melvor-Pilot/releases/tag/v1.1.0)
