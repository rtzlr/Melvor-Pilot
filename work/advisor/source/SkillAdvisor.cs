using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using MelvorModLoader;

public sealed partial class SkillAdvisor : IMod
{

    readonly GoalRunner runner = new();
    readonly AutoLoad autoLoad = new();
    readonly List<GoalRunner.Goal> choices = new();
    bool automatic;
    Game session;
    string focus = "All skills";
    string lastPlan = "";
    string lastNode = "";
    string lastTool = "";
    string toolKey = "";
    int bankPressure;
    string preparingTool;
    (string Skill,int Level)? preparedTarget;
    string afterStudy="";
    ExperienceComponent trainingExperience;
    int trainingLevel;
    internal static readonly string[] SkillNames = {"Agility","Astrology","Beastcrafting","Cooking","Crafting","Farming","Firemaking","Fishing","Fletching","Herblore","Hunting","Mining","Ranching","Runecrafting","Smithing","Thieving","Woodcutting"};
    int finished;
    long began;
    double startingXp;
    long? startingGold;
    string lastTrace="";
    string loggedTransaction="";
    readonly Dictionary<string,long> deferred = new();
    string fundingRouteFilter;
    IReadOnlyDictionary<string,long> gpOpeningStock;
    string sessionStats="";
    string purpose="";
    string pilotSession="";
    string profileId="";
    string queueText="", queueProgress="";
    bool queueOnly;
    (string Id,string Skill,Item Product) queueUpkeep;
    List<GoalWorkspace.Entry> queue=new();
    HashSet<string> completedQueue=new(StringComparer.Ordinal);
    string queueStatus="", previewDecision="", offlineSummary="";
    string blockerReason="", blockerAction="";
    long nextQueueCatalog;
    readonly List<string> queueRows=new();
    bool offlineRequested;
    ActionStep offlineAction;
    string autoLoadController="";
    static string StatePath(string file) => Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),"MelvorSkillAdvisor",file);
    string acknowledgement="", acknowledgementId="", persistenceWarning="";
    string connectionId=Guid.NewGuid().ToString("N");
    bool pauseAcknowledgementPending;
    string SetMode(bool enabled)
    {
        if(enabled && runner.Stopping) return "Resume blocked while the previous action is stopping.";
        preparedTarget=null;
        afterStudy="";
        trainingExperience=null;
        automatic=enabled;
        if (!enabled) {
            runner.Stop("Paused by you.");
            BankSales.ResetApproval();
        }
        persistenceWarning="";
        if(enabled && began==0 && session!=null) BeginSession(session);
        next=0;
        return enabled ? "Resume acknowledged" : runner.Stopping ? "Pause received. Waiting for the action to stop." : "Pause confirmed";
    }
    void UpdatePilotSession(Game game,string id,bool startPaused)
    {
        if(id==pilotSession) return;
        if(pilotSession.Length>0) {
            SetMode(false);
            pilotSession="";
            began=0;
            sessionStats="";
            preparingTool=null;
            lastPlan="";
            RuntimeState.Log("Pilot closed. Automation stopped.");
        }
        if(runner.Stopping) return;
        pilotSession=id;
        BankSales.ResetApproval();
        connectionId=Guid.NewGuid().ToString("N");
        acknowledgement=acknowledgementId=persistenceWarning="";
        pauseAcknowledgementPending=false;
        if(id.Length==0) return;
        automatic=!startPaused;
        if(automatic) BeginSession(game);
    }
    double TotalXp(Game game) => game.LeveledEntities.Where(s=>SkillNames.Contains(s.Id.Split(':').Last())).Sum(s=>s.Experience.Xp);
    void BeginSession(Game game) {
        ReadOfflineReturn(game);
        began=System.Environment.TickCount64;
        startingXp=TotalXp(game);
        startingGold=null;
        deferred.Clear();
        RuntimeState.Log("Automation started for "+game.CharacterName);
        finished=0;
        lastNode="";
        lastTool="";
        sessionStats="";
        purpose="";
    }
    void ReceiveCommand()
    {
        string directory=StatePath("commands");
        if(!Directory.Exists(directory)) return;
        foreach(var path in Directory.EnumerateFiles(directory,"*.cmd").OrderBy(f=>f,StringComparer.Ordinal).Take(64)) {
            string[] data=new FileInfo(path).Length<=65536 ? File.ReadAllLines(path) : Array.Empty<string>();
            string id=Path.GetFileNameWithoutExtension(path);
            if(pilotSession.Length==0 || data.Length!=2 || data[0]!=connectionId || IsExpired(id) ||
                StringComparer.Ordinal.Compare(id,acknowledgementId)<=0) {
                File.Delete(path);
                continue;
            }
            ProcessCommand(data[1]);
            acknowledgementId=id;
            File.Delete(path);
            break;
        }
    }

    void ProcessCommand(string cmd)
    {
        pauseAcknowledgementPending=false;
        if(cmd=="RETRY_STOP") {
            runner.RetryStop();
            pauseAcknowledgementPending=runner.Stopping;
            acknowledgement=runner.Stopping ? "Still waiting for "+runner.StoppingAction+" to stop." : "Stop confirmed";
        }
        else if(cmd.StartsWith("APPROVE_SALE=",StringComparison.Ordinal)) {
            acknowledgement=automatic && !RuntimeState.Options.DryRun && BankSales.ApproveSale(cmd.Substring(13))?
                "Exact sale approved.":"Sale changed or is no longer pending.";
        }
        else if(cmd.StartsWith("SKIP_SALE=",StringComparison.Ordinal))
            acknowledgement=BankSales.DeferSale(cmd.Substring(10))?"Sale deferred for two minutes.":"That sale has already changed.";
        else if(cmd=="OFFLINE") {
            if(queueOnly) acknowledgement="Turn off Queue only before preparing an offline action.";
            else if(RuntimeState.Options.DryRun) acknowledgement="Turn off Dry run before handing off an action.";
            else {
                SetMode(false);
                offlineRequested=true;
                acknowledgement="Preparing an action for offline play.";
            }
        }
        else if(cmd=="PAUSE" || cmd=="RESUME") {
            offlineRequested=false;
            if(cmd=="PAUSE" && queue.Count>0)SaveQueueCheckpoint();
            acknowledgement=SetMode(cmd=="RESUME");
            pauseAcknowledgementPending=cmd=="PAUSE" && runner.Stopping;
        }
        else if(cmd.StartsWith("FOCUS=",StringComparison.Ordinal)) {
            string requested=cmd.Substring(6);
            if(queueOnly) acknowledgement="Queue only is active. Skill focus applies when it is turned off.";
            else if(requested!="All skills" && !SkillNames.Contains(requested)) acknowledgement="Unknown skill focus.";
            else {
                if(requested!=focus) {
                    FundingBatch.Clear();
                    focus=requested;
                    masteryTask=null;masteryCrop=null;
                    preparingTool=null;
                    runner.Stop("Focus changed to "+focus);
                    preparedTarget=null;
                    trainingExperience=null;
                    interruptedAction=null;
                    afterStudy="";
                    BankSales.ResetApproval();
                    try { File.WriteAllText(StatePath("focus.txt"),requested); }
                    catch(IOException) { persistenceWarning="Could not save the focus for the next launch."; }
                    catch(UnauthorizedAccessException) { persistenceWarning="Could not save the focus for the next launch."; }
                }
                acknowledgement="Focus set to "+focus;
            }
        } else acknowledgement="Unknown command.";
        RuntimeState.Log(acknowledgement);
        next=0;

    }
    static bool IsExpired(string id) {
        int dash=id.IndexOf('-');
        return dash<0 || !long.TryParse(id.AsSpan(0,dash),out long ticks) ||
            Math.Abs((decimal)DateTime.UtcNow.Ticks-ticks)>TimeSpan.FromMinutes(2).Ticks;
    }
    string requestedSale="";
    long offlineDeadline;
    static long WalletGold(Game game) =>
        game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity) && entity is BankEntity bank &&
        game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById("MelvorBase:GoldPieces",out var gp)
        ? bank.Wallet.GetQuantity(gp) : 0;

    void ReadOfflineReturn(Game game)
    {
        var record=RuntimeState.ReadProfile("offline-handoff.txt").Split('\t');
        var invariant=System.Globalization.CultureInfo.InvariantCulture;
        if(record.Length!=4 || !long.TryParse(record[0],out long start) ||
            !double.TryParse(record[1],System.Globalization.NumberStyles.Float,invariant,out double xp) ||
            !long.TryParse(record[2],out long gold) || start>DateTime.UtcNow.Ticks || start<DateTime.MinValue.Ticks) return;
        var duration=TimeSpan.FromTicks(DateTime.UtcNow.Ticks-start);
        offlineSummary=$"Since leaving {record[3]} running ({GoalRunner.Duration(duration.TotalSeconds)}): "+
            $"{Math.Max(0,TotalXp(game)-xp):N0} XP and {WalletGold(game)-gold:+#,0;-#,0;0} GP net.";
        try { RuntimeState.WriteProfile("offline-handoff.txt",""); }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }

    void PrepareOffline(Game game)
    {
        void Finish(string message) {
            offlineSummary=message;
            offlineRequested=false;
            offlineAction=null;
            RuntimeState.Log(message);
        }
        if(offlineAction!=null) {
            if(offlineAction.IsRunning()) {
                try {
                    RuntimeState.WriteProfile("offline-handoff.txt",FormattableString.Invariant(
                        $"{DateTime.UtcNow.Ticks}\t{TotalXp(game):R}\t{WalletGold(game)}\t{PilotSnapshot.SingleLine(offlineAction.Name).Replace('\t',' ')}"));
                }
                catch(IOException) { persistenceWarning="Could not save the offline return baseline."; }
                catch(UnauthorizedAccessException) { persistenceWarning="Could not save the offline return baseline."; }
                Finish(offlineSummary+" Leave the action running when you exit Melvor.");
            } else if(System.Environment.TickCount64>=offlineDeadline) {
                Finish("Melvor did not start the proposed offline action.");
            }
            return;
        }
        if(game.ActionManager.ActiveActions.Any()) {
            Finish("Stop the current manual action before handing off to offline play.");
            return;
        }
        var entry=FirstPending();
        var routes=Gathering.DirectIncome(game).Where(r=>r.Step.CanStart() && (focus=="All skills" || r.Step.SourceSkill==focus));
        string preferredSkill=entry is {Kind:"Skill level"}?entry.Target.Split(':').Last():focus;
        var chosen=routes.OrderByDescending(r=>r.Drops.Any(d=>entry is {Kind:"Item stock"} &&
            (d.Key.Id.Equals(entry.Target,StringComparison.OrdinalIgnoreCase) ||
             d.Key.LocalId.Equals(entry.Target,StringComparison.OrdinalIgnoreCase) ||
             d.Key.DisplayName.GetPluralText(1).Equals(entry.Target,StringComparison.OrdinalIgnoreCase))))
            .ThenByDescending(r=>preferredSkill.Equals(r.Step.SourceSkill,StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(r=>r.Drops.Sum(d=>d.Value*(d.Key.SellsFor?.Quantity??0))).FirstOrDefault();
        if(chosen==null) { Finish("No input-free gathering action is available for offline play."); return; }
        offlineAction=chosen.Step;
        offlineDeadline=System.Environment.TickCount64+5000;
        var expected=chosen.Drops.OrderByDescending(d=>d.Value).FirstOrDefault();
        int hours=RuntimeState.Options.OfflineHours;
        offlineSummary=$"{offlineAction.Name} prepared. Estimated {expected.Value*hours*3600:N0} {expected.Key?.DisplayName.GetPluralText(2)} in {hours}h before bank limits.";
        offlineAction.Start();
    }
    const long ReviewInterval = 30000;
    long next, nextActionCheck, nextReview;
    readonly string snapshot = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "MelvorSkillAdvisor", "live.txt");

    void Publish(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(snapshot));
            string temp = snapshot + "." + System.Environment.ProcessId + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, snapshot, true);
        }
        catch(IOException) { }
        catch(UnauthorizedAccessException) { }
    }

    bool AvailableGoal(GoalRunner.Goal goal)=>goal!=null &&
        AvailableRoute(goal.RetryKey ?? goal.Name);
    bool AvailableRoute(string key)=>
        (fundingRouteFilter==null || !key.StartsWith("gold:",StringComparison.Ordinal) || key==fundingRouteFilter) &&
        deferred.GetValueOrDefault(key)<=System.Environment.TickCount64;

    void RecordFailure()
    {
        if(runner.FailedGoal is not { } name) return;
        long retry=System.Environment.TickCount64+60000;
        if(runner.FailedSource is { } source) deferred[source]=retry;
        else deferred[name]=retry;
        RuntimeState.Log("Deferred "+name+" for 60s. "+runner.Status);
    }
    public void OnLoad(ModContext ctx)
    {
        RuntimeState.ReloadOptions();
        runner.MaxBatchRuns=RuntimeState.Options.CraftBatch;
        string saved=RuntimeState.Read("focus.txt");
        if(SkillNames.Contains(saved)) focus=saved;
        string lastError = "";
        // A process-always scene timer does not depend on rendering or the desktop window.
        var timer=AutomationClock.Create();
        ctx.Tree.Root.CallDeferred(Godot.Node.MethodName.AddChild,timer);
        long previousTick=System.Environment.TickCount64;
        timer.Timeout += () => {
            long now = System.Environment.TickCount64;
            runner.IgnoreClockGap(now-previousTick);
            previousTick=now;
            if (now < next && (!runner.Active && !runner.Stopping || now < nextActionCheck)) return;
            nextActionCheck = now + 100;
            try {
                var game = GameAccess.CurrentGame;
                if (game is { IsSaveLoaded: true }) autoLoad.ObserveLoaded();
                else {
                    string controller=PilotSession.Read(StatePath(PilotSession.FileName),out _);
                    if(controller!=autoLoadController) {
                        autoLoadController=controller;
                        autoLoad.Reset();
                    }
                    if(controller.Length>0) autoLoad.Poll(ctx);
                }
                bool ready = game is { IsSaveLoaded: true } && !game.Flags.IsOffline;
                if (!ReferenceEquals(game,session)) {
                    DisconnectPlanningEvents();
                    automatic=false;
                    runner.Forget();
                    choices.Clear();
                    pilotSession="";
                    sessionStats=purpose=lastPlan=afterStudy="";
                    preparedTarget=null;
                    trainingExperience=null;
                    nextReview=0;
                    preparingTool=null;
                    began=0;
                    session=game;
                    lastNode="";
                    lastTool="";
                    lastTrace="";
                    loggedTransaction="";
                    queueText=queueProgress=null;
                    queueOnly=false;
                    queueUpkeep=default;
                    masteryTask=null;masteryCrop=null;
                    gpOpeningStock=null;
                    completedQueue.Clear();
                    ResetQueueRun();
                    queue.Clear();
                    BankSales.ResetApproval();
                    offlineRequested=false;
                    offlineAction=null;
                    queueStatus=previewDecision=offlineSummary="";
                    blockerReason=blockerAction="";
                }
                if(ready && now>=next) {
                    if(planningEvents.Count==0) ConnectPlanningEvents(game);
                    string controller=PilotSession.Read(StatePath(PilotSession.FileName),out bool startPaused,out _);
                    string saveId=AutoLoad.ActiveId;
                    if(profileId!=saveId) {
                        if(runner.Active) runner.Stop("Character changed.");
                        profileId=saveId;
                        RuntimeState.UseProfile(saveId);
                        gpOpeningStock=null;
                        connectionId=Guid.NewGuid().ToString("N");
                        BankSales.ResetSession();
                        queueText=queueProgress=null;
                        ResetQueueRun();
                        offlineSummary="";
                    }
                    if(RuntimeState.ReloadOptions()) {
                        if(RuntimeState.Options.Priority!="GP per hour" || RuntimeState.Options.SellExistingForGp)gpOpeningStock=null;
                        masteryTask=null;masteryCrop=null;
                        next=0;
                        if(runner.Active) FundingBatch.Clear();
                        runner.MaxBatchRuns=RuntimeState.Options.CraftBatch;
                        if(runner.Active) runner.Stop("Replanning with updated automation settings.");
                        preparedTarget=null;
                        preparingTool=null;
                        afterStudy="";
                        BankSales.ResetApproval();
                        RuntimeState.Log("Updated automation settings. Priority: "+RuntimeState.Options.Priority);
                    }
                    UpdatePilotSession(game,controller,startPaused);
                    var latestQueue=RuntimeState.ReadQueue();
                    var latestProgress=RuntimeState.ReadProfile(GoalWorkspace.ProgressFile);
                    if(latestQueue!=queueText || latestProgress!=queueProgress) {
                        bool changed=latestQueue!=queueText;
                        bool firstRead=queueText==null;
                        if(changed && queueText!=null) FundingBatch.Clear();
                        string previousSettings=GoalWorkspace.Serialize(Array.Empty<GoalWorkspace.Entry>(),queueOnly,queueSettings);
                        var activeEntry=queue.FirstOrDefault(e=>e.Id==runner.CurrentGoal?.QueueId);
                        string previousRun=queueSettings.Run;
                        queueText=latestQueue;
                        queueOnly=GoalWorkspace.QueueOnly(queueText);
                        queueProgress=latestProgress;
                        queue=GoalWorkspace.Parse(queueText);
                        queueSettings=GoalWorkspace.ReadSettings(queueText);
                        completedQueue=queueProgress.Split('\n',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
                        if(changed) {
                            blockerReason=blockerAction="";
                            lastQueueFinish="";skippedPass.Clear();queueMadeProgress=false;
                            lastQueueTick=0;totalFinishedQueueMs=0;queuePass=0;
                            if(previousRun!=queueSettings.Run)chainVisited.Clear();
                            if(GoalWorkspace.IsId(queueSettings.Origin))chainVisited.Add(queueSettings.Origin);
                            foreach(var map in new[]{actionProgress,observedCounters})
                                foreach(var id in map.Keys.Where(id=>!queue.Any(e=>e.Id==id)).ToArray())map.Remove(id);
                            foreach(var id in queueOutcomes.Keys.Where(id=>!queue.Any(e=>e.Id==id)).ToArray())queueOutcomes.Remove(id);
                            foreach(var id in queuedMs.Keys.Where(id=>!queue.Any(e=>e.Id==id)).ToArray())queuedMs.Remove(id);
                            string settingsChangedTo=GoalWorkspace.Serialize(Array.Empty<GoalWorkspace.Entry>(),queueOnly,queueSettings);
                            bool keep=activeEntry!=null && previousSettings==settingsChangedTo &&
                                PendingQueue().Any(e=>e.Id==activeEntry.Id && GoalWorkspace.SerializeEntry(e)==GoalWorkspace.SerializeEntry(activeEntry)) &&
                                (!queueOnly || PendingQueue().FirstOrDefault()?.Id==activeEntry.Id);
                            if(runner.Active && !keep) runner.Stop("Goal queue changed.");
                            if(!keep)queueUpkeep=default;
                            interruptedAction=null;
                            preparingTool=null;
                            preparedTarget=null;
                            afterStudy="";
                            if(queueOnly) offlineRequested=false;
                        }
                        if(firstRead || changed && queueSettings.Origin.Length>0)LoadQueueCheckpoint();
                        if(changed && !firstRead && queueSettings.Origin.Length>0) SaveQueueCheckpoint();
                        BankSales.ResetApproval();
                    }
                    try { ReceiveCommand(); }
                    catch(IOException) { }
                    catch(UnauthorizedAccessException) { }
                }
                if(ready && runner.Stopping) runner.PollStop();
                if(ready && offlineRequested && pilotSession.Length>0 && !runner.Stopping && !ctx.Tree.Paused && !RuntimeState.Options.DryRun)
                    PrepareOffline(game);
                if(pauseAcknowledgementPending) {
                    if(!runner.Stopping) { acknowledgement="Pause confirmed"; pauseAcknowledgementPending=false; next=0; }
                    else if(runner.StopTimedOut) acknowledgement="Pause requested. The game has not stopped the action.";
                }
                if(!ready || !automatic || RuntimeState.Options.DryRun || ctx.Tree.Paused || !runner.Active) {
                    if(lastQueueTick!=0 && ready && !RuntimeState.Options.DryRun)SaveQueueCheckpoint();
                    lastQueueTick=0;
                }
                if (ready && automatic && !RuntimeState.Options.DryRun && runner.Active && !ctx.Tree.Paused) {
                    if(!runner.YieldIfOwnershipChanged() &&
                        game.Entities.TryGetObjectById("MelvorBase:Bank",out var queueBank) && queueBank is BankEntity qBank)
                        TickQueueTime(game,qBank,now);
                    using var activeStock=game.Entities.TryGetObjectById("MelvorBase:Bank",out var activeBank) && activeBank is BankEntity currentBank
                        ?new InventoryReservations(game,currentBank,FirstPending(),preparingTool,PendingReservations(),runner.CurrentGoal):null;
                    if(reviewRequested) {
                        nextReview=now;
                        reviewRequested=false;
                    }
                    if(now>=next) {
                        int currentState=ProgressionState(game);
                        if(observedReviewState && currentState!=reviewState) nextReview=now;
                        reviewState=currentState;
                        observedReviewState=true;
                    }
                    if(trainingExperience!=null && trainingExperience.Level!=trainingLevel) {
                        trainingLevel=trainingExperience.Level;
                        nextReview=now;
                    }
                    bool reportCompletion=runner.CurrentGoal?.IsIntermediate==false;
                    var tickGoal=runner.CurrentGoal;
                    using(InventoryReservations.Use(InventoryReservations.BatchOwner,runner.CurrentGoal?.ReservationOwner)) runner.Tick();
                    if (!runner.Active) {
                        trainingExperience=null;
                        if(runner.Completed) {
                            if(reportCompletion) { finished++; RuntimeState.Log(runner.Status); }
                            if(tickGoal?.QueueId!=null && tickGoal.QueueId!=queueSettings.Fallback)queueMadeProgress=true;
                        } else if(tickGoal?.QueueId!=null && runner.FailedGoal!=null)
                            queueOutcomes[tickGoal.QueueId]=runner.Status;
                        if(runner.InterruptedByPlayer && automatic) {
                            SetMode(false);
                            acknowledgement="Paused because the game action stopped or changed. Resume Pilot to continue.";
                            RuntimeState.Log(acknowledgement);
                        }
                        if(!runner.Completed)RecordFailure();
                    } else if(!queueOnly && !runner.Restocking && !runner.FinishingBatch && !buyingTools && runner.CurrentGoal.Priority==0 &&
                        (now>=next && game.Entities.TryGetObjectById("MelvorBase:Bank",out var supplyBank)
                          && supplyBank is BankEntity shopBank &&
                          (BankSpace.Pressure(shopBank)>bankPressure ||
                           (RuntimeState.Options.Priority!="XP per hour" &&
                            (ToolUpgrades.AvailableKey(game,focus)!=toolKey || ToolUpgrades.CanBuy(game,shopBank,focus))) ||
                           focus=="All skills" && BankSpace.Prepare(game,shopBank,false).Transaction!=null))) {
                        runner.Stop("Rechecking priorities after new progression.");
                        trainingExperience=null;
                        next=0;
                    } else if(now>=nextReview && runner.CanReplan) {
                        nextReview=now+ReviewInterval;
                        if(HasBetterPlan(game,runner.CurrentGoal)) {
                            if(runner.CurrentGoal.Batch!=null) FundingBatch.Clear();
                            if(game.Entities.TryGetObjectById("MelvorBase:Bank",out var recoveryBank) && recoveryBank is BankEntity storage &&
                                !BankSpace.OutputsFit(storage,runner.CurrentAction)) interruptedAction=runner.CurrentAction;
                            runner.Stop("Replanning after reviewing available work.");
                            trainingExperience=null;
                            next=0;
                        }
                    }
                }
                if (now < next && (runner.Active || runner.Stopping)) return;
                next = now + 2000;
                if (ready) {
                    if(catalogGame!=game || now>=nextQueueCatalog) {
                        catalogGame=game;
                        nextQueueCatalog=now+60000;
                        try { RuntimeState.WriteProfile("goal-catalog.tsv",WorkspacePlanner.Catalog(game)); }
                        catch(IOException) { }
                        catch(UnauthorizedAccessException) { }
                    }
                    if(game.Entities.TryGetObjectById("MelvorBase:Bank",out var previewBank) && previewBank is BankEntity previewStorage)
                        PublishQueuePreview(game,previewStorage);
                    choices.Clear();
                    FundingBatch.Load(focus);
                    bool waiting=runner.Stopping || ctx.Tree.Paused || (automatic && game.ActionManager.ActiveActions.Any());
                    bool previewOnly=RuntimeState.Options.DryRun;
                    var primary=FirstPending();
                    PassiveSkills.RequestedCrop=MasteryMode?masteryCrop?.Product.Item.Id:queueOnly?queueUpkeep.Product?.Id:primary is { Kind:"Item stock" }?primary.Target:null;
                    using var upkeepStock=game.Entities.TryGetObjectById("MelvorBase:Bank",out var upkeepEntity) &&
                        upkeepEntity is BankEntity upkeepBank?new InventoryReservations(game,upkeepBank,primary,preparingTool,
                            PendingReservations(),runner.CurrentGoal):null;
                    string queuedUpkeepSkill=primary!=null && queueUpkeep.Id==primary.Id ? queueUpkeep.Skill : null;
                    string upkeepFocus=QueuePolicy.UpkeepFocus(RuntimeState.Options.TendPassiveSkillsDuringFocus,queuedUpkeepSkill);
                    if(MasteryMode && masteryCrop!=null && upkeepFocus!="All skills") upkeepFocus="Farming";
                    bool queueStopped=QueuePolicy.UsesQueue && upkeepEntity is BankEntity limitBank && QueueStopReached(game,limitBank);
                    if(queueStopped && automatic && !previewOnly && lastQueueFinish.Length==0) {
                        lastQueueFinish=QueueStopMessage();
                        SaveQueueCheckpoint();
                    }
                    string passive = automatic && !previewOnly && !ctx.Tree.Paused && upkeepFocus!=null && (!queueStopped || !queueOnly)
                        ? PassiveSkills.PollUpkeep(game,focus:upkeepFocus,requiredProduct:MasteryMode?masteryCrop?.Product.Item:queueOnly?queueUpkeep.Product:null,mastery:MasteryMode) : "";
                    if (automatic && !runner.Active && (!waiting || (previewOnly && !ctx.Tree.Paused))) {
                        if(previewOnly) lastPlan=PlanCore(game,false);
                        else {
                            BankSales.BeginQuoteCycle();
                            try { lastPlan=Plan(game); }
                            finally { BankSales.EndQuoteCycle(); }
                        }
                        previewDecision=choices.FirstOrDefault()?.Decision??(previewOnly?lastPlan:"");
                        if (!previewOnly && choices.Count>0) {
                            string equipped=ToolbeltPlanning.Equip(game,choices[0]);
                            if(equipped!=null) { lastTool=equipped;RuntimeState.Log(equipped); }
                            else if(StartPlannedGoal(game)) {
                                ObserveQueueWork(runner.CurrentGoal);
                                nextReview=now+ReviewInterval;
                                if(choices[0].Batch is { } batch && choices[0].Priority<3)
                                    FundingBatch.Save(focus,batch);
                            }
                            else RecordFailure();
                        }
                    }
                    if(automatic && began>0) {
                        var elapsed=TimeSpan.FromMilliseconds(Math.Max(0,now-began));
                        sessionStats=$"{(int)elapsed.TotalHours}h {elapsed.Minutes}m {elapsed.Seconds}s  |  {finished} goals completed  |  {Math.Max(0,TotalXp(game)-startingXp):N0} XP gained";
                    }
                    var active=game.ActionManager.ActiveActions.LastOrDefault();
                    string activity=runner.Active ? runner.Activity : active?.CurrentDescription?.DisplayName.Text ?? (automatic ? "Waiting for work" : "Idle");
                    string state=runner.Stopping ? (runner.StopTimedOut ? "Stop pending" : "Stopping") :
                        pilotSession.Length==0 ? "Ready" :
                        automatic ? (previewOnly?"Dry run":runner.Restocking ? "Restocking" : runner.Active && !ctx.Tree.Paused ? "Running" : "Waiting") : "Paused";
                    long? gold=null;
                    if(game.Entities.TryGetObjectById("MelvorBase:Bank",out var bankEntry) && bankEntry is BankEntity bank &&
                        game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById("MelvorBase:GoldPieces",out var gp))
                        gold=bank.Wallet.GetQuantity(gp);
                    if(gold.HasValue) startingGold??=gold;
                    string health=EmergencyFood.Describe(game,runner.Purpose,focus);
                    long elapsedSeconds=began>0 ? Math.Max(0,(now-began)/1000) : 0;
                    requestedSale=BankSales.PendingSale;
                    var forecasts=PassiveSkills.Forecast(game).OrderBy(f=>f.Seconds).Take(3)
                        .Select(f=>$"{f.Amount:N0} {f.Item.DisplayName.GetPluralText(f.Amount)} in {GoalRunner.Duration(f.Seconds)}");
                    var fields=new Dictionary<string,string> {
                        ["Character"]=game.CharacterName,["State"]=state,["Focus"]=focus,["Activity"]=activity,
                        ["ConnectionId"]=connectionId,["PilotSession"]=pilotSession,["AckId"]=acknowledgementId,["Ack"]=acknowledgement,["Warning"]=persistenceWarning,
                        ["SaveId"]=AutoLoad.ActiveId,
                        ["Queue"]=queueStatus,["QueueOnly"]=queueOnly?"1":"0",["Decision"]=(runner.CurrentGoal?.Decision??previewDecision).Replace("\n","\t"),
                        ["QueueRows"]=string.Join("\u001e",queueOutcomes.Select(v=>v.Key+"\u001f"+
                            (completedQueue.Contains(v.Key)?"Done":skippedPass.Contains(v.Key)?"Skipped":"Waiting")+"\u001f"+
                            v.Value.Replace('\u001e',' ').Replace('\u001f',' ')).Concat(queueRows)),
                        ["QueueActiveId"]=runner.CurrentGoal?.QueueId??"",
                        ["ActivitySource"]=runner.CurrentAction?.SourceId??"",
                        ["ActivitySkill"]=runner.CurrentAction?.SourceSkill??active?.Entity.LocalId??"",
                        ["Reservations"]=reservations,
                        ["Lane"]=runner.CurrentGoal?.Priority switch { 3=>"Bank recovery",
                            _ when runner.CurrentGoal?.QueueId!=null=>"Queued goal",_ when MasteryMode=>"Mastery",2=>"Skill unlock",1=>"Passive upgrade",_=>"Routine work" },
                        ["Sale"]=requestedSale,["SaleToken"]=BankSales.SaleToken,["Forecast"]=string.Join("\t",forecasts),["Offline"]=offlineSummary,
                        ["Retry"]=string.Join("\t",deferred.Where(p=>p.Value>now).OrderBy(p=>p.Value).Take(4)
                            .Select(p=>p.Key+" in "+GoalRunner.Duration((p.Value-now)/1000d))),
                        ["Purpose"]=runner.Stopping ? "Waiting for "+runner.StoppingAction+" to stop." : runner.Active ? purpose : waiting ? (ctx.Tree.Paused ? "Waiting for the game to resume." : "Waiting for the current game action to finish.") : automatic ? lastPlan : runner.Status,
                        ["Progress"]=runner.Progress,
                        ["FundingStock"]=runner.CurrentGoal?.FundingValue?.Invoke() is { } earned?$"{earned:N0} GP in saleable stock":"",["Next"]=automatic && afterStudy.Length>0 ? afterStudy : runner.Active ? runner.Next : automatic ? "Recheck available work" : "Resume automation",
                        ["CurrentStep"]=runner.Activity,["Blocker"]=automatic?blockerReason:"",
                        ["BlockerAction"]=automatic?blockerAction:"",
                        ["EffectiveMode"]=(queueOnly?"Queue Only":RuntimeState.Options.Priority+
                            (focus=="All skills"?"":" · "+focus))+(previewOnly?" · Dry Run":""),
                        ["Review"]=runner.Active?(runner.FinishingBatch?"Keep a productive batch; review at its boundary.":
                            "Review eligible alternatives in "+GoalRunner.Duration(Math.Max(0,nextReview-now)/1000d)):
                            next>now?"Recheck available work in "+GoalRunner.Duration((next-now)/1000d):"Recheck available work",
                        ["Percent"]=runner.Percent.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ["Gold"]=gold?.ToString("N0") ?? "",["Health"]=health,
                        ["XP"]=began>0 ? Math.Max(0,TotalXp(game)-startingXp).ToString("N0") : "",
                        ["Goals"]=began>0 ? finished.ToString("N0") : "",
                        ["Uptime"]=began>0 ? GoalRunner.Duration(elapsedSeconds) : "",
                        ["SessionStartedTick"]=began>0 ? began.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                        ["Bank"]=bankEntry is BankEntity slots ? $"{slots.Inventory.StackCount:N0} / {slots.Inventory.MaxStacks:N0} slots used" : "",
                        ["Tools"]=bankEntry is BankEntity tools ? ToolUpgrades.Shortfall(game,tools,focus,preparingTool) : "",
                        ["Rates"]=elapsedSeconds>=30 ? $"{Math.Max(0,TotalXp(game)-startingXp)*3600/elapsedSeconds:N0} XP/h  |  {(gold-startingGold)*3600d/elapsedSeconds:+#,0;-#,0;0} wallet GP/h" : "",
                        ["Priority"]=RuntimeState.Options.Priority,
                        ["ETA"]=runner.ETA,["Session"]=sessionStats,["Passive"]=passive,["Upgrade"]=string.Join(" | ",new[]{lastNode,lastTool}.Where(v=>v.Length>0))
                    };
                    string trace=state+" | "+activity+" | "+fields["Purpose"];
                    if(trace!=lastTrace) {
                        if(fields["Purpose"]!=lastTool || !lastTool.StartsWith("Sold ",StringComparison.Ordinal))
                            RuntimeState.Log(trace);
                        lastTrace=trace;
                    }
                    if(fields["Upgrade"]!=loggedTransaction) {
                        if(fields["Upgrade"].Length>0 && !fields["Upgrade"].StartsWith("Sold ",StringComparison.Ordinal))
                            RuntimeState.Log(fields["Upgrade"]);
                        loggedTransaction=fields["Upgrade"];
                    }
                    Publish(PilotSnapshot.Write(PilotSession.SnapshotHeader,fields));
                } else {
                    string reason=game is {IsSaveLoaded:true} ? "Waiting for offline progress to finish." : autoLoad.Status;
                    Publish(PilotSession.SnapshotHeader+"State=Connecting\nActivity="+PilotSnapshot.SingleLine(reason));
                }
                lastError = "";
            } catch (Exception e) {
                runner.Stop("Waiting to retry after a game data error.");
                choices.Clear();
                next=System.Environment.TickCount64+5000;
                if (lastError != e.Message) { ctx.Log(e.ToString()); RuntimeState.Log(runner.Status+" "+e.Message); }
                lastError = e.Message;
                Publish(PilotSession.SnapshotHeader+"State=Connecting\nActivity=Game data unavailable\nPurpose=Retrying shortly. See the activity log for details.");
            }
        };
    }

    bool buyingTools, plannedTransaction;
    int transactionPriority;
    string reservations="";
    IEnumerable<GoalWorkspace.Entry> PendingReservations()
        => (QueuePolicy.UsesQueue && lastQueueFinish.Length==0?PendingQueue():Enumerable.Empty<GoalWorkspace.Entry>())
            .Concat(queue.Where(e=>e.Kind=="Upgrade materials" && completedQueue.Contains(e.Id))).DistinctBy(e=>e.Id);

    GoalQueuePolicy QueuePolicy => new(queueOnly,focus,RuntimeState.Options.QueueFirst,RuntimeState.Options.ResumeAfterQueue,MasteryMode);

    GoalWorkspace.Entry FirstPending()=>QueuePolicy.Current(PendingQueue(),runner.CurrentGoal?.QueueId);
    int reviewState;
    bool observedReviewState;
    bool reviewRequested;
    readonly List<Action> planningEvents=new();
    void ConnectPlanningEvents(Game game)
    {
        foreach(var skill in game.LeveledEntities) {
            var experience=skill.Experience;
            EventHandler<GamesByMalcs.Melvor2.Core.ValueChangedEventArgs<int>> level=(sender,args)=>reviewRequested=true;
            experience.LevelChanged+=level;
            planningEvents.Add(()=>experience.LevelChanged-=level);
        }
        if(game.Entities.TryGetObjectById("MelvorBase:Bank",out var bank) && bank is BankEntity storage) {
            EventHandler<GamesByMalcs.Melvor2.Core.ValueChangedEventArgs<int>> slots=(sender,args)=>reviewRequested=true;
            storage.Inventory.StackCountChanged+=slots;
            planningEvents.Add(()=>storage.Inventory.StackCountChanged-=slots);
        }
        if(game.Entities.TryGetObjectById("MelvorBase:Farming",out var farm) &&
            farm is GamesByMalcs.Melvor2.Entities.Farming.FarmingEntity farming) {
            foreach(var plot in farming.Passive.ActivePlots.Values) {
                EventHandler<GamesByMalcs.Melvor2.Core.ValueChangedEventArgs<GamesByMalcs.Melvor2.Entities.Farming.IFarmingPlotState>>
                    harvest=(sender,args)=>{if(plot.CanHarvest) reviewRequested=true;};
                plot.StateChanged+=harvest;
                planningEvents.Add(()=>plot.StateChanged-=harvest);
            }
        }
    }
    void DisconnectPlanningEvents()
    {
        foreach(var disconnect in planningEvents) disconnect();
        planningEvents.Clear();
        reviewRequested=observedReviewState=false;
        interruptedAction=null;
        queueRows.Clear();
    }
    Game catalogGame;
    ActionStep interruptedAction;
    int ProgressionState(Game game)
    {
        var hash=new HashCode();
        var pages=game.Data.GetDataRegistryOutput<GamesByMalcs.Melvor2.GameMenus.Pages.SkillNavigationOption>();
        foreach(var skill in game.LeveledEntities) {
            hash.Add(skill.Experience.Level);
            if(pages.TryGetObjectById(skill.Id,out var page)) {
                hash.Add(page.Requirements?.AreMet);
                hash.Add(page.DisplayRequirements?.AreMet);
            }
        }
        if(game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity) && entity is BankEntity bank) {
            hash.Add(BankSpace.Pressure(bank));
            hash.Add(BankSpace.OutputsFit(bank,runner.CurrentAction));
            hash.Add(ToolUpgrades.CanBuy(game,bank,focus));
        }
        foreach(var item in PassiveSkills.Forecast(game)) {
            hash.Add(item.Item.Id);
            hash.Add(item.Seconds<=0);
        }
        return hash.ToHashCode();
    }
}
