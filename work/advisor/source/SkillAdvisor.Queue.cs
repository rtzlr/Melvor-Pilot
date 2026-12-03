using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;

public sealed partial class SkillAdvisor
{
    GoalWorkspace.Settings queueSettings=new();
    readonly Dictionary<string,long> queuedMs=new();
    readonly Dictionary<string,string> queueOutcomes=new();
    readonly Dictionary<string,long> actionProgress=new();
    readonly Dictionary<string,long> observedCounters=new();
    long nextQueueCheckpoint;
    readonly HashSet<string> skippedPass=new();
    readonly HashSet<string> chainVisited=new();
    long lastQueueTick,totalFinishedQueueMs;
    int queuePass;
    bool queueMadeProgress,isQueueReview;
    GoalRunner.Goal watchedQueueGoal;
    double watchedQueueProgress;
    string activePreviewRequest="";
    string lastQueueFinish="";

    long QueuedActionCount(Game game,string entryId,string key)
    {
        int split=key.IndexOf('|');
        if(split<0 || !game.Entities.TryGetObjectById(key[..split],out var entity) ||
            entity is not GamesByMalcs.Melvor2.Entities.GameEntity owner ||
            !owner.Components.TryGetValue("Action",out var component) ||
            QueueActionCounter.For(component) is not { } counter)return 0;
        long value=counter.Value(entryId);
        if(!observedCounters.TryGetValue(entryId,out long previous))previous=value;
        long progress=actionProgress.GetValueOrDefault(entryId)+Math.Max(0,value-previous);
        if(!isQueueReview && !RuntimeState.Options.DryRun) {
            observedCounters[entryId]=value;
            actionProgress[entryId]=progress;
        }
        return progress;
    }

    void LoadQueueCheckpoint()
    {
        string transition=RuntimeState.ReadProfile(GoalWorkspace.HistoryFile+".next");
        string checkpoint=RuntimeState.ReadProfile(GoalWorkspace.HistoryFile);
        string prefix="Run\t"+QueueFingerprint()+"\t";
        var lines=(!checkpoint.StartsWith(prefix,StringComparison.Ordinal) && transition.StartsWith(prefix,StringComparison.Ordinal)
            ?transition:checkpoint).Split('\n');
        if(lines.Length>0) {
            var run=lines[0].TrimEnd('\r').Split('\t');
            if(run.Length>=5 && run[0]=="Run" && run[1]==QueueFingerprint()) {
                queueMadeProgress=run[2]=="1";
                if(long.TryParse(run[3],out long elapsed) && elapsed>=0 && elapsed<=3650L*86400000)totalFinishedQueueMs=elapsed;
                if(run[4].Length<=240)lastQueueFinish=run[4];
                if(run.Length>=8) {
                    if(int.TryParse(run[5],out int pass) && pass>=0)queuePass=pass;
                    skippedPass.UnionWith(run[6].Split(',').Where(id=>queue.Any(e=>e.Id==id)));
                    chainVisited.UnionWith(run[7].Split(',').Where(GoalWorkspace.IsId));
                }
            }
        }
        foreach(string row in lines.Skip(1).Take(300)) {
            var f=row.TrimEnd('\r').Split('\t');
            if(f.Length!=5 || !GoalWorkspace.IsId(f[0]) || !queue.Any(e=>e.Id==f[0]))continue;
            if(long.TryParse(f[1],out long elapsed) && elapsed>=0 && elapsed<=3650L*86400000)queuedMs[f[0]]=elapsed;
            if(long.TryParse(f[3],out long count) && count>=0 && count<=int.MaxValue)actionProgress[f[0]]=count;
            if(f[4].Length>0)queueOutcomes[f[0]]=f[4];
        }
    }

    static string QueueFingerprint(string text)
    {
        if(text==null)return "";
        byte[] source=System.Text.Encoding.UTF8.GetBytes(text.Trim());
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
    }

    string QueueFingerprint()=>QueueFingerprint(queueText);

    void SaveQueueCheckpoint()
    {
        try {
            var rows=queue.Where(e=>queuedMs.ContainsKey(e.Id) ||
                actionProgress.ContainsKey(e.Id) || queueOutcomes.ContainsKey(e.Id)).Select(e=>FormattableString.Invariant(
                    $"{e.Id}\t{QueueElapsed(e.Id)}\t-1\t{actionProgress.GetValueOrDefault(e.Id)}\t{queueOutcomes.GetValueOrDefault(e.Id,"").Replace('\t',' ').Replace('\r',' ').Replace('\n',' ')}"));
            string run=FormattableString.Invariant($"Run\t{QueueFingerprint()}\t{(queueMadeProgress?1:0)}\t{totalFinishedQueueMs}\t{lastQueueFinish}\t{queuePass}\t{string.Join(",",skippedPass)}\t{string.Join(",",chainVisited)}");
            RuntimeState.WriteProfile(GoalWorkspace.HistoryFile,run+"\n"+string.Join("\n",rows));
        } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }

