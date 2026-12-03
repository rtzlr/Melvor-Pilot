# Melvor Pilot 1.2.0 user guide

Melvor Pilot runs skilling activities in Melvor Idle 2. Start with one goal or one skill, and use **Live plan** to see how Pilot gets there.

[Install and start](#install-and-start) · [Choose a mode](#choose-a-mode) · [Action queue](#action-queue) · [Mastery](#use-mastery-mode) · [Preferences](#set-your-preferences) · [Troubleshooting](#troubleshooting)

## Install and start

1. Use Windows x64 and the Steam version of **Melvor Idle 2 v0.11.8-alpha.1** (build 27079290). Install [Melvor Mod Loader](https://www.nexusmods.com/melvoridle2/mods/2) in the game folder.
2. [Download the Windows ZIP](https://github.com/rtzlr/Melvor-Pilot/releases/download/v1.2.0/MelvorPilot-1.2.0.zip), extract it, and open **Melvor Pilot.exe**.
3. For a first run, enable **More > Setup and startup > Start Melvor with the bot paused** if you want to inspect your settings before running automation.
4. Close Melvor, then click **Start Melvor** in Pilot to install the matching mod and launch through Steam. If asked, point Pilot to the folder containing `Melvor2.exe`.
5. Select your character in Melvor if prompted. Check the character shown on the Pilot dashboard before saving settings or running a queue. Click **Resume bot** when ready if you started paused.

Minimizing Pilot keeps it running. Closing Pilot ends the automation session and leaves the game open. If you reopen Pilot with the matching mod still running, click **Start bot**. Pilot waits while you're already running a manual activity. To take over during automation, click **Pause bot** and wait for confirmation before starting your own action.

## Choose a mode

| Mode | When to use it |
| --- | --- |
| **Progression** | Let Pilot choose skilling goals, unlocks, upgrades, and supplies. |
| **XP per hour** | Favor training XP for the time spent, including preparation. |
| **GP per hour** | Compare ways to make gold. Set **Skill focus** to limit the income activity to one skill. Pilot can prepare its supplies using other skills. |
| **Skill upgrades** | Favor reachable shop upgrades and work toward their requirements. |
| **Passive XP** | Favor passive skilling setup and upkeep. |
| **Mastery** | Work toward Mastery Guild tasks. See [Use Mastery mode](#use-mastery-mode). |

Use **All skills** to give Pilot a wider range of options. A specific **Skill focus** pauses a flexible queue and lets Pilot prioritize that skill and its prerequisites. Routine Farming and Ranching can continue if enabled in **Preferences > Passive**.

**Queue only** takes precedence over the dashboard mode. **Dry run** is a safety setting you can use with a queue or any mode. Enable it under **Preferences > Safety**, apply the setting, and start or resume Pilot. Open **Action queue > Live plan** to see what would happen. Dry run previews decisions without running actions, spending GP, or updating live queue progress.

## Action queue

### Build and check a queue

1. Open **Action queue** and choose a goal type. Search by item, activity, or skill name, then enter the target.
2. Click **Add goal** for each row. Double-click a row or press **F2** to edit it, then use **Apply goal edit** to keep your changes in the draft.
3. Click **Preview plan** to estimate steps, including ingredients, purchases, prerequisites, and shared bank stock. Some waits and outcomes depend on what happens in the game.
4. Enable **Queue only (run goals in order)** if you want strict ordering. Click **Save queue** to apply the draft. Saving does not start or resume a paused session.

| Goal type | What it does |
| --- | --- |
| **Reach a level** | Trains to the chosen level. Choose an **Exact activity** to require a specific recipe or activity, or leave **Any suitable activity** selected. |
| **Stockpile** | Reaches a bank total. Items you already own and items obtained through manual play or passive deliveries count. |
| **Gather more** | Acquires a new quantity through Pilot's own supported activities. |
| **Run an activity** | Counts successful completions of the selected activity while Pilot runs it. Pilot can get materials unless a stock-depletion rule stops the activity. |
| **Buy an upgrade** | Meets supported unlocks and material requirements, raises GP if needed, and buys the selected single-purchase upgrade. |
| **Gather upgrade materials** | Collects raw inputs for a supported upgrade or group, such as telescope upgrades. Crafting, GP earning, and purchases are left for later. If an ingredient must be bought, Pilot shows it as missing. |
| **Recipe unlock** | Works toward unlocking a recipe by its output item. Add a **Stockpile** goal to produce a quantity after unlocking it. |
| **Guild points** or **Guild rank** | Works on supported Mastery Guild tasks toward the points target or rank. Use `1` for the first rank. |
| **Thieving loot** | Reaches an item total using eligible Thieving targets. Existing bank stock counts. |
| **Quest preparation** | Works on supported requirements and supplies. Complete dialogue, turn-ins, and unsupported steps in Melvor. |

**Updating from 1.1.0?** Partially completed **Gather more** goals begin counting from zero. The older tracking could include items acquired during manual play.

### Example · Cook through your fish, then fish

1. Add **Run an activity** and select the cooking recipe.
2. Open **Goal rules** and set **Finish early when > Stock remaining** to the recipe's raw fish, with the amount you want to leave in the bank.
3. Add a Fishing goal next, enable **Queue only**, and save. Pilot advances when it reaches the threshold or cannot cook another run with the usable stock.

### Decide what happens next

- **Queue only** works on the first unfinished goal, including its prerequisites. It waits on a blocker and idles at the end by default. Offline preparation is unavailable in this mode.
- **Flexible queue** works with **All skills** and **Queue only** off. Pilot can skip over blocked work and run other goals. **Preferences > Goals** controls whether queued goals or automatic priorities go first, and whether automatic work resumes afterward.
- **Goal rules** set a condition for starting a row or finishing it early. A false start condition can wait or skip the row for that pass. Time limits count active work on the goal, including supply steps.
- **Queue actions > Queue behavior** sets what to do when blocked or finished. Choose idle, automatic progression, or a designated fallback goal. You can also add a queue-wide stop, repeat a pass, or chain to a named queue. Repeat stops if a pass makes no progress, and chains stop when they revisit a queue.
- **Run from selected goal** saves the draft in Queue only and starts from the selected row on an active connection. It can resume a paused session. **Reset starting point** returns to the first unfinished row when you next save.
- **Save named queue**, **Load named queue**, **Copy queue code**, and **Import queue code** are under **Queue actions**. Import appends a previewed queue to the draft. Templates reuse goal rows. Click **Save queue** to apply any draft changes.

Pending stockpile goals reserve items they need. Once a stockpile is marked done, later goals can use it unless another reservation or item protection applies. In a flexible queue, separately enabled passive upkeep can continue after a queue-wide stop.

### Read the live plan

| What you see | What it tells you |
| --- | --- |
| **Mode**, **Current goal**, and **Route comparison** | Which rules Pilot is following, what it's trying to reach, and why it picked this route when comparisons are available. |
| **Waiting on** and **What to do next** | A blocker and a possible next step, such as missing supplies, an unlock, or sale approval. |
| **Reserved items**, **Expected deliveries**, and **Retries** | What other work needs from your bank, what passive skills will deliver, and which failed routes are on cooldown. |
| **Replanning** | When Pilot will check again. A productive batch is usually kept until its next checkpoint. |

The queue can mark a row **Ready**, **Waiting**, **Needs you**, **Skipped**, or **Done**. A row **Paused by focus** becomes eligible again when you return to **All skills**. Estimated route rates and the observed session wallet rate cover different time periods. Session wallet changes include sales and spending.

## Use Mastery mode

Choose **Mastery** on the dashboard and select a skill or **All skills**. Pilot compares reachable tasks by expected completion time, including supplies across later batches. It can use other skills for prerequisites. Pet hunts serve as fallback work when predictable tasks aren't available.

Mastery pauses a flexible queue. Queue Only takes precedence. Combat requirements, such as the Fletching and Runecrafting unlocks, are completed in Melvor. Automatic Ranching animal purchases still require their own preference.

## Set your preferences

Click **Apply preferences** after making changes.

| Tab | What to look for |
| --- | --- |
| **Goals** | Queue priority, whether to resume after a queue, skill upgrades, and Astrology. |
| **Passive** | Separate upkeep and upgrade controls for Farming and Ranching. **Tend passive skills while another skill is focused** also allows short supply restocks between goals. |
| **Spending** | GP floor, bank expansion, sale approval, and item rules. |
| **Safety** | Health-risk activities, food restocking, and Dry run. |
| **Advanced** | Toolbelt settings, Thieving priority, preferred fishing bait, and offline planning. |
| **Profiles** | Import and export local preferences for the displayed character. |

Use the in-game bank lock for protected stock. Under **Spending > Edit item rules**, you can set a retained quantity, **Never sell**, or **Never consume or sell**. Save the rules, then apply preferences. **Require approval for bank sales** displays a sale proposal on the dashboard before Pilot executes it.

In **GP per hour**, Pilot uses the amount of each item present when gold planning began as a sale floor. Eligible opening stock can still be used in recipes. Items acquired above that floor, including manual deposits and deliveries, can qualify for sale. Enable **Let GP per hour sell existing bank surplus** to allow sales below the opening-stock floor, subject to your other sale rules.

## Prepare for offline play

Use **Action queue > Queue actions > Prepare offline** to start a supported gathering activity that can run without supplies. Wait for Pilot's confirmation, then leave the activity running when you close Melvor. The game handles offline progress and bank limits. The **Offline planning horizon** controls the estimate in Pilot. If a manual action is already running on your return, Pilot waits for it.

## Troubleshooting

| Problem | What to try |
| --- | --- |
| **Mod update needed** | Close Melvor and click **Start Melvor** in the updated Pilot. |
| Pilot can't find the game or loader | Check the game folder under **More > Setup and startup**. Confirm that Melvor Mod Loader is installed there. |
| Pilot is waiting for a character | Select your character in the game and check the preferred character setting if you use it. |
| An edited goal didn't run | Click **Apply goal edit**, then **Save queue**. Check **Live plan** for a blocker, pause, or Dry run. Use **All skills** for a flexible queue. |
| The goal needs an ingredient you already own | Check **Reserved items** and your in-game bank locks. Another row or an item rule may be protecting it. |
| Pilot paused when you took over | Finish the manual activity, then click **Resume bot**. |
| You want to report a problem | Use **More > Copy diagnostics**. Include your versions, goal, and what you expected, and review the copied text before sharing. |

## Update or uninstall

In an updater-enabled build, use **More > Check for updates** or enable automatic installation in that window. Updates wait until Melvor closes, and Pilot verifies the downloaded ZIP. If the new executable fails during startup, the updater restores the previous one. After updating, use **Start Melvor** to install the matching mod. If your older build has no updater, download and extract the [latest Windows ZIP](https://github.com/rtzlr/Melvor-Pilot/releases/latest).

To uninstall, close both apps, remove `mods\SkillAdvisor` from the Melvor installation, and delete the Pilot executable. Other mods may still need Melvor Mod Loader.
