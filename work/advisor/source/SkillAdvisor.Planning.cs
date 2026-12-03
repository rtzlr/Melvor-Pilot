using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Combat.Statistics;

public sealed partial class SkillAdvisor
{
    readonly record struct QueuedGoalPlan(string Message,GoalWorkspace.Entry Entry=null,
        string TrainingSkill=null,int TargetLevel=0);

    void QueueIntermediate(GoalRunner.Goal goal)=>choices.Add(goal with { IsIntermediate=true });

    QueuedGoalPlan PlanQueuedGoals(Game game,BankEntity bank,IEnumerable<GoalWorkspace.Entry> pending,
        Lazy<List<SkillCandidate>> training,bool commit,string activeFunding,Func<string,int,string> transactionFor,bool fallback=false)
    {
        var queuePolicy=QueuePolicy;
        void Status(GoalWorkspace.Entry entry,string state,string reason)=>queueRows.Add(entry.Id+"\u001f"+state+"\u001f"+reason.Replace('\u001e',' ').Replace('\u001f',' '));
        bool Skip(GoalWorkspace.Entry entry) {
            if(!ShouldSkip(game,bank,entry))return false;
            string reason="Condition not met: "+QueueRuleLabel(entry.Condition,entry.ConditionTarget,entry.ConditionAmount);
            Status(entry,"Skipped",reason);
            if(!RuntimeState.Options.DryRun && !isQueueReview) {
                skippedPass.Add(entry.Id);
                queueOutcomes[entry.Id]=reason;
                SaveQueueCheckpoint();
            }
            return true;
        }
        foreach(var entry in queuePolicy.Candidates(pending,Skip)) {
            if(entry.Condition.Length>0 && !CheckQueueRule(game,bank,entry.Condition,entry.ConditionTarget,entry.ConditionAmount,0)) {
                string reason="Condition not met: "+QueueRuleLabel(entry.Condition,entry.ConditionTarget,entry.ConditionAmount);
                Status(entry,"Waiting",reason);
                if(queueOnly)return new(queueStatus="Queue waiting: "+reason);
                continue;
            }
            if(CheckQueueRule(game,bank,entry.Stop,entry.StopTarget,entry.StopAmount,QueueElapsed(entry.Id))) {
                string reason="Stopped at "+QueueRuleLabel(entry.Stop,entry.StopTarget,entry.StopAmount);
                if(RuntimeState.Options.DryRun)return new(queueStatus=reason);
                return new(transactionFor(PlannedTransaction.Propose(reason,()=>CompleteQueueGoal(entry,reason),commit),0));
            }
            if(fallback && entry.Kind is not ("Skill level" or "Item stock" or "Gather more" or "Action count"))
                return new("Fallback waiting: select a stockpile, gathering, skill level, or activity goal.");
            var plan=WorkspacePlanner.Plan(game,bank,entry,commit,AvailableRoute,queueOnly,
                acquiredCount:()=>actionProgress.GetValueOrDefault(entry.Id),credit:quantity=>CreditGathering(entry,quantity),
                actionCount:entry.Kind=="Action count"?key=>QueuedActionCount(game,entry.Id,key):null,
                protectQueueMaterials:fallback,queueRules:queueSettings);
            bool transaction=plan.Kind==WorkspacePlanner.Decision.Transaction;
            if(plan.Complete) {
                Status(entry,"Done",plan.Message);
                if(!RuntimeState.Options.DryRun)
                    return new(transactionFor(PlannedTransaction.Propose(plan.Message,()=>CompleteQueueGoal(entry,plan.Message),commit),0));
                if(queueOnly) return new(queueStatus=entry+"\t"+plan.Message);
                continue;
            }
            if(queueOnly) {
                if(plan.PassiveProduct!=null) queueUpkeep=(entry.Id,plan.PassiveSkill??"Farming",plan.PassiveProduct);
                else if(plan.Skill is "Farming" or "Ranching" or "Herblore") queueUpkeep=(entry.Id,plan.Skill,null);
            }
            if(plan.Goal!=null && AvailableGoal(plan.Goal) || transaction) {
                Status(entry,"Ready",plan.Message);
                queueStatus=entry+"\t"+plan.Message;
                if(transaction) return new(transactionFor(plan.Message,0));
                choices.Add(plan.Goal with {IsIntermediate=true,QueueId=entry.Id});
                buyingTools=true;
                return new(purpose=plan.Message);
            }
            if(!fallback && plan.Skill is ("Farming" or "Ranching" or "Herblore")) {
                var upkeep=PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,commit,activeFunding,plan.Skill);
                if(upkeep.Transaction!=null || AvailableGoal(upkeep.Goal)) {
                    Status(entry,"Ready",plan.Message);
                    queueStatus=entry+"\t"+plan.Message;
                    if(upkeep.Transaction!=null) return new(transactionFor(upkeep.Transaction,0));
                    QueueIntermediate(upkeep.Goal with {QueueId=entry.Id});
                    return new(purpose=upkeep.Goal.Name);
                }
            }
            if(!fallback && plan.Skill!=null && queuePolicy.MayPrepareQueuedUnlock) {
                var unlock=UnlockSkills.Prepare(game,bank,()=>training.Value,AvailableGoal,AvailableRoute,commit,activeFunding,plan.Skill);
                if(unlock.Transaction!=null || AvailableGoal(unlock.Goal)) {
                    Status(entry,"Ready",plan.Message);
                    queueStatus=entry+"\t"+plan.Message;
                    if(unlock.Transaction!=null) return new(transactionFor(unlock.Transaction,2));
                    QueueIntermediate(unlock.Goal with {QueueId=entry.Id,Priority=2});
                    return new(purpose=unlock.Goal.Name);
                }
            }
            if(fallback && plan.Skill!=null) {
                var safe=training.Value.Where(c=>c.Skill==plan.Skill && c.Goal.Costs.Count==0 && AvailableGoal(c.Goal))
                    .OrderBy(c=>c.EstimatedSeconds).FirstOrDefault();
                if(safe!=null) {
                    var experience=game.LeveledEntities.First(s=>s.LocalId==plan.Skill).Experience;
                    var goal=safe.Goal;
                    choices.Add(goal with { QueueId=entry.Id,IsIntermediate=true,
                        Complete=()=>experience.Level>=plan.Level && plan.Level>0 || goal.Complete() });
                    return new(purpose=goal.Name);
                }
                return new("Fallback waiting: this route could consume queued supplies.");
            }
            if(plan.Skill!=null && (training.Value.Any(c=>c.Skill==plan.Skill && AvailableGoal(c.Goal)) ||
                queueOnly && plan.Skill=="Hunting" && SpecialSkills.HuntSupplyLevel(game,bank)!=null)) {
                Status(entry,"Ready",plan.Message);
                queueStatus=entry+"\t"+plan.Message;
                return new(null,entry,plan.Skill,plan.Level);
            }
            if(plan.MasteryTaskId!=null && !plan.Background && !isQueueReview && !RuntimeState.Options.DryRun)
                deferred["mastery-task:"+plan.MasteryTaskId]=Environment.TickCount64+60000;
            Status(entry,plan.Kind==WorkspacePlanner.Decision.NeedsPlayer?"Needs you":"Waiting",plan.Message);
            if(blockerReason.Length==0 && (queueOnly || plan.Kind==WorkspacePlanner.Decision.NeedsPlayer)) {
                blockerReason=plan.Message;
                blockerAction=plan.NextStep??(plan.Kind==WorkspacePlanner.Decision.NeedsPlayer
                    ?"Check the selected goal and its requirements in Melvor."
                    :"Pilot will recheck this goal as your game state changes.");
            }
            if(queueOnly) {
                queueStatus=entry+"\t"+plan.Message;
                return new("Queue waiting: "+plan.Message);
            }
        }
        return default;
    }

    FarmingRecipe masteryCrop;
    string masteryTask;

    bool MasteryMode=>!queueOnly && RuntimeState.Options.Priority==AutomationOptions.MasteryMode;

    string PlanMastery(Game game,BankEntity bank,Lazy<List<SkillCandidate>> training,bool commit,
        string activeFunding,Func<string,int,string> transaction)
    {
        const int priority=1;
        var entry=new GoalWorkspace.Entry("mastery","Mastery",focus,0);
        var plan=WorkspacePlanner.Plan(game,bank,entry,commit,AvailableRoute,preferredMasteryTask:masteryTask);
        masteryTask=plan.MasteryTaskId;
        purpose=plan.Message;
        masteryCrop=plan.PassiveCrop;
        if(plan.Kind==WorkspacePlanner.Decision.Transaction) return transaction(plan.Message,priority);
        if(AvailableGoal(plan.Goal)) {
            var goal=plan.Goal;
            if(goal.Costs.Count>0) {
                int nextBatch=Math.Max(0,goal.Remaining()-RuntimeState.Options.CraftBatch);
                var complete=goal.Complete;
                goal=goal with {Complete=()=>complete() || goal.Remaining()<=nextBatch,IsIntermediate=true};
            }
            choices.Add(goal with {Priority=priority});
            return purpose;
        }
        if(plan.Skill!=null) {
            var work=UnlockSkills.Prepare(game,bank,()=>training.Value,AvailableGoal,AvailableRoute,commit,activeFunding,plan.Skill);
            if(work.Transaction!=null) return transaction(work.Transaction,priority);
            if(AvailableGoal(work.Goal)) {
                QueueIntermediate(work.Goal with {Priority=priority});
                return purpose;
            }
            if(plan.Skill is "Farming" or "Ranching" or "Herblore") {
                var upkeep=PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,commit,activeFunding,plan.Skill);
                if(upkeep.Transaction!=null) return transaction(upkeep.Transaction,priority);
                if(AvailableGoal(upkeep.Goal)) {
                    QueueIntermediate(upkeep.Goal with {Priority=priority});
                    return purpose;
                }
            }
            var prerequisite=training.Value.Where(c=>c.Skill==plan.Skill && AvailableGoal(c.Goal))
                .OrderBy(c=>c.EstimatedSeconds+c.SupplySeconds).FirstOrDefault();
            if(prerequisite!=null) {
                var experience=game.LeveledEntities.FirstOrDefault(s=>s.LocalId==plan.Skill)?.Experience;
                var goal=prerequisite.Goal;
                if(plan.Level>0 && experience!=null && !goal.IsIntermediate) {
                    // Honor the prerequisite even if the route was sized for a later milestone.
                    var oldComplete=goal.Complete;
                    goal=goal with {Complete=()=>experience.Level>=plan.Level || oldComplete()};
                }
                QueueIntermediate(goal with {Priority=priority,TrainingSkill=prerequisite.Skill,
                    NextAction="Recheck the Mastery Guild task"});
                return purpose;
            }
            if(plan.Skill=="Hunting" && SpecialSkills.HuntSupplyLevel(game,bank) is { } level) {
                var preparation=training.Value.FirstOrDefault(c=>c.Skill==level.Component.Entity.LocalId && AvailableGoal(c.Goal));
                if(preparation!=null) {
                    QueueIntermediate(preparation.Goal with {Priority=priority,NextAction="Craft the required Hunting traps"});
                    return purpose;
                }
            }
        }
        if(!plan.Complete) {
            if(plan.Details!=null)blockerReason=plan.Details;
            if(plan.MasteryTaskId!=null && !plan.Background && !isQueueReview && !RuntimeState.Options.DryRun) {
                deferred["mastery-task:"+plan.MasteryTaskId]=Environment.TickCount64+60000;
                masteryTask=null;
            }
            if(blockerReason.Length==0)blockerReason=purpose;
            blockerAction=plan.NextStep??"Pilot will recheck the Mastery Guild task when requirements change.";
        }
        return purpose;
    }

    string CompleteQueueGoal(GoalWorkspace.Entry entry,string reason)
    {
        completedQueue.Add(entry.Id);
        var progress=string.Join("\n",completedQueue);
        try { RuntimeState.WriteProfile(GoalWorkspace.ProgressFile,progress); }
        catch(IOException) { completedQueue.Remove(entry.Id); persistenceWarning="Could not save completed goal progress.";return null; }
        catch(UnauthorizedAccessException) { completedQueue.Remove(entry.Id); persistenceWarning="Could not save completed goal progress.";return null; }
        queueProgress=progress;
        queueOutcomes[entry.Id]=reason+" ("+GoalRunner.Duration(QueueElapsed(entry.Id)/1000d)+")";
        SaveQueueCheckpoint();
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
            bool protectOpeningStock=RuntimeState.Options.Priority=="GP per hour" && !RuntimeState.Options.SellExistingForGp &&
                choices[0].FundingPurpose=="your gold priority";
            (string Transaction,GoalRunner.Goal Funding) recovery;
            using(emergency) recovery=protectOpeningStock?default:BankSpace.Recover(game,targetBank,AvailableRoute,false,null);
            if(recovery.Transaction!=null || AvailableGoal(recovery.Funding)) {
                interruptedAction=choices[0].Train;
                string queuedGoal=choices[0].QueueId;
                choices.Clear();
                if(AvailableGoal(recovery.Funding)) choices.Add(recovery.Funding with {Priority=3,IsIntermediate=true,QueueId=queuedGoal});
                description=recovery.Transaction??recovery.Funding.Name;
                proposal=emergency;
            } else if(queueOnly || protectOpeningStock) {
                int missingSlots=BankSpace.OutputSlotsNeeded(targetBank,choices[0].Train);
                blockerReason=choices[0].Train.Name+" needs more bank space.";
                blockerAction=$"Free {missingSlots:N0} bank slot{(missingSlots==1?"":"s")} so Pilot can resume.";
                choices.Clear();
                return "Waiting for bank space for the next step.";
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
        if(queueStatus.Length>0 && (result.StartsWith("Bought ",StringComparison.Ordinal) ||
            result.StartsWith("Sold ",StringComparison.Ordinal)))queueMadeProgress=true;
        return result;
    }

    bool HasBetterPlan(Game game,GoalRunner.Goal current)
    {
        bool reviewingMastery=MasteryMode && current.MasteryTaskId!=null && runner.MasteryReviewSafe;
        if(!reviewingMastery && current.QueueId!=queueSettings.Fallback &&
            game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity) && entity is BankEntity bank &&
            RoutePlanner.ShouldKeepBatch(current.FinishBatch || runner.CurrentGoal==current && runner.FinishingBatch,
                runner.ProductiveBatch,BankSpace.OutputsFit(bank,runner.CurrentAction??current.Train))) return false;
        SkillAdvisor Preview(string filter=null)
        {
            var planner=new SkillAdvisor {
                focus=focus, preparingTool=preparingTool, preparedTarget=preparedTarget, fundingRouteFilter=filter,gpOpeningStock=gpOpeningStock,
                queue=queue, completedQueue=completedQueue,queueOnly=queueOnly,queueSettings=queueSettings,masteryTask=masteryTask,interruptedAction=runner.CurrentAction??interruptedAction
            };
            planner.isQueueReview=true;
            planner.queueMadeProgress=queueMadeProgress;
            planner.totalFinishedQueueMs=totalFinishedQueueMs;
            foreach(var pair in actionProgress)planner.actionProgress.Add(pair.Key,pair.Value);
            foreach(var pair in observedCounters)planner.observedCounters.Add(pair.Key,pair.Value);
            planner.lastQueueFinish=lastQueueFinish;
            foreach(var pair in queuedMs)planner.queuedMs.Add(pair.Key,pair.Value);
            planner.skippedPass.UnionWith(skippedPass);
            planner.chainVisited.UnionWith(chainVisited);
            foreach(var pair in deferred) planner.deferred.Add(pair.Key,pair.Value);
            return planner;
        }
        var preview=Preview();
        var description=preview.PlanCore(game,false,current.FundingPurpose);
        if(preview.blockerReason.Length>0) {
            blockerReason=preview.blockerReason;
            blockerAction=preview.blockerAction;
        }
        if(preview.plannedTransaction) return preview.transactionPriority>=current.Priority;
        var nextGoal=preview.choices.FirstOrDefault();
        if(reviewingMastery && nextGoal?.MasteryTaskId!=null) return nextGoal.MasteryTaskId!=current.MasteryTaskId;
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

    internal static bool WorthFundingSwitch(double currentSeconds,double proposedSeconds) =>
        currentSeconds<=0 || proposedSeconds<=0 || currentSeconds-proposedSeconds>=Math.Max(5,currentSeconds*0.05);

    string PlanCore(Game game,bool commit,string activeFunding=null)
    {
        buyingTools=false;
        plannedTransaction=false;
        transactionPriority=0;
        blockerReason=blockerAction="";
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
        var queuePolicy=QueuePolicy;
        bool allSkills=queuePolicy.UsesQueue;
        if(!allSkills)
            queueRows.AddRange(queue.Where(e=>!completedQueue.Contains(e.Id))
                .Select(e=>e.Id+(MasteryMode?"\u001fPaused by Mastery\u001fChange mode to resume the queue.":"\u001fPaused by focus\u001fSelect All skills to resume the queue.")));
        var training=new Lazy<List<SkillCandidate>>(()=>CollectTraining(game,bank));
        if(queuePolicy.UsesQueue && QueueStopReached(game,bank)) return queueStatus=QueueStopMessage();
        bool openingStockProtected=!queueOnly && RuntimeState.Options.Priority=="GP per hour" && !RuntimeState.Options.SellExistingForGp;
        if(!allSkills && !openingStockProtected && (!queueOnly && BankSpace.Free(bank)<=0 || !BankSpace.OutputsFit(bank,interruptedAction))) {
            var recovery=BankSpace.Recover(game,bank,AvailableRoute,commit,activeFunding);
            if(recovery.Transaction!=null) return Transaction(recovery.Transaction,3);
            if(AvailableGoal(recovery.Funding)) {
                QueueIntermediate(recovery.Funding with {Priority=3,QueueId=queueOnly?FirstPending()?.Id:null});
                return "Recover bank space to resume the interrupted goal.";
            }
        }
        if(BankSpace.OutputsFit(bank,interruptedAction)) interruptedAction=null;
        if(MasteryMode) return PlanMastery(game,bank,training,commit,activeFunding,Transaction);
        string Schedule((GoalRunner.Goal Goal,string Transaction) work,int priority)
        {
            if(work.Transaction!=null) return Transaction(lastTool=work.Transaction,priority);
            if(!AvailableGoal(work.Goal)) return null;
            QueueIntermediate(work.Goal with {Priority=priority});
            buyingTools=true;
            return purpose=work.Goal.Name;
        }
        bool focusedGold=!queueOnly && RuntimeState.Options.Priority=="GP per hour";
        string AutomaticPriorities()
        {
            if(focusedGold)return null;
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
        bool explicitBlockedBehavior=allSkills && queueSettings.WhenBlocked!="Default";
        if(queuePolicy.AutomaticBeforeQueue && !explicitBlockedBehavior &&
            (!allSkills || PendingQueue().Any() || queueSettings.End=="Default" && !queuePolicy.WaitsWhenEmpty(queue.Count>0) &&
                !queueSettings.Repeat && queueSettings.Next.Length==0) && AutomaticPriorities() is { } automaticFirst) return automaticFirst;
        var pending=allSkills?PendingQueue().ToArray():Array.Empty<GoalWorkspace.Entry>();
        var queuePlan=PlanQueuedGoals(game,bank,pending,training,commit,activeFunding,Transaction);
        bool hasPending=(RuntimeState.Options.DryRun || isQueueReview)
            ? pending.Any(e=>!ShouldSkip(game,bank,e)) : PendingQueue().Any();
        bool blocked=allSkills && hasPending && (queuePlan.Message==null && queuePlan.TrainingSkill==null ||
            queuePlan.Message?.StartsWith("Queue waiting:",StringComparison.Ordinal)==true);
        string behavior=blocked?queueSettings.WhenBlocked:queueSettings.End;
        bool useFallback=allSkills && (blocked || !hasPending) && behavior=="Fallback goal";
        if(allSkills && !hasPending && EndQueuePass(commit) is { } ending) {
            return queueSettings.Repeat && queueMadeProgress || queueSettings.Next.Length>0 && !chainVisited.Contains(queueSettings.Next)
                ? Transaction(ending) : queueStatus=ending;
        }
        if(useFallback && queue.FirstOrDefault(e=>e.Id==queueSettings.Fallback && !completedQueue.Contains(e.Id) && !skippedPass.Contains(e.Id)) is { } fallback) {
            var fallbackPlan=PlanQueuedGoals(game,bank,new[]{fallback},training,commit,activeFunding,Transaction,fallback:true);
            if(fallbackPlan.Entry!=null || fallbackPlan.Message!=null)queuePlan=fallbackPlan;
        }
        if(blocked && (behavior=="Idle" || queueOnly && behavior!="Progression" && queuePlan.Message==null && choices.Count==0))
            return queueStatus=queuePlan.Message??"Waiting for a queued goal to become reachable.";
        if(blocked && behavior=="Progression"){queuePlan=default;queueStatus="";}
        if(queuePlan.Message!=null) return queuePlan.Message;
        string focusedGoal=queuePlan.TrainingSkill;
        int focusedLevel=queuePlan.TargetLevel;
        string selectedQueueId=queuePlan.Entry?.Id;
        if(allSkills && !hasPending && focusedGoal==null && (queueSettings.End=="Idle" || queueSettings.End=="Fallback goal" ||
            queueOnly && queueSettings.End!="Progression"))
            return queueStatus=queue.Count==0?"Queue is empty. Add and save a goal to start.":"Queue complete. Add another goal to continue.";
        if(!hasPending && queueSettings.End=="Default" && queuePolicy.WaitsWhenEmpty(queue.Count>0))
            return queueStatus="Goal queue complete. Automation is waiting for another goal.";
        if((queuePolicy.AutomaticAfterQueue || explicitBlockedBehavior && !queueOnly || behavior=="Progression") &&
            focusedGoal==null && AutomaticPriorities() is { } automaticLater) return automaticLater;

        string trainingFocus=focusedGoal??(queueOnly || queueStatus.Length>0?"All skills":focus);
        var space=!allSkills || queueStatus.Length>0 || focusedGold && !RuntimeState.Options.SellExistingForGp ? default : BankSpace.Prepare(game,bank,true,AvailableRoute,commit,activeFunding);
        if(space.Transaction!=null) return Transaction(lastTool=space.Transaction);
        if(AvailableGoal(space.Funding)) {
            QueueIntermediate(space.Funding);
            buyingTools=true;
            return purpose="Earn "+space.Funding.Name;
        }
        var config=RuntimeState.Options;
        if(focusedGold && focusedGoal==null && queueStatus.Length==0 && game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById("MelvorBase:GoldPieces",out var gp)) {
            long balance=bank.Wallet.GetQuantity(gp);
            long shortage=config.GoldTarget==0 ? 10000 : config.GoldTarget-balance;
            if(shortage>0) {
                var reserved=ToolUpgrades.ReservedItems(game);
                var opening=config.SellExistingForGp?null:gpOpeningStock??bank.Inventory.Stacks.Where(s=>!s.IsPlaceholder)
                    .GroupBy(s=>s.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(s=>(long)s.Quantity));
                if(!config.DryRun && !isQueueReview)gpOpeningStock=opening;
                string sale=BankSales.Fund(game,bank,gp,shortage,"your gold priority",reserved,commit,activeFunding,waitForFull:true,openingStock:opening);
                if(sale!=null) return Transaction(lastTool=sale);
                var earning=BankSales.Earn(game,bank,gp,shortage,"your gold priority",reserved,AvailableRoute,
                    openingStock:opening,focus:focus);
                if(AvailableGoal(earning)) {
                    QueueIntermediate(earning);
                    buyingTools=true;
                    return purpose=earning.Name;
                }
                blockerReason=focus=="All skills"?"No enabled gold route or saleable surplus.":
                    "No eligible gold route for "+focus+".";
                blockerAction="Change skill focus or review earning and sale permissions in Preferences.";
                return "GP priority: "+blockerReason;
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
        if(!queueOnly && !allSkills && config.TendPassiveSkillsDuringFocus && queueStatus.Length==0 &&
            Schedule(PassiveSkills.PrepareFocused(game,bank,AvailableGoal,AvailableRoute,commit,activeFunding,"All skills",upkeepOnly:true),
                PassiveSkills.Priority) is { } restock) return restock;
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
            string decision=c.Goal.Decision??string.Join("\n",candidates.Where(option=>option.Skill==c.Skill && AvailableGoal(option.Goal))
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
            if(lines.Count==0 && FoodSkills.SupplyBlocker(game,bank,trainingFocus) is {Reason:not null} supplies) {
                lines.Add(supplies.Reason);
                blockerReason=supplies.Reason;
                blockerAction=supplies.Action;
            }
            if(lines.Count==0) lines.Add(focus is "Farming" or "Ranching" ? "Waiting for the next passive activity." : "No active route available with current unlocks and supplies.");
        }
        string unable=string.Join(" ",lines);
        if(queueOnly) {
            queueRows.Add(selectedQueueId+"\u001fWaiting\u001f"+unable);
            queueStatus+="\t"+unable;
            blockerReason=unable;
            if(blockerAction.Length==0)blockerAction="Check the skill's unlocks and supplies in Melvor. Pilot will recheck this goal.";
            return "Queue waiting: "+unable;
        }
        return unable;
    }
}