    void ResetQueueRun()
    {
        queuedMs.Clear();actionProgress.Clear();observedCounters.Clear();
        queueOutcomes.Clear();skippedPass.Clear();chainVisited.Clear();nextQueueCheckpoint=0;
        queueMadeProgress=false;queuePass=0;watchedQueueGoal=null;lastQueueTick=0;totalFinishedQueueMs=0;lastQueueFinish="";activePreviewRequest="";
    }

    IEnumerable<GoalWorkspace.Entry> PendingQueue()
    {
        var entries=queue.AsEnumerable();
        if(queue.Any(e=>e.Id==queueSettings.Start))
            entries=entries.SkipWhile(e=>e.Id!=queueSettings.Start);
        return entries.Where(e=>e.Id!=queueSettings.Fallback && !completedQueue.Contains(e.Id) && !skippedPass.Contains(e.Id));
    }

    bool CheckQueueRule(Game game,BankEntity bank,string kind,string target,int amount,long elapsed)
    {
        return GoalWorkspace.RuleMet(kind,target,amount,elapsed,
            id=>QueuePlans.FindItem(game,id) is { } item?bank.Inventory.GetQuantity(item):null,
            id=>game.LeveledEntities.FirstOrDefault(e=>WorkspacePlanner.Matches(id,e.Id,e.LocalId))?.Experience.Level);
    }

    bool ShouldSkip(Game game,BankEntity bank,GoalWorkspace.Entry entry) => entry.SkipIfFalse && entry.Condition.Length>0 &&
        !CheckQueueRule(game,bank,entry.Condition,entry.ConditionTarget,entry.ConditionAmount,0);

    bool QueueStopReached(Game game,BankEntity bank) => lastQueueFinish.Length>0 || queue.Count>0 &&
        CheckQueueRule(game,bank,queueSettings.Stop,queueSettings.StopTarget,queueSettings.StopAmount,totalFinishedQueueMs+queuedMs.Values.Sum());

    string QueueStopMessage() => lastQueueFinish.Length>0?lastQueueFinish:
        "Queue stop reached: "+QueueRuleLabel(queueSettings.Stop,queueSettings.StopTarget,queueSettings.StopAmount);

    string QueueRuleLabel(string kind,string target,int amount)
        =>kind=="Minutes"?amount+" active minutes":kind+" "+target+" "+amount;

    long QueueElapsed(string id)=>queuedMs.GetValueOrDefault(id);

    bool StartPlannedGoal(Game game)
    {
        var selected=choices[0];
        using var supplies=InventoryReservations.Use(selected.ReservationOwner);
        return runner.StartNext(choices,true);
    }

    void CreditGathering(GoalWorkspace.Entry entry,long quantity)
    {
        if(entry.Kind!="Gather more" || quantity<=0 || isQueueReview || RuntimeState.Options.DryRun) return;
        actionProgress[entry.Id]=Math.Min(entry.Quantity,actionProgress.GetValueOrDefault(entry.Id)+quantity);
        if(entry.Id!=queueSettings.Fallback) queueMadeProgress=true;
    }

    void ObserveQueueWork(GoalRunner.Goal goal)
    {
        if(goal?.QueueId==null) {watchedQueueGoal=null;return;}
        double progress=goal.Observe?.Invoke()??-goal.Remaining();
        if(ReferenceEquals(goal,watchedQueueGoal) && progress>watchedQueueProgress &&
            goal.QueueId!=queueSettings.Fallback)queueMadeProgress=true;
        watchedQueueGoal=goal;
        watchedQueueProgress=progress;
    }

    void TickQueueTime(Game game,BankEntity bank,long now)
    {
        var goal=runner.CurrentGoal;
        long elapsed=lastQueueTick==0?0:Math.Clamp(now-lastQueueTick,0,5000);
        lastQueueTick=now;
        if(goal?.QueueId==null)return;
        var entry=queue.FirstOrDefault(e=>e.Id==goal.QueueId);
        if(entry==null)return;
        long savedCount=actionProgress.GetValueOrDefault(entry.Id);
        ObserveQueueWork(goal);
        if(entry.Kind=="Action count")QueuedActionCount(game,entry.Id,entry.Target);
        queuedMs[entry.Id]=checked(QueueElapsed(entry.Id)+elapsed);
        if(savedCount!=actionProgress.GetValueOrDefault(entry.Id) || now>=nextQueueCheckpoint) {
            SaveQueueCheckpoint();nextQueueCheckpoint=now+10000;
        }
        if(QueueStopReached(game,bank)) {
            lastQueueFinish=QueueStopMessage();
            runner.Stop(lastQueueFinish);SaveQueueCheckpoint();return;
        }
        if(CheckQueueRule(game,bank,entry.Stop,entry.StopTarget,entry.StopAmount,QueueElapsed(entry.Id))) {
            var reason="Stopped at "+QueueRuleLabel(entry.Stop,entry.StopTarget,entry.StopAmount);
            runner.Stop(reason);
            CompleteQueueGoal(entry,reason);
        }
    }

