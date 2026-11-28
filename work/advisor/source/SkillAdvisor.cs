using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Data.Recipes;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat.Statistics;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using MelvorModLoader;

public sealed class SkillAdvisor : IMod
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
    void UpdatePilotSession(Game game,string id,bool startPaused,bool launchedGame)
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
        if(automatic) BeginSession(game,takeOverSavedAction:launchedGame);
    }
    double TotalXp(Game game) => game.LeveledEntities.Where(s=>SkillNames.Contains(s.Id.Split(':').Last())).Sum(s=>s.Experience.Xp);
    void BeginSession(Game game,bool takeOverSavedAction=false) {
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
        if(takeOverSavedAction && !RuntimeState.Options.DryRun) {
            var prior=game.ActionManager.ActiveActions.ToArray();
            if(prior.All(a=>SkillNames.Contains(a.Entity.LocalId)))
                foreach(var action in prior) action.TryStop();
        }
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
    static string Clean(string value) => (value??"").Replace("\r"," ").Replace("\n"," ");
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
                        $"{DateTime.UtcNow.Ticks}\t{TotalXp(game):R}\t{WalletGold(game)}\t{Clean(offlineAction.Name).Replace('\t',' ')}"));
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
        deferred[name]=System.Environment.TickCount64+60000;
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
                    completedQueue.Clear();
                    queue.Clear();
                    BankSales.ResetApproval();
                    offlineRequested=false;
                    offlineAction=null;
                    queueStatus=previewDecision=offlineSummary="";
                }
                if(ready && now>=next) {
                    if(planningEvents.Count==0) ConnectPlanningEvents(game);
                    string controller=PilotSession.Read(StatePath(PilotSession.FileName),out bool startPaused,out bool launchedGame);
                    string saveId=AutoLoad.ActiveId;
                    if(profileId!=saveId) {
                        if(runner.Active) runner.Stop("Character changed.");
                        profileId=saveId;
                        RuntimeState.UseProfile(saveId);
                        connectionId=Guid.NewGuid().ToString("N");
                        BankSales.ResetSession();
                        queueText=queueProgress=null;
                        offlineSummary="";
                    }
                    if(RuntimeState.ReloadOptions()) {
                        if(runner.Active) FundingBatch.Clear();
                        runner.MaxBatchRuns=RuntimeState.Options.CraftBatch;
                        if(runner.Active) runner.Stop("Replanning with updated automation settings.");
                        preparedTarget=null;
                        preparingTool=null;
                        afterStudy="";
                        BankSales.ResetApproval();
                        RuntimeState.Log("Updated automation settings. Priority: "+RuntimeState.Options.Priority);
                    }
                    UpdatePilotSession(game,controller,startPaused,launchedGame);
                    var latestQueue=RuntimeState.ReadQueue();
                    var latestProgress=RuntimeState.ReadProfile(GoalWorkspace.ProgressFile);
                    if(latestQueue!=queueText || latestProgress!=queueProgress) {
                        bool changed=latestQueue!=queueText;
                        if(changed && queueText!=null) FundingBatch.Clear();
                        queueText=latestQueue;
                        queueOnly=GoalWorkspace.QueueOnly(queueText);
                        queueProgress=latestProgress;
                        queue=GoalWorkspace.Parse(queueText);
                        completedQueue=queueProgress.Split('\n',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
                        if(changed) {
                            if(runner.Active) runner.Stop("Goal queue changed.");
                            queueUpkeep=default;
                            interruptedAction=null;
                            preparingTool=null;
                            preparedTarget=null;
                            afterStudy="";
                            if(queueOnly) offlineRequested=false;
                        }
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
                if (ready && automatic && !RuntimeState.Options.DryRun && runner.Active && !ctx.Tree.Paused) {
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
                    bool reportCompletion=!runner.CurrentGoal.IsIntermediate;
                    runner.Tick();
                    if (!runner.Active) {
                        trainingExperience=null;
                        if(runner.Completed) {
                            if(reportCompletion) { finished++; RuntimeState.Log(runner.Status); }
                        } else RecordFailure();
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
                    if(catalogGame!=game) {
                        catalogGame=game;
                        try { RuntimeState.WriteProfile("goal-catalog.tsv",WorkspacePlanner.Catalog(game)); }
                        catch(IOException) { }
                        catch(UnauthorizedAccessException) { }
                    }
                    choices.Clear();
                    FundingBatch.Load(focus);
                    bool waiting=runner.Stopping || ctx.Tree.Paused || (automatic && game.ActionManager.ActiveActions.Any());
                    bool previewOnly=RuntimeState.Options.DryRun;
                    var primary=FirstPending();
                    PassiveSkills.RequestedCrop=queueOnly?queueUpkeep.Product?.Id:primary is { Kind:"Item stock" }?primary.Target:null;
                    using var upkeepStock=game.Entities.TryGetObjectById("MelvorBase:Bank",out var upkeepEntity) &&
                        upkeepEntity is BankEntity upkeepBank?new InventoryReservations(game,upkeepBank,primary,preparingTool,
                            PendingReservations(),runner.CurrentGoal):null;
                    string upkeepFocus=queueOnly ? primary!=null && queueUpkeep.Id==primary.Id ? queueUpkeep.Skill : null : focus;
                    string passive = automatic && !previewOnly && !ctx.Tree.Paused && upkeepFocus!=null
                        ? PassiveSkills.PollUpkeep(game,focus:upkeepFocus,requiredProduct:queueOnly?queueUpkeep.Product:null) : "";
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
                            else if(runner.StartNext(choices,true)) {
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
                        ["QueueRows"]=string.Join("\u001e",queueRows),
                        ["Reservations"]=reservations,
                        ["Lane"]=runner.CurrentGoal?.Priority switch { 3=>"Bank recovery",
                            _ when runner.CurrentGoal?.QueueId!=null=>"Queued goal",2=>"Skill unlock",1=>"Passive upgrade",_=>"Routine work" },
                        ["Sale"]=requestedSale,["SaleToken"]=BankSales.SaleToken,["Forecast"]=string.Join("\t",forecasts),["Offline"]=offlineSummary,
                        ["Retry"]=string.Join("\t",deferred.Where(p=>p.Value>now).OrderBy(p=>p.Value).Take(4)
                            .Select(p=>p.Key+" in "+GoalRunner.Duration((p.Value-now)/1000d))),
                        ["Purpose"]=runner.Stopping ? "Waiting for "+runner.StoppingAction+" to stop." : runner.Active ? purpose : waiting ? (ctx.Tree.Paused ? "Waiting for the game to resume." : "Waiting for the current game action to finish.") : automatic ? lastPlan : runner.Status,
                        ["Progress"]=runner.Progress,
                        ["FundingStock"]=runner.CurrentGoal?.FundingValue?.Invoke() is { } earned?$"{earned:N0} GP in saleable stock":"",["Next"]=automatic && afterStudy.Length>0 ? afterStudy : runner.Active ? runner.Next : automatic ? "Recheck available work" : "Resume automation",
                        ["CurrentStep"]=runner.Activity,["Blocker"]=!runner.Active && automatic && choices.Count==0 &&
                            !plannedTransaction && !waiting?lastPlan:"",
                        ["Percent"]=runner.Percent.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ["Gold"]=gold?.ToString("N0") ?? "",["Health"]=health,
                        ["XP"]=began>0 ? Math.Max(0,TotalXp(game)-startingXp).ToString("N0") : "",
                        ["Goals"]=began>0 ? finished.ToString("N0") : "",
                        ["Uptime"]=began>0 ? GoalRunner.Duration(elapsedSeconds) : "",
                        ["SessionStartedTick"]=began>0 ? began.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                        ["Bank"]=bankEntry is BankEntity slots ? $"{slots.Inventory.StackCount:N0} / {slots.Inventory.MaxStacks:N0} slots used" : "",
                        ["Tools"]=bankEntry is BankEntity tools ? ToolUpgrades.Shortfall(game,tools,focus,preparingTool) : "",
                        ["Rates"]=elapsedSeconds>=30 ? $"{Math.Max(0,TotalXp(game)-startingXp)*3600/elapsedSeconds:N0} XP/h  |  {(gold-startingGold)*3600d/elapsedSeconds:+#,0;-#,0;0} net GP/h" : "",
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
                    Publish(PilotSession.SnapshotHeader+string.Join("\n",fields.Select(k=>k.Key+"="+Clean(k.Value))));
                } else {
                    string reason=game is {IsSaveLoaded:true} ? "Waiting for offline progress to finish." : autoLoad.Status;
                    Publish(PilotSession.SnapshotHeader+"State=Connecting\nActivity="+Clean(reason));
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
        => queue.Where(e=>!completedQueue.Contains(e.Id)).Take(queueOnly?1:queue.Count);

    GoalWorkspace.Entry FirstPending()=>!queueOnly && focus!="All skills"?null:
        (!queueOnly?queue.FirstOrDefault(e=>e.Id==runner.CurrentGoal?.QueueId && !completedQueue.Contains(e.Id)):null)
        ?? queue.FirstOrDefault(e=>!completedQueue.Contains(e.Id));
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
    string CompleteQueueGoal(GoalWorkspace.Entry entry)
    {
        completedQueue.Add(entry.Id);
        var progress=string.Join("\n",completedQueue);
        try { RuntimeState.WriteProfile(GoalWorkspace.ProgressFile,progress); }
        catch(IOException) { completedQueue.Remove(entry.Id); persistenceWarning="Could not save completed goal progress.";return null; }
        catch(UnauthorizedAccessException) { completedQueue.Remove(entry.Id); persistenceWarning="Could not save completed goal progress.";return null; }
        queueProgress=progress;
        finished++;
        return "Completed queued goal: "+entry;
    }
    string Plan(Game game)
    {
        using var inventory=game.Entities.TryGetObjectById("MelvorBase:Bank",out var storage) && storage is BankEntity bank
            ?new InventoryReservations(game,bank,FirstPending(),preparingTool,PendingReservations(),null):null;
        var proposal=new PlannedTransaction();
        string description;
        using(proposal) description=PlanCore(game,false);
        if(!proposal.HasAction && choices.Count>0 && storage is BankEntity targetBank &&
            choices[0].Priority<3 && !BankSpace.OutputsFit(targetBank,choices[0].Train)) {
            var emergency=new PlannedTransaction();
            (string Transaction,GoalRunner.Goal Funding) recovery;
            using(emergency) recovery=BankSpace.Recover(game,targetBank,AvailableRoute,false,null);
            if(recovery.Transaction!=null || AvailableGoal(recovery.Funding)) {
                interruptedAction=choices[0].Train;
                string queuedGoal=choices[0].QueueId;
                choices.Clear();
                if(AvailableGoal(recovery.Funding)) choices.Add(recovery.Funding with {Priority=3,IsIntermediate=true,QueueId=queuedGoal});
                description=recovery.Transaction??recovery.Funding.Name;
                proposal=emergency;
            } else if(queueOnly) {
                choices.Clear();
                return "Queue waiting: not enough bank space for the next step.";
            }
        }
        if(!proposal.HasAction) return description;
        var result=proposal.Execute();
        if(result==null) return "The proposed action changed. Rechecking available work.";
        if(result.StartsWith("Bought ",StringComparison.Ordinal) || result.StartsWith("Sold ",StringComparison.Ordinal) ||
            result.StartsWith("Opened ",StringComparison.Ordinal) || result.StartsWith("Built ",StringComparison.Ordinal) ||
            result.StartsWith("Upgraded ",StringComparison.Ordinal) || result.StartsWith("Completed ",StringComparison.Ordinal))
            RuntimeState.Log(result);
        lastTool=result;
        return result;
    }

    bool HasBetterPlan(Game game,GoalRunner.Goal current)
    {
        if((current.FinishBatch || runner.CurrentGoal==current && runner.FinishingBatch) &&
            game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity) && entity is BankEntity bank &&
            BankSpace.OutputsFit(bank,runner.CurrentAction??current.Train)) return false;
        SkillAdvisor Preview(string filter=null)
        {
            var planner=new SkillAdvisor {
                focus=focus, preparingTool=preparingTool, preparedTarget=preparedTarget, fundingRouteFilter=filter,
                queue=queue, completedQueue=completedQueue,queueOnly=queueOnly,interruptedAction=runner.CurrentAction??interruptedAction
            };
            foreach(var pair in deferred) planner.deferred.Add(pair.Key,pair.Value);
            return planner;
        }
        var preview=Preview();
        var description=preview.PlanCore(game,false,current.FundingPurpose);
        if(preview.plannedTransaction) return preview.transactionPriority>=current.Priority;
        var nextGoal=preview.choices.FirstOrDefault();
        if(nextGoal==null) return current.Priority==0 && description.StartsWith("Gold target reached",StringComparison.Ordinal);
        if(nextGoal.Priority!=current.Priority) return nextGoal.Priority>current.Priority;
        if(current.UnlockTarget!=null && nextGoal.UnlockTarget!=null && nextGoal.UnlockTarget!=current.UnlockTarget &&
            current.Train.CanContinue() && double.IsFinite(current.UnlockSeconds) && double.IsFinite(nextGoal.UnlockSeconds) &&
            current.UnlockSeconds-nextGoal.UnlockSeconds<Math.Max(10,current.UnlockSeconds*.10)) return false;
        if(nextGoal.QueueId!=current.QueueId) return true;
        if(current.FundingPurpose!=null && nextGoal.FundingPurpose!=null) {
            if(nextGoal.FundingPurpose!=current.FundingPurpose)
                return nextGoal.FundingPurpose=="bank space" && preview.bankPressure>=2;
            if(current.RetryKey==nextGoal.RetryKey) return false;
            var baseline=Preview(current.RetryKey);
            baseline.PlanCore(game,false,current.FundingPurpose);
            var previous=baseline.choices.FirstOrDefault();
            if(previous!=null && previous.RetryKey==current.RetryKey && previous.FundingPurpose==current.FundingPurpose)
                return WorthFundingSwitch(previous.FundingSeconds,nextGoal.FundingSeconds);
        }
        if(current.TrainingSkill!=null && current.TrainingSkill==nextGoal.TrainingSkill &&
            (current.Train.SourceId??current.Train.Name)==(nextGoal.Train.SourceId??nextGoal.Train.Name)) return false;
        return (nextGoal.RetryKey??nextGoal.Name)!=(current.RetryKey??current.Name)
            || nextGoal.FundingPurpose!=current.FundingPurpose
            || nextGoal.ToolPurchaseId!=current.ToolPurchaseId || nextGoal.Train.Name!=current.Train.Name;
    }

    List<SkillCandidate> CollectTraining(Game game,BankEntity bank)
    {
        var candidates = new List<SkillCandidate>();
        var supplyBook = new Lazy<SupplyChain.Book>(()=>SupplyChain.Open(game));
        var steps = new Dictionary<RoutePlanner.Recipe, ActionStep>();
        var xpMultipliers = new Dictionary<RoutePlanner.Recipe, double>();
        var wallet = bank.Inventory.Stacks.Where(stack => !stack.IsLocked && !stack.IsPlaceholder).GroupBy(stack => stack.Item.Id).ToDictionary(group => group.Key, group => group.Sum(stack => (long)stack.Quantity));
        var names = new Dictionary<string,string>();
        var locked = bank.Inventory.Stacks.Where(v => v.IsLocked || RuntimeState.Options.BlocksConsumption(v.Item.Id)).Select(v => v.Item.Id).ToHashSet();
        double EstimateSupply(RoutePlanner.Route route)
        {
            if(route.Train.Cost.Keys.Any(locked.Contains)) return double.PositiveInfinity;
            if(route.Missing.Count==0) return 0;
            if(supplyBook.Value.PlanBatch(route.Train.Cost,route.Runs,supplyBook.Value.Stock,out _,out _,out var duration))
                return duration;
            return route.Train.Cost.All(cost=>supplyBook.Value.Stock(cost.Key)>=cost.Value)
                ? route.Seconds : double.PositiveInfinity; // Start with the stocked batch, then re-evaluate.
        }
        foreach (var skill in game.LeveledEntities)
        {
            if (skill is not GameEntity part || !part.Components.TryGetValue("Action", out var component)) continue;

            if (component is not ArtisanActionComponent && component is not FiremakingActionComponent) continue;
            var navigation = game.Data.GetDataRegistryOutput<GamesByMalcs.Melvor2.GameMenus.Pages.SkillNavigationOption>();
            if (!navigation.TryGetObjectById(part.Id, out var page) || (page.Requirements?.AreMet == false) || (page.DisplayRequirements?.AreMet == false)) continue;
            var xp = skill.Experience;
            var goals = new List<RoutePlanner.Unlock>();
            var options = new List<RoutePlanner.Recipe>();
            var preservation = new Dictionary<RoutePlanner.Recipe,double>();
            void Inspect(string name, RecipeCategory category, ConditionGroup requirements, ConditionGroup display, ExperienceStats experience, double seconds,
                         IEnumerable<ItemQuantity> items, IEnumerable<CurrencyQuantity> currencies, Func<bool> available, Func<ActionStep> step, double preserve=0)
            {
                var groups = new[] { category?.Requirements, category?.DisplayRequirements, requirements, display }.Where(group=>group!=null).ToArray();
                int requiredLevel = 0;
                if (groups.Any(group => !group.AreMet))
                {
                    var unmet = groups.Where(group => !group.AreMet).SelectMany(group => group.Conditions)
                        .Where(condition => !condition.IsMet).ToArray();
                    if (unmet.Length == 0 || unmet.Any(c => c is not LevelCondition l || l.Component != xp || c.IsOr)) return;
                    requiredLevel = unmet.Cast<LevelCondition>().Max(c => c.Level);
                    if (requiredLevel <= xp.Level || requiredLevel > xp.LevelCap) return;
                }
                var cost = new Dictionary<string,long>();
                foreach (var item in items.Where(c => c.Quantity > 0))
                {
                    string id = item.Item.Id;
                    names[id] = item.Item.DisplayName.GetPluralText(1);
                    cost[id] = cost.GetValueOrDefault(id) + item.Quantity;

                }
                foreach (var currency in currencies.Where(c => c.Quantity > 0))
                {
                    string id = currency.Currency.Id;
                    names[id] = currency.Currency.DisplayName.Text;
                    cost[id] = cost.GetValueOrDefault(id) + currency.Quantity;
                    wallet[id] = RuntimeState.Spendable(bank.Wallet.GetQuantity(currency.Currency),currency.Currency.LocalId);
                }
                double gain=experience.XpToAdd.Value;
                var recipe = new RoutePlanner.Recipe(name,gain,seconds,cost);
                if (requiredLevel > 0) { goals.Add(new(requiredLevel,recipe)); return; }
                // When one cycle is stocked the game's own check catches bank capacity and other blockers.
                if (cost.All(c => wallet.GetValueOrDefault(c.Key) >= c.Value) && !available()) return;
                if (gain > 0 && seconds > 0 && double.IsFinite(gain) && double.IsFinite(seconds)) { options.Add(recipe); steps[recipe]=step(); xpMultipliers[recipe]=1+experience.PercentXPGained.Total.Value; preservation[recipe]=preserve; }
            }
            if (component is ArtisanActionComponent artisan)
                foreach (var recipe in artisan.ActiveRecipes.Values) {
                    if (recipe.CurrentRewardMode != null) continue;
                    var s = recipe.Stats;
                    Inspect(recipe.DisplayName.Text, recipe.Category, recipe.Requirements, recipe.DisplayRequirements,
                        s.Experience, s.Interval.Value * Math.Max(1,s.Steps.Value) / 1000.0,
                        s.ItemCost.Values.Select(n => n.Value), s.CurrencyCost.Values.Select(n => n.Value), () => recipe.CurrentRewardMode == null && artisan.CanCreateRecipe(recipe), () => ActionStep.For(artisan,recipe));
                }
            if (component is FiremakingActionComponent fires)
                foreach (var recipe in fires.ActiveRecipes.Values) {
                    var s = recipe.Stats;
                    Inspect(recipe.DisplayName.Text, recipe.Category, recipe.Requirements, recipe.DisplayRequirements,
                        s.Experience, s.Interval.Value / 1000.0, s.ItemCost.Values.Select(n => n.Value), s.CurrencyCost.Values.Select(n => n.Value), () => fires.CanCreateRecipe(recipe), () => ActionStep.For(fires,recipe),s.PreservationChance.Total.Value);
                }
            // After the final recipe unlock, keep training toward the skill cap.
            if (goals.Count==0 && xp.Level<xp.LevelCap && options.Count>0)
                goals.Add(new(xp.Level+1,new RoutePlanner.Recipe("Level "+(xp.Level+1),0,0,new())));
            foreach (var target in goals.GroupBy(g => g.Level).OrderBy(g => g.Key).Take(1))
            {
                double gap = xp.Table.GetXpForLevel(target.Key) - xp.Xp;
                var route = RoutePlanner.Best(part.LocalId,gap,target.ToList(),options,wallet,EstimateSupply);
                if (route == null) continue;

                long Stock(string id) {
                    var currencies=game.Data.GetDataRegistryOutput<Currency>();
                    if(currencies.TryGetObjectById(id,out var currency)) return RuntimeState.Spendable(bank.Wallet.GetQuantity(currency),currency.LocalId);
                    return bank.Inventory.Stacks.Where(v=>v.Item.Id==id && !v.IsLocked && !v.IsPlaceholder).Sum(v=>(long)v.Quantity);
                }
                var execution=new GoalRunner.Goal(part.LocalId+" "+target.Key,
                    () => xp.Level>=target.Key,
                    () => checked((int)Math.Ceiling((xp.Table.GetXpForLevel(target.Key)-xp.Xp)/route.Train.Xp)),
                    route.Train.Cost, Stock,
                    id => bank.Inventory.Stacks.Any(v=>v.Item.Id==id && v.IsLocked),
                    id => Gathering.Find(game,id), steps[route.Train],
                    () => !game.ActionManager.ActiveActions.Any()) { PlanSupply=runs=>SupplyChain.Plan(game,route.Train.Cost,runs,Stock) };
                string detail=route.Missing.Count>0 ? "Gather or craft: " + string.Join(", ",route.Missing.Select(c=>$"{c.Value:N0} {names[c.Key]}"))
                    : "Unlock: "+route.Goal.Recipe.Name;
                double supplySeconds=EstimateSupply(route);
                candidates.Add(new(part.LocalId,target.Key,route.Train.Name,route.Seconds,execution) {
                    Detail=detail,NeedsSupplies=route.Missing.Count>0,ExactCycles=gap/route.Train.Xp,
                    XpMultiplier=xpMultipliers[route.Train],SupplySeconds=supplySeconds,CurrentPreservation=preservation[route.Train] });
            }
        }
        candidates.AddRange(HarvestSkills.Goals(game));
        candidates.AddRange(FoodSkills.Goals(game));
        candidates.AddRange(SpecialSkills.Goals(game,AvailableRoute));
        return candidates;
    }

    internal static bool WorthFundingSwitch(double currentSeconds,double proposedSeconds) =>
        currentSeconds<=0 || proposedSeconds<=0 || currentSeconds-proposedSeconds>=Math.Max(5,currentSeconds*0.05);

    string PlanCore(Game game,bool commit,string activeFunding=null)
    {
        buyingTools=false;
        plannedTransaction=false;
        transactionPriority=0;
        void QueueIntermediate(GoalRunner.Goal goal)=>choices.Add(goal with { IsIntermediate=true });
        string Transaction(string description,int priority=0)
        {
            plannedTransaction=true;
            transactionPriority=priority;
            if(commit && new[]{"Sold ","Bought ","Opened ","Upgraded ","Built ","Added ","Repaired "}
                .Any(prefix=>description.StartsWith(prefix,StringComparison.Ordinal))) RuntimeState.Log(description);
            return description;
        }
        if (!game.Entities.TryGetObjectById("MelvorBase:Bank", out var entity) || entity is not BankEntity bank)
            return "Waiting for the bank.";
        bankPressure=BankSpace.Pressure(bank);
        using var stock=new InventoryReservations(game,bank,FirstPending(),preparingTool,PendingReservations(),null);
        reservations=stock.Describe(bank);
        queueStatus="";
        queueRows.Clear();
        queueUpkeep=default;
        bool allSkills=queueOnly || focus=="All skills";
        if(!allSkills)
            queueRows.AddRange(queue.Where(e=>!completedQueue.Contains(e.Id))
                .Select(e=>e.Id+"\u001fPaused by focus\u001fSelect All skills to resume the queue."));
        var training=new Lazy<List<SkillCandidate>>(()=>CollectTraining(game,bank));
        if((!queueOnly && BankSpace.Free(bank)<=0) || !BankSpace.OutputsFit(bank,interruptedAction)) {
            var recovery=BankSpace.Recover(game,bank,AvailableRoute,commit,activeFunding);
            if(recovery.Transaction!=null) return Transaction(recovery.Transaction,3);
            if(AvailableGoal(recovery.Funding)) {
                QueueIntermediate(recovery.Funding with {Priority=3,QueueId=queueOnly?FirstPending()?.Id:null});
                return "Recover bank space to resume the interrupted goal.";
            }
        }
        if(BankSpace.OutputsFit(bank,interruptedAction)) interruptedAction=null;
        string Schedule((GoalRunner.Goal Goal,string Transaction) work,int priority)
        {
            if(work.Transaction!=null) return Transaction(lastTool=work.Transaction,priority);
            if(!AvailableGoal(work.Goal)) return null;
            QueueIntermediate(work.Goal with {Priority=priority});
            buyingTools=true;
            return purpose=work.Goal.Name;
        }
        string AutomaticPriorities()
        {
            if(Schedule(UnlockSkills.Prepare(game,bank,()=>training.Value,AvailableGoal,AvailableRoute,commit,activeFunding,focus),
                UnlockSkills.Priority) is { } unlockFirst) return unlockFirst;
            if(allSkills) {
                (GoalRunner.Goal Goal,string Transaction) ShopPassive()
                {
                    const string passiveShop=ToolUpgrades.PassiveSkillsOnly;
                    var purchase=ToolUpgrades.BuyWithRoutes(game,bank,passiveShop,false,activeFunding,preparingTool,AvailableRoute);
                    if(purchase!=null) return (null,purchase);
                    var goal=ToolUpgrades.Prepare(game,bank,passiveShop) ??
                        ToolUpgrades.EarnMissingGold(game,bank,passiveShop,preparingTool,AvailableRoute);
                    if(goal==null && ToolUpgrades.AvailableKey(game,passiveShop).Length>0)
                        goal=ToolUpgrades.PrepareTraining(game,bank,passiveShop,training.Value);
                    return (goal,null);
                }
                var passiveBids=new List<(GoalRunner.Goal Goal,string Transaction,PlannedTransaction Draft,double Score,double Delay)>();
                void OfferPassive(Func<(GoalRunner.Goal Goal,string Transaction)> plan,double recurringValue,double setupDelay)
                {
                    var draft=new PlannedTransaction();
                    (GoalRunner.Goal Goal,string Transaction) offer;
                    using(draft) offer=plan();
                    if(offer.Transaction==null && !AvailableGoal(offer.Goal)) return;
                    double acquisition=offer.Goal==null ? 0 : offer.Goal.FundingSeconds>0?offer.Goal.FundingSeconds :
                        offer.Goal.SecondsPerRun>0?offer.Goal.SecondsPerRun*offer.Goal.Remaining():90;
                    double score=(Math.Max(0,acquisition)+setupDelay)/recurringValue;
                    passiveBids.Add((offer.Goal,offer.Transaction,draft,score,Math.Max(0,acquisition)+setupDelay));
                }
                OfferPassive(ShopPassive,1.0,50);
                var farmProjection=PassiveSkills.ProjectProjection(game,bank,"Farming");
                OfferPassive(()=>PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,false,activeFunding,"Farming",projectsOnly:true),
                    farmProjection.Value,farmProjection.Delay);
                var ranchProjection=PassiveSkills.ProjectProjection(game,bank,"Ranching");
                OfferPassive(()=>PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,false,activeFunding,"Ranching",projectsOnly:true),
                    ranchProjection.Value,ranchProjection.Delay);
                if(passiveBids.Count>0) {
                    var ranked=passiveBids.OrderBy(b=>b.Score).ToArray();
                    var bid=ranked[0];
                    string transaction=bid.Transaction==null?null:bid.Draft.Select(bid.Transaction,commit);
                    var goal=bid.Goal==null?null:bid.Goal with {Decision=string.Join("\n",ranked.Select(r=>
                        (r.Goal?.Name??r.Transaction)+": "+GoalRunner.Duration(r.Delay)+" modeled time to first benefit"))};
                    if(Schedule((goal,transaction),PassiveSkills.Priority) is { } passiveProject) return passiveProject;
                }
            }
            return null;
        }
        if(!queueOnly && !RuntimeState.Options.QueueFirst && AutomaticPriorities() is { } automaticFirst) return automaticFirst;
        string focusedGoal=null;
        int focusedLevel=0;
        string selectedQueueId=null;
        var pending=allSkills?queue.Where(e=>!completedQueue.Contains(e.Id)).ToArray():Array.Empty<GoalWorkspace.Entry>();
        foreach(var entry in queueOnly?pending.Take(1):pending) {
            var plan=WorkspacePlanner.Plan(game,bank,entry,commit,AvailableRoute,queueOnly);
            bool transaction=plan.Kind==WorkspacePlanner.Decision.Transaction;
            void Status(string state,string reason)=>queueRows.Add(entry.Id+"\u001f"+state+"\u001f"+reason.Replace('\u001e',' ').Replace('\u001f',' '));
            if(plan.Complete) {
                Status("Done",plan.Message);
                if(!RuntimeState.Options.DryRun)
                    return Transaction(PlannedTransaction.Propose(plan.Message,()=>CompleteQueueGoal(entry),commit));
                if(queueOnly) return queueStatus=entry+"\t"+plan.Message;
                continue;
            }
            if(queueOnly) {
                if(plan.PassiveProduct!=null) queueUpkeep=(entry.Id,"Farming",plan.PassiveProduct);
                else if(plan.Skill is "Farming" or "Ranching" or "Herblore") queueUpkeep=(entry.Id,plan.Skill,null);
            }
            if(plan.Goal!=null && AvailableGoal(plan.Goal) || transaction) {
                Status("Ready",plan.Message);
                queueStatus=entry+"\t"+plan.Message;
                if(transaction) return Transaction(plan.Message);
                choices.Add(plan.Goal with {IsIntermediate=true,QueueId=entry.Id});
                buyingTools=true;
                return purpose=plan.Message;
            }
            if(plan.Skill is "Farming" or "Ranching" or "Herblore") {
                var upkeep=PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,commit,activeFunding,plan.Skill);
                if(upkeep.Transaction!=null || AvailableGoal(upkeep.Goal)) {
                    Status("Ready",plan.Message);
                    queueStatus=entry+"\t"+plan.Message;
                    if(upkeep.Transaction!=null) return Transaction(upkeep.Transaction);
                    QueueIntermediate(upkeep.Goal with {QueueId=entry.Id});
                    return purpose=upkeep.Goal.Name;
                }
            }
            if(plan.Skill!=null && (queueOnly || RuntimeState.Options.QueueFirst)) {
                var unlock=UnlockSkills.Prepare(game,bank,()=>training.Value,AvailableGoal,AvailableRoute,commit,activeFunding,plan.Skill);
                if(unlock.Transaction!=null || AvailableGoal(unlock.Goal)) {
                    Status("Ready",plan.Message);
                    queueStatus=entry+"\t"+plan.Message;
                    if(unlock.Transaction!=null) return Transaction(unlock.Transaction,2);
                    QueueIntermediate(unlock.Goal with {QueueId=entry.Id,Priority=2});
                    return purpose=unlock.Goal.Name;
                }
            }
            if(plan.Skill!=null && (training.Value.Any(c=>c.Skill==plan.Skill && AvailableGoal(c.Goal)) ||
                queueOnly && plan.Skill=="Hunting" && SpecialSkills.HuntSupplyLevel(game,bank)!=null)) {
                Status("Ready",plan.Message);
                selectedQueueId=entry.Id;
                queueStatus=entry+"\t"+plan.Message;
                focusedGoal=plan.Skill;
                focusedLevel=plan.Level;
                break;
            }
            Status(plan.Kind==WorkspacePlanner.Decision.NeedsPlayer?"Needs you":"Waiting",plan.Message);
            if(queueOnly) {
                queueStatus=entry+"\t"+plan.Message;
                return "Queue waiting: "+plan.Message;
            }
        }
        if(queueOnly && pending.Length==0)
            return queueStatus=queue.Count==0?"Queue is empty. Add and save a goal to start.":"Queue complete. Add another goal to continue.";
        if(!queueOnly && RuntimeState.Options.QueueFirst && focusedGoal==null && AutomaticPriorities() is { } automaticLater) return automaticLater;
        if(allSkills && queue.Count>0 && pending.Length==0 && !RuntimeState.Options.ResumeAfterQueue)
            return queueStatus="Goal queue complete. Automation is waiting for another goal.";

        string trainingFocus=focusedGoal??(queueStatus.Length>0?"All skills":focus);
        var space=!allSkills || queueStatus.Length>0 ? default : BankSpace.Prepare(game,bank,true,AvailableRoute,commit,activeFunding);
        if(space.Transaction!=null) return Transaction(lastTool=space.Transaction);
        if(AvailableGoal(space.Funding)) {
            QueueIntermediate(space.Funding);
            buyingTools=true;
            return purpose="Earn "+space.Funding.Name;
        }
        var config=RuntimeState.Options;
        if(allSkills && queueStatus.Length==0 && config.Priority=="GP per hour" && game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById("MelvorBase:GoldPieces",out var gp)) {
            long balance=bank.Wallet.GetQuantity(gp);
            long shortage=config.GoldTarget==0 ? 10000 : config.GoldTarget-balance;
            if(shortage>0) {
                var reserved=ToolUpgrades.ReservedItems(game);
                string sale=BankSales.Fund(game,bank,gp,shortage,"your gold priority",reserved,commit,activeFunding,waitForFull:true);
                if(sale!=null) return Transaction(lastTool=sale);
                var earning=BankSales.Earn(game,bank,gp,shortage,"your gold priority",reserved,AvailableRoute);
                if(AvailableGoal(earning)) {
                    QueueIntermediate(earning);
                    buyingTools=true;
                    return purpose=earning.Name;
                }
                return "GP priority: waiting for an enabled gold route or saleable surplus.";
            }
            return $"Gold target reached ({balance:N0} GP). Change the target or priority in Preferences.";
        }
        bool xpPriority=config.Priority=="XP per hour";
        bool skipTools=xpPriority || queueStatus.Length>0;
        if(trainingFocus=="Hunting" && training.Value.FirstOrDefault(c=>c.Skill=="Hunting" && c.NeedsSupplies &&
            c.Goal.IsIntermediate && AvailableGoal(c.Goal)) is { } traps) {
            buyingTools=true;
            QueueIntermediate(traps.Goal with {QueueId=selectedQueueId,SecondsPerRun=traps.Goal.Train.SecondsPerItem});
            return purpose=traps.Goal.Name;
        }
        string PreparePassive()
        {
            var setup=PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,commit,activeFunding,trainingFocus);
            if(setup.Transaction!=null) return Transaction(lastTool=setup.Transaction);
            if(!AvailableGoal(setup.Goal)) return null;
            buyingTools=true;
            QueueIntermediate(setup.Goal);
            return purpose=setup.Goal.Name;
        }
        if(allSkills && queueStatus.Length==0 && config.Priority=="Passive XP" && PreparePassive() is { } passiveFirst) return passiveFirst;
        if(!queueOnly) toolKey=ToolUpgrades.AvailableKey(game,focus);
        string tool=skipTools ? null : ToolUpgrades.BuyWithRoutes(game,bank,focus,commit,activeFunding,preparingTool,AvailableRoute);
        if(tool!=null) {
            buyingTools=true;
            lastTool=tool;
            return Transaction(lastTool);
        }
        string QueueTool(GoalRunner.Goal goal,string verb)
        {
            preparingTool=goal.ToolPurchaseId;
            buyingTools=true;
            afterStudy="";
            double time=goal.Remaining()*goal.SecondsPerRun;
            if(goal.ToolPurchaseId!=null && goal.Train.SourceSkill is { } source && double.IsFinite(time) && time>0)
            {
                var material=new SkillCandidate(source,0,goal.Train.Name,time,goal) { MaterialGoal=true };
                var study=NodeUpgrades.Evaluate(game,material);
                if(study?.Detour!=null && AvailableGoal(study.Detour.Goal)) {
                    QueueIntermediate(study.Detour.Goal);
                    afterStudy="Unlock "+study.Label+" and resume "+goal.Name;
                    return purpose=$"Study for {study.Label}. Estimated net savings {GoalRunner.Duration(study.NetSeconds)}.";
                }
                if(study!=null && study.Detour==null) {
                    var upgrade=PlannedTransaction.Propose("Unlock "+study.Label,()=>study.Unlock()?"Unlocked "+study.Label:null,commit);
                    if(upgrade!=null) return Transaction(lastNode=upgrade+" for "+goal.Name);
                }
            }
            QueueIntermediate(goal);
            return purpose=verb+goal.Name;
        }
        var toolSupplies=skipTools ? null : ToolUpgrades.Prepare(game,bank,focus,preparingTool);
        if(AvailableGoal(toolSupplies)) {
            return QueueTool(toolSupplies,"Acquire ");
        }
        var toolGold=skipTools ? null : ToolUpgrades.EarnMissingGold(game,bank,focus,preparingTool,AvailableRoute);
        if(AvailableGoal(toolGold)) return QueueTool(toolGold,"Earn ");
        
        var candidates=training.Value;
        var toolTraining=skipTools ? null : ToolUpgrades.PrepareTraining(game,bank,focus,candidates,preparingTool);
        if(!skipTools && !AvailableGoal(toolTraining) && preparingTool!=null) {
            preparingTool=null;
            var nextSupplies=ToolUpgrades.Prepare(game,bank,focus);
            if(AvailableGoal(nextSupplies)) return QueueTool(nextSupplies,"Acquire ");
            toolTraining=ToolUpgrades.PrepareTraining(game,bank,focus,candidates);
        }
        if(AvailableGoal(toolTraining)) {
            return QueueTool(toolTraining,"Train ");
        }
        if(queueStatus.Length==0 && (allSkills && config.Priority is ("Skill upgrades" or "Progression") ||
            trainingFocus is "Herblore" or "Farming" or "Ranching") &&
            PreparePassive() is { } passiveLater) return passiveLater;
        var pages = game.Data.GetDataRegistryOutput<GamesByMalcs.Melvor2.GameMenus.Pages.SkillNavigationOption>();
        var gateSkills = new Dictionary<string,List<(string Skill,int Level)>>();
        foreach(var name in UnlockSkills.Targets(game,trainingFocus)) {
            if (!pages.TryGetObjectById("MelvorBase:"+name,out var page)) continue;
            var unmet=new[]{page.Requirements,page.DisplayRequirements}.Where(g=>g!=null && !g.AreMet)
                .SelectMany(g=>g.Conditions).Where(c=>!c.IsMet).ToArray();
            if (unmet.Any(c=>c is EnemyStatisticCondition && !c.IsOr)) continue;
            foreach(var c in unmet.OfType<LevelCondition>().Where(c=>!c.IsOr)) {
                string skill=c.Component.Entity.LocalId;
                if(!gateSkills.TryGetValue(skill,out var gates)) gateSkills[skill]=gates=new();
                gates.Add((name,c.Level));
            }
        }
        var allowed=new HashSet<string>{trainingFocus};
        void AddPrerequisites(string name) {
            if (!pages.TryGetObjectById("MelvorBase:"+name,out var entry)) return;
            foreach(var group in new[]{entry.Requirements,entry.DisplayRequirements}.Where(g=>g?.AreMet==false))
                foreach(var gate in group.Conditions.OfType<LevelCondition>().Where(c=>!c.IsMet)) {
                    string dependency=gate.Component.Entity.LocalId;
                    if(SkillNames.Contains(dependency) && allowed.Add(dependency)) AddPrerequisites(dependency);
                }
        }
        if (trainingFocus!="All skills") AddPrerequisites(trainingFocus);
        string trapPrerequisite=null;
        if(trainingFocus=="Hunting" && !candidates.Any(c=>c.Skill=="Hunting" && AvailableGoal(c.Goal)) &&
            SpecialSkills.HuntSupplyLevel(game,bank) is { } required) {
            trapPrerequisite=required.Component.Entity.LocalId;
            if(allowed.Add(trapPrerequisite)) AddPrerequisites(trapPrerequisite);
        }
        var lines=new List<string>();
        double TotalSeconds(SkillCandidate c)
        {
            if(xpPriority) {
                var xp=game.LeveledEntities.FirstOrDefault(s=>s.Id=="MelvorBase:"+c.Skill)?.Experience;
                double gain=xp!=null && c.Level>xp.Level ? xp.Table.GetXpForLevel(c.Level)-xp.Xp : 0;
                return gain>0 ? (c.EstimatedSeconds+c.SupplySeconds)/gain : double.PositiveInfinity;
            }
            double benefit=1;
            if(c.Detail?.StartsWith("Unlock: ")==true) benefit+=1;
            if(gateSkills.TryGetValue(c.Skill,out var gates))
            {
                int level=game.LeveledEntities.FirstOrDefault(s=>s.Id=="MelvorBase:"+c.Skill)?.Experience.Level ?? 0;
                benefit+=4*gates.Sum(g=>Math.Min(1d,(c.Level-level)/(double)Math.Max(1,g.Level-level)));
            }
            return (c.EstimatedSeconds+c.SupplySeconds)/benefit;
        }
        foreach(var c in candidates.Where(c=>AvailableGoal(c.Goal) && (trainingFocus=="All skills" || allowed.Contains(c.Skill)))
            .OrderByDescending(c=>preparedTarget==(c.Skill,c.Level))
            .ThenByDescending(c=>trainingFocus=="All skills" || allowed.Contains(c.Skill))
            .ThenByDescending(c=>!xpPriority && c.OpensSkill).ThenBy(TotalSeconds)
            .ThenBy(c=>c.Skill,StringComparer.Ordinal).ThenBy(c=>c.ActionName,StringComparer.Ordinal).Take(1)) {
            int runs=c.Goal.Remaining();
            double secondsPerRun=!c.OpensSkill && runs>0 && double.IsFinite(c.EstimatedSeconds) ? c.EstimatedSeconds/runs : 0;
            afterStudy="";
            preparedTarget=null;
            // Extend the payback window for a long training goal, with at most two future levels at today's rate.
            var studyHorizon=c;
            if(c.Skill==focusedGoal && focusedLevel>c.Level && c.ExactCycles>0 && !c.OpensSkill &&
                game.LeveledEntities.FirstOrDefault(s=>s.Id=="MelvorBase:"+c.Skill)?.Experience is { } xp) {
                double current=xp.Table.GetXpForLevel(c.Level)-xp.Xp;
                double projected=xp.Table.GetXpForLevel(Math.Min(focusedLevel,c.Level+2))-xp.Xp;
                if(current>0 && projected>current) {
                    double scale=Math.Min(4,projected/current);
                    studyHorizon=c with {ExactCycles=c.ExactCycles*scale,EstimatedSeconds=c.EstimatedSeconds*scale};
                }
            }
            var prep=!queueOnly && !xpPriority && !c.OpensSkill && c.ExactCycles>0 ? NodeUpgrades.Evaluate(game,studyHorizon) : null;
            if(prep!=null) {
                string saved=GoalRunner.Duration(prep.NetSeconds);
                if(prep.Detour!=null) {
                    preparedTarget=(c.Skill,c.Level);
                    var study=prep.Detour;
                    int studyRuns=study.Goal.Remaining();
                    QueueIntermediate(study.Goal with { SecondsPerRun=studyRuns>0 ? prep.StudySeconds/studyRuns : 0 });
                    afterStudy="Unlock "+prep.Label+" and resume "+c.Goal.Name;
                    purpose=$"Study for {prep.Label} before {c.Goal.Name}. Estimated study {GoalRunner.Duration(prep.StudySeconds)}, net time saved {saved}.";
                    return purpose;
                }
                var unlock=PlannedTransaction.Propose("Unlock "+prep.Label,()=>prep.Unlock()?"Unlocked "+prep.Label:null,commit);
                if(unlock!=null) {
                    preparedTarget=(c.Skill,c.Level);
                    lastNode=$"Unlocked {prep.Label} for {c.Goal.Name}. Estimated time saved {saved}.";
                    afterStudy="Recalculate "+c.Goal.Name+" with the new bonus";
                    return Transaction(lastNode);
                }
            }
            string decision=string.Join("\n",candidates.Where(option=>option.Skill==c.Skill && AvailableGoal(option.Goal))
                .OrderBy(TotalSeconds).Take(3).Select(option=>option.ActionName+": "+GoalRunner.Duration(option.EstimatedSeconds+option.SupplySeconds)));
            var queuedExperience=queueOnly && c.Skill==focusedGoal && !c.OpensSkill
                ? game.LeveledEntities.FirstOrDefault(s=>s.LocalId==focusedGoal)?.Experience : null;
            choices.Add(c.Goal with {SecondsPerRun=secondsPerRun,TrainingSkill=c.OpensSkill?null:c.Skill,
                Complete=queuedExperience==null?c.Goal.Complete:()=>queuedExperience.Level>=focusedLevel || c.Goal.Complete(),
                IsIntermediate=c.Goal.IsIntermediate || queueStatus.Length>0 || c.Skill==trapPrerequisite,Decision=decision,QueueId=selectedQueueId});
            trainingExperience=!c.OpensSkill ? game.LeveledEntities.FirstOrDefault(s=>s.Id=="MelvorBase:"+c.Skill)?.Experience : null;
            trainingLevel=trainingExperience?.Level ?? 0;
            purpose=c.Goal.Name;
            if(c.Skill==trapPrerequisite) purpose+=" to unlock supplies for Hunting";
            if(c.Detail?.StartsWith("Unlock: ")==true) purpose+=" to unlock "+c.Detail.Substring(8);
            if(!c.OpensSkill && gateSkills.TryGetValue(c.Skill,out var downstream))
                purpose+=" toward access to "+string.Join(", ",downstream.Select(g=>g.Skill).Distinct());
            else if(focus=="All skills" && !c.OpensSkill && c.Detail?.StartsWith("Unlock: ")!=true)
                purpose+=xpPriority?" (best estimated XP/h)":" (best estimated progress for the time)";
            if(c.SupplySeconds>0 && double.IsFinite(c.SupplySeconds))
                purpose+=". Supplies estimated at "+GoalRunner.Duration(c.SupplySeconds);
            return purpose;
        }
        if(lines.Count==0) {
            preparedTarget=null;
            afterStudy="";
            if(trainingFocus is ("Farming" or "Ranching") && NodeUpgrades.PlanPassive(game,trainingFocus,commit) is { } node)
                return Transaction(lastNode=node);
            if(trainingFocus!="All skills" && pages.TryGetObjectById("MelvorBase:"+trainingFocus,out var page)) {
                var unmet=new[]{page.Requirements,page.DisplayRequirements}.Where(g=>g!=null && !g.AreMet)
                    .SelectMany(g=>g.Conditions).Where(c=>!c.IsMet).Select(c=>c.GetTaskDescription(false,false));
                lines.AddRange(unmet.Select(text=>"Requires: "+text));
            }
            if(lines.Count==0) lines.Add(focus is "Farming" or "Ranching" ? "Waiting for the next passive activity." : "No active route available with current unlocks and supplies.");
        }
        string unable=string.Join(" ",lines);
        if(queueOnly) {
            queueRows.Add(selectedQueueId+"\u001fWaiting\u001f"+unable);
            queueStatus+="\t"+unable;
            return "Queue waiting: "+unable;
        }
        return unable;
    }
}
