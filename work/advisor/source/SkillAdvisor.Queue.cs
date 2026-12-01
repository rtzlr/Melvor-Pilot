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
    readonly Dictionary<string,long> acquisitionBaselines=new();
    readonly Dictionary<string,string> queueOutcomes=new();
    readonly Dictionary<string,long> actionProgress=new();
    readonly Dictionary<string,long> observedCounters=new();
    long nextQueueCheckpoint;
    readonly HashSet<string> skippedPass=new();
    readonly HashSet<string> chainVisited=new();
    long lastQueueTick,totalFinishedQueueMs;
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
        long value=counter.Value(key);
        if(!observedCounters.TryGetValue(entryId,out long previous))previous=value;
        observedCounters[entryId]=value;
        return actionProgress[entryId]=actionProgress.GetValueOrDefault(entryId)+Math.Max(0,value-previous);
    }

    void LoadQueueCheckpoint()
    {
        var lines=RuntimeState.ReadProfile(GoalWorkspace.HistoryFile).Split('\n');
        if(lines.Length>0) {
            var run=lines[0].TrimEnd('\r').Split('\t');
            if(run.Length==5 && run[0]=="Run" && run[1]==QueueFingerprint()) {
                queueMadeProgress=run[2]=="1";
                if(long.TryParse(run[3],out long elapsed) && elapsed>=0 && elapsed<=3650L*86400000)totalFinishedQueueMs=elapsed;
                if(run[4].Length<=240)lastQueueFinish=run[4];
            }
        }
        foreach(string row in lines.Take(301)) {
            var f=row.TrimEnd('\r').Split('\t');
            if(f.Length!=5 || !GoalWorkspace.IsId(f[0]) || !queue.Any(e=>e.Id==f[0]))continue;
            if(long.TryParse(f[1],out long elapsed) && elapsed>=0 && elapsed<=3650L*86400000)queuedMs[f[0]]=elapsed;
            if(long.TryParse(f[2],out long baseline) && baseline>=0)acquisitionBaselines[f[0]]=baseline;
            if(long.TryParse(f[3],out long count) && count>=0 && count<=int.MaxValue)actionProgress[f[0]]=count;
            if(f[4].Length>0)queueOutcomes[f[0]]=f[4];
        }
    }

    string QueueFingerprint()
    {
        if(queueText==null)return "";
        byte[] source=System.Text.Encoding.UTF8.GetBytes(queueText.Trim());
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(source));
    }

    void SaveQueueCheckpoint()
    {
        try {
            var rows=queue.Where(e=>queuedMs.ContainsKey(e.Id) || acquisitionBaselines.ContainsKey(e.Id) ||
                actionProgress.ContainsKey(e.Id) || queueOutcomes.ContainsKey(e.Id)).Select(e=>FormattableString.Invariant(
                    $"{e.Id}\t{QueueElapsed(e.Id)}\t{acquisitionBaselines.GetValueOrDefault(e.Id,-1)}\t{actionProgress.GetValueOrDefault(e.Id)}\t{queueOutcomes.GetValueOrDefault(e.Id,"").Replace('\t',' ').Replace('\r',' ').Replace('\n',' ')}"));
            string run=FormattableString.Invariant($"Run\t{QueueFingerprint()}\t{(queueMadeProgress?1:0)}\t{totalFinishedQueueMs}\t{lastQueueFinish}");
            RuntimeState.WriteProfile(GoalWorkspace.HistoryFile,run+"\n"+string.Join("\n",rows));
        } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }

    void ResetQueueRun()
    {
        queuedMs.Clear();acquisitionBaselines.Clear();actionProgress.Clear();observedCounters.Clear();
        queueOutcomes.Clear();skippedPass.Clear();chainVisited.Clear();nextQueueCheckpoint=0;
        queueMadeProgress=false;watchedQueueGoal=null;lastQueueTick=0;totalFinishedQueueMs=0;lastQueueFinish="";activePreviewRequest="";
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
        if(kind.Length==0 || amount<1 && kind!="Stock remaining")return false;
        if(kind=="Minutes") return elapsed>=amount*60000L;
        if(kind=="Skill level") {
            var skill=game.LeveledEntities.FirstOrDefault(e=>WorkspacePlanner.Matches(target,e.Id,e.LocalId));
            return skill!=null && skill.Experience.Level>=amount;
        }
        var item=QueuePlans.FindItem(game,target);
        if(item==null)return false;
        long quantity=bank.Inventory.GetQuantity(item);
        return kind=="Bank stock"?quantity>=amount:kind=="Stock remaining" && quantity<=amount;
    }

    string QueueRuleLabel(string kind,string target,int amount)
        =>kind=="Minutes"?amount+" active minutes":kind+" "+target+" "+amount;

    long QueueElapsed(string id)=>queuedMs.GetValueOrDefault(id);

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
        ObserveQueueWork(goal);
        long elapsed=lastQueueTick==0?0:Math.Clamp(now-lastQueueTick,0,5000);
        lastQueueTick=now;
        if(goal?.QueueId==null)return;
        var entry=queue.FirstOrDefault(e=>e.Id==goal.QueueId);
        if(entry==null)return;
        if(entry.Kind=="Action count")QueuedActionCount(game,entry.Id,entry.Target);
        if(now>=nextQueueCheckpoint) { SaveQueueCheckpoint();nextQueueCheckpoint=now+10000; }
        queuedMs[entry.Id]=checked(QueueElapsed(entry.Id)+elapsed);
        if(CheckQueueRule(game,bank,queueSettings.Stop,queueSettings.StopTarget,queueSettings.StopAmount,totalFinishedQueueMs+queuedMs.Values.Sum())) {
            lastQueueFinish="Queue stop reached: "+QueueRuleLabel(queueSettings.Stop,queueSettings.StopTarget,queueSettings.StopAmount);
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
                acquisitionBaselines.Clear();actionProgress.Clear();observedCounters.Clear();skippedPass.Clear();queueOutcomes.Clear();
                // Stop limits on individual goals apply separately to each pass.
                totalFinishedQueueMs+=queuedMs.Values.Sum();queuedMs.Clear();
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
            try { RuntimeState.WriteProfile(GoalWorkspace.QueueFile,GoalWorkspace.Serialize(entries,GoalWorkspace.QueueOnly(template),settings)); }
            catch(IOException){return null;} catch(UnauthorizedAccessException){return null;}
            chainVisited.Add(queueSettings.Next);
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
            summary=QueuePlans.Preview(game,bank,GoalWorkspace.Parse(draft).Where(e=>!completedQueue.Contains(e.Id)));
        } catch(OverflowException) { summary="These quantities are too large to model."; }
        try { RuntimeState.WriteProfile(GoalWorkspace.PreviewResult,request[..split]+"\n"+summary); }
        catch(IOException) { } catch(UnauthorizedAccessException) { }
    }
}