    string EndQueuePass(bool commit)
    {
        if(lastQueueFinish.Length>0)return lastQueueFinish;
        if(queueSettings.Repeat) {
            if(!queueMadeProgress)return "Queue stopped because a full pass made no progress.";
            if(RuntimeState.Options.DryRun)return "A new queue pass would start.";
            return PlannedTransaction.Propose("Start another queue pass",()=>{
                string[] remaining=completedQueue.Where(id=>!queue.Any(e=>e.Id==id)).ToArray();
                try { RuntimeState.WriteProfile(GoalWorkspace.ProgressFile,string.Join("\n",remaining)); }
                catch(IOException){return null;} catch(UnauthorizedAccessException){return null;}
                completedQueue=new(remaining,StringComparer.Ordinal);
                queueProgress=string.Join("\n",remaining);
                actionProgress.Clear();observedCounters.Clear();skippedPass.Clear();queueOutcomes.Clear();
                // Stop limits on individual goals apply separately to each pass.
                totalFinishedQueueMs+=queuedMs.Values.Sum();queuedMs.Clear();
                if(queuePass<int.MaxValue)queuePass++;
                queueMadeProgress=false;
                SaveQueueCheckpoint();
                return "Started another queue pass.";
            },commit);
        }
        string name=GoalWorkspace.NamedFile(queueSettings.Next);
        if(name==null)return null;
        if(chainVisited.Contains(queueSettings.Next))return "Queue chain stopped because it returned to a previously visited queue.";
        var saved=RuntimeState.ReadProfile(name);
        int newline=saved.IndexOf('\n');
        if(newline<0)return "The next saved queue could not be found.";
        string template=saved[(newline+1)..];
        var settings=GoalWorkspace.ReadSettings(template);
        var entries=GoalWorkspace.CopyQueue(GoalWorkspace.Parse(template),settings);
        if(entries.Count==0)return "The next saved queue is empty.";
        if(RuntimeState.Options.DryRun)return "Would load the next saved queue: "+saved[..newline].Trim();
        return PlannedTransaction.Propose("Load the next saved queue",()=>{
            settings.Origin=queueSettings.Next;
            settings.Run=queueSettings.Run.Length>0?queueSettings.Run:Guid.NewGuid().ToString("N");
            string document=GoalWorkspace.Serialize(entries,GoalWorkspace.QueueOnly(template),settings);
            try {
                // Stage the successor's journal first. Its fingerprint keeps it separate from the current queue.
                string transition=$"Run\t{QueueFingerprint(document)}\t0\t0\t\t0\t\t{string.Join(",",chainVisited.Append(settings.Origin))}";
                RuntimeState.WriteProfile(GoalWorkspace.HistoryFile+".next",transition);
                RuntimeState.WriteProfile(GoalWorkspace.QueueFile,document);
            }
            catch(IOException){SaveQueueCheckpoint();return null;} catch(UnauthorizedAccessException){SaveQueueCheckpoint();return null;}
            chainVisited.Add(settings.Origin);
            return "Loaded next queue: "+saved[..newline].Trim();
        },commit);
    }

    void PublishQueuePreview(Game game,BankEntity bank)
    {
        string request=RuntimeState.ReadProfile(GoalWorkspace.PreviewRequest);
        if(request==activePreviewRequest || request.Length>96000)return;
        activePreviewRequest=request;
        int split=request.IndexOf('\n');
        if(split<0 || !GoalWorkspace.IsId(request[..split]))return;
        string draft=request[(split+1)..];
        string summary;
        try {
            // Preview planning must neither execute nor nominate a transaction in the live plan.
            using var transaction=new PlannedTransaction();
            summary=QueuePlans.Preview(game,bank,draft,completedQueue);
        } catch(OverflowException) { summary="These quantities are too large to model."; }
        try { RuntimeState.WriteProfile(GoalWorkspace.PreviewResult,request[..split]+"\n"+summary); }
        catch(IOException) { } catch(UnauthorizedAccessException) { }
    }
}
