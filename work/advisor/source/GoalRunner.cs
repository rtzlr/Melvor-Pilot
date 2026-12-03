using System;
using System.Collections.Generic;
using System.Linq;

// One user-selected goal. Only actions started by this session can be stopped.
internal sealed class GoalRunner
{
    internal sealed record Goal(string Name, Func<bool> Complete, Func<int> Remaining,
        IReadOnlyDictionary<string,long> Costs, Func<string,long> Stock,
        Func<string,bool> Locked, Func<string,ActionStep> Gather, ActionStep Train,
        Func<bool> Idle)
    {
        internal double SecondsPerRun { get; init; }
        internal double ExpectedProgressSeconds { get; init; }
        internal Func<int,int> LimitBatch { get; init; }
        internal Func<int,(ActionStep Step,string Item,long Target)> PlanSupply { get; init; }
        internal Func<FoodSkills.RestockPhase> FindFood { get; init; }
        internal Func<bool> NeedsResupply { get; init; }
        internal string NextAction { get; init; }
        internal string RetryKey { get; init; }
        internal bool SupplyWork { get; init; }
        internal string CreditItem { get; init; }
        internal Action<long> Credit { get; init; }
        internal string ToolPurchaseId { get; init; }
        internal string FundingPurpose { get; init; }
        internal double FundingSeconds { get; init; }
        internal FundingBatch Batch { get; init; }
        internal Func<long> FundingValue { get; init; }
        internal string TrainingSkill { get; init; }
        internal bool IsIntermediate { get; init; }
        internal bool FinishBatch { get; init; }
        internal int Priority { get; init; }
        internal string QueueId { get; init; }
        internal string ReservationOwner { get; init; }
        internal string MasteryTaskId { get; init; }
        internal string UnlockTarget { get; init; }
        internal double UnlockSeconds { get; init; }
        internal string Decision { get; init; }
        internal Func<double> Observe { get; init; }
    }

    Goal goal;
    ActionStep owned;
    Action releaseDrops;
    string gathering;
    long gatherTarget;
    bool stoppingGather;
    long startingStock;
    long phaseStarted;
    int startingRuns;
    int pendingBatchRuns;
    string requiredItem;
    long requiredAmount;
    FoodSkills.RestockPhase foodPhase;
    bool restocking;
    long nextFoodCheck;
    long lastProgress, foodBlockedSince;
    long foodReserveGrace;
    ActionStep pendingStop;
    long stopDeadline, nextStopAttempt, phaseStopDeadline;
    bool awaitingStart;
    long ownedStopVersion, pendingStopVersion;
    const int TransitionMs=8000;
    internal bool Stopping=>pendingStop!=null;
    internal bool InterruptedByPlayer {get;private set;}
    internal bool StopTimedOut=>Stopping && Environment.TickCount64>=stopDeadline;
    internal string StoppingAction=>pendingStop?.Name;
    internal void RetryStop()
    {
        nextStopAttempt=0;
        PollStop();
    }
    internal void IgnoreClockGap(long elapsed)
    {
        if(elapsed<10000) return;
        if(phaseStarted!=0) phaseStarted+=elapsed;
        if(lastProgress!=0) lastProgress+=elapsed;
        if(phaseStopDeadline!=0) phaseStopDeadline+=elapsed;
        if(foodBlockedSince!=0) foodBlockedSince+=elapsed;
        if(Stopping) { stopDeadline+=elapsed; nextStopAttempt+=elapsed; }
    }
    double lastObserved;
    public string FailedGoal { get; private set; }
    internal string FailedSource { get; private set; }
    public string Activity => owned?.Name ?? (restocking ? Status : "");
    public string Purpose => goal?.Name ?? "";
    internal Goal CurrentGoal=>goal;
    internal ActionStep CurrentAction=>owned;
    internal bool CanReplan => Active && owned!=null && !awaitingStart && !stoppingGather && !restocking;
    internal bool MasteryReviewSafe=>CanReplan && gathering==null && goal.Costs.Count==0;
    internal bool ProductiveBatch=>owned?.IsRunning()==true && owned.CanContinue();
    internal bool FinishingBatch=>Active && (gathering!=null || goal.Costs.Count>0 && owned!=null ||
        goal.FinishBatch || goal.IsIntermediate && goal.Observe!=null);
    internal int Percent
    {
        get
        {
            if (restocking || owned==null) return -1;
            if (gathering!=null && gatherTarget>startingStock)
                return (int)Math.Clamp(100.0*(goal.Stock(gathering)-startingStock)/(gatherTarget-startingStock),0,100);
            if (goal.SecondsPerRun<=0 || startingRuns<=0) return -1;
            return (int)Math.Clamp(100.0*(startingRuns-goal.Remaining())/startingRuns,0,100);
        }
    }
    static string DisplayItem(string id)
    {
        var name=id.Split(':').Last();
        return System.Text.RegularExpressions.Regex.Replace(name,"(?<=[a-z0-9])(?=[A-Z])"," ");
    }
    public string Progress
    {
        get
        {
            if (restocking) return foodPhase?.Label ?? Status;
            if (owned==null) return "";
            if (gathering!=null) return $"{goal.Stock(gathering):N0} / {gatherTarget:N0} {DisplayItem(gathering)} in bank";
            if (goal.SecondsPerRun<=0) return "Watching the goal condition";
            int remaining=Math.Max(0,goal.Remaining());
            return $"About {remaining:N0} actions remaining (started with {startingRuns:N0})";
        }
    }
    public string Next
    {
        get
        {
            if (restocking) return "Resume " + goal.Name + " after restocking food";
            if (goal==null || owned==null) return "";
            if (gathering==null) return goal.NextAction ?? "Select the next goal after " + goal.Name;
            if (gathering!=requiredItem) return $"Prepare {requiredAmount:N0} {DisplayItem(requiredItem)} for {goal.Train.Name}";
            int runs=Math.Clamp(goal.Remaining(),0,MaxBatchRuns);
            foreach(var cost in goal.Costs)
            {
                if(cost.Key==gathering) continue;
                long needed=checked(cost.Value*runs);
                if(goal.Stock(cost.Key)<needed) return $"Prepare {needed:N0} {DisplayItem(cost.Key)} for {goal.Train.Name}";
            }
            return goal.Train.Name + " for " + goal.Name;
        }
    }
    internal static string Duration(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds<0 || seconds>TimeSpan.FromDays(3650).TotalSeconds) return "Unavailable";
        var t=TimeSpan.FromSeconds(Math.Ceiling(seconds));
        if(t.TotalHours>=24) return $"{(int)t.TotalDays}d {t.Hours}h";
        if(t.TotalHours>=1) return $"{(int)t.TotalHours}h {t.Minutes}m";
        if(t.TotalMinutes>=1) return $"{(int)t.TotalMinutes}m {t.Seconds}s";
        return $"{t.Seconds}s";
    }
    public string ETA
    {
        get
        {
            if (restocking) return "";
            if (goal==null || owned==null) return "";
            if (gathering==null)
                return goal.SecondsPerRun>0 && double.IsFinite(goal.SecondsPerRun)
                    ? Duration(Math.Max(0,goal.Remaining())*goal.SecondsPerRun)+" to goal (estimated)" : "Unknown for this goal";
            long current=goal.Stock(gathering);
            long left=Math.Max(0,gatherTarget-current);
            if(left==0) return "Supply target reached";
            long gained=current-startingStock;
            double elapsed=(Environment.TickCount64-phaseStarted)/1000.0;
            if(gained<=0 || elapsed<2) return "Measuring supply rate";
            return Duration(left*elapsed/gained)+" for this supply step (observed)";
        }
    }
    public bool Completed { get; private set; }
    public bool Active => goal != null;
    internal bool Restocking => restocking;
    internal int MaxBatchRuns { get; set; } = 20;
    public string Status { get; private set; } = "Ready.";

    public bool StartNext(IReadOnlyList<Goal> ranked, bool idle)
    {
        if (Active) return true;
        if (!idle) { Stop("Auto paused: the character is busy."); return false; }
        if (ranked.Count == 0) { Stop("Auto paused: no reachable recipe unlock."); return false; }
        Start(ranked[0]);
        return Active || Completed;
    }

    public void Start(Goal selected)
    {
        if (Active || Stopping) return;
        Completed=false;
        InterruptedByPlayer=false;
        FailedGoal=FailedSource=null;
        if (!selected.Idle()) { Status = "Stop your current game action before starting a goal."; return; }
        goal = selected;
        Status = "Starting " + selected.Name;
        Tick();
    }

    public void Forget()
    {
        ClearGoal();
        pendingStop=null;
    }
    void ClearGoal()
    {
        ReleaseDrops();
        owned?.Release?.Invoke();
        goal = null; owned = null; gathering = null; stoppingGather = false;
        foodPhase = null; restocking = false; nextFoodCheck = 0;
        foodBlockedSince=0;
        foodReserveGrace=0;
        awaitingStart=false;
        phaseStopDeadline=0;
        pendingBatchRuns=0;
    }
    void ReleaseDrops()
    {
        releaseDrops?.Invoke();
        releaseDrops=null;
    }

    public void Stop(string reason)
    {
        var action = owned;
        bool mayStart=awaitingStart;
        bool belongsToPilot=action!=null && !OwnershipChanged(action,ownedStopVersion);
        pendingStopVersion=ownedStopVersion;
        ClearGoal();
        Completed=false;
        Status = reason;
        if (!belongsToPilot || (!mayStart && !action.IsRunning())) return;
        pendingStop=action;
        long now=Environment.TickCount64;
        stopDeadline=now+TransitionMs;
        nextStopAttempt=now;
        if(action.IsRunning()) {
            nextStopAttempt=now+1000;
            action.Stop();
            if(!action.IsRunning() && !mayStart) pendingStop=null;
        } else nextStopAttempt=stopDeadline; // Allow an already-requested start to cancel cleanly.
    }

    internal void PollStop()
    {
        if(pendingStop==null) return;
        if(OwnershipChanged(pendingStop,pendingStopVersion)) { pendingStop=null; return; }
        long now=Environment.TickCount64;
        if(!pendingStop.IsRunning()) {
            if(now>=nextStopAttempt) pendingStop=null;
            return;
        }
        if(now>=nextStopAttempt || nextStopAttempt==stopDeadline) {
            nextStopAttempt=now+(StopTimedOut ? 10000 : 1000);
            pendingStop.Stop();
            if(!pendingStop.IsRunning()) pendingStop=null;
        }
    }

    static bool OwnershipChanged(ActionStep step,long version) =>
        step.StoppedAndRestarted?.Invoke()==true ||
        (step.IsRunning() && step.StopVersion is { } stopVersion && stopVersion()!=version);

    internal bool YieldIfOwnershipChanged()
    {
        if(owned==null || !OwnershipChanged(owned,ownedStopVersion)) return false;
        YieldToPlayer();
        return true;
    }

    void YieldToPlayer()
    {
        InterruptedByPlayer=true;
        Stop("The game action stopped or changed. Use Resume bot to continue.");
    }

    void Block(string reason)
    {
        FailedGoal=goal?.RetryKey ?? goal?.Name;
        if(gathering!=null || goal?.SupplyWork==true) FailedSource??=owned?.SupplyKey;
        Stop(reason);
    }

    internal static int LimitDepletingBatch(int runs,long usable,long total,long threshold,long cost)
    {
        if(total<=threshold || usable<cost) return 0;
        return (int)Math.Min(runs,Math.Min(usable/cost,1+(total-threshold-1)/cost));
    }

    public void Tick()
    {
        if (goal == null || YieldIfOwnershipChanged()) return;
        if(awaitingStart)
        {
            if(owned.IsRunning()) awaitingStart=false;
            else {
                if(Environment.TickCount64-phaseStarted>=TransitionMs) {
                    Block("Timed out starting "+owned.Name+".");
                }
                return;
            }
        }
        if (goal.Complete()) { Stop("Goal reached: " + goal.Name); Completed=true; return; }
        if (goal.Costs.Keys.Any(goal.Locked)) { Block("A required bank stack is locked."); return; }
        if (goal.FindFood != null && (restocking ||
            (Environment.TickCount64>=foodReserveGrace && goal.Train.NeedsFood?.Invoke() == true)) && RestockFood()) return;
        if(owned!=null && gathering!=null && goal.Stock(gathering)>=gatherTarget) {
            if(owned.IsRunning()) {
                stoppingGather=true;
                StopPhase();
                return;
            }
            owned=null;
            gathering=null;
            stoppingGather=false;
            phaseStopDeadline=0;
        }
        if(owned!=null && owned.IsRunning() && !restocking && gathering==null &&
            goal.Costs.Any(cost=>InventoryReservations.ForConsumption(cost.Key)>0 && goal.Stock(cost.Key)<cost.Value)) {
            stoppingGather=true;
            StopPhase();
            return;
        }
        if (owned != null && owned.IsRunning() && !owned.CanContinue())
        {
            Block("The current activity is no longer safe or available.");
            return;
        }
        if (owned != null)
        {
            if (stoppingGather)
            {
                if (owned.IsRunning()) { StopPhase(); return; }
                owned = null; gathering = null; stoppingGather = false;
                phaseStopDeadline=0;
            }
            else if(!owned.IsRunning() && gathering==null && goal.Costs.Count>0 &&
                goal.Costs.Any(c=>goal.Stock(c.Key)<c.Value))
            {
                owned.Release?.Invoke();
                owned=null;
            }
            else if (!owned.IsRunning())
            {
                if(goal.NeedsResupply?.Invoke()==true) Stop("Replenishing supplies for "+goal.Name+".");
                else YieldToPlayer();
                return;
            }
            else if (gathering==null && goal.Costs.Count>0 && startingRuns-goal.Remaining()>=pendingBatchRuns)
            {
                stoppingGather = true;
                StopPhase();
                return;
            }
            else
            {
                if (gathering!=null || goal.Observe!=null || goal.SecondsPerRun>0)
                {
                    double progress=Observed();
                    long now=Environment.TickCount64;
                    if(progress>lastObserved) { lastObserved=progress; lastProgress=now; }
                    double expected=gathering!=null?Math.Max(owned.SecondsPerItem,goal.SecondsPerRun):Math.Max(goal.SecondsPerRun,goal.ExpectedProgressSeconds);
                    double limit=1000*Math.Clamp(expected*12,120,goal.ExpectedProgressSeconds>0 && gathering==null?3600:600);
                    if(now-lastProgress>limit) Block("No measurable progress on "+owned.Name+".");
                }
                return;
            }
        }
        if (!goal.Idle()) { Block("Another game action is active."); return; }
        int remaining=goal.Remaining();
        int runs=remaining;
        if (runs <= 0) { Stop("No further actions required."); return; }
        if(goal.Costs.Count>0) runs=Math.Min(runs,MaxBatchRuns);
        if(goal.LimitBatch!=null) runs=goal.LimitBatch(runs);
        if(runs<=0) { Block("No usable inputs remain before the stock limit."); return; }
        var step = goal.Train;
        (ActionStep Step,string Item,long Target) planned=default;
        if(goal.PlanSupply!=null)
        {
            while(goal.Costs.Any(cost=>goal.Stock(cost.Key)<checked(cost.Value*runs)))
            {
                planned=goal.PlanSupply(runs);
                if(planned.Step!=null || runs<=1) break;
                runs=Math.Max(1,runs/2);
            }
        }
        foreach (var cost in goal.Costs)
        {
            long required = checked(cost.Value * runs);
            if (goal.Stock(cost.Key) >= required) continue;
            var phase = goal.PlanSupply != null ? planned : (goal.Gather(cost.Key),cost.Key,required);
            step = phase.Item1;
            if (step == null) { Block("No route to " + DisplayItem(cost.Key) + " (missing " + (required-goal.Stock(cost.Key)) + ")."); return; }
            gathering = phase.Item2; gatherTarget = phase.Item3;
            requiredItem=cost.Key; requiredAmount=required;
            startingStock=goal.Stock(gathering);
            break;
        }
        if (!step.CanStart()) {
            if(gathering!=null || goal.SupplyWork) FailedSource=step.SupplyKey;
            Block(step.Name + " is unavailable."); return;
        }
        startingRuns=remaining;
        pendingBatchRuns=runs;
        phaseStarted=Environment.TickCount64;
        lastProgress=phaseStarted;
        lastObserved=Observed();
        owned = step;
        ownedStopVersion=step.StopVersion?.Invoke()??0;
        if(step.Instant) {
            long before=goal.CreditItem==null?0:goal.Stock(goal.CreditItem);
            step.Start();
            if(goal.CreditItem!=null) {
                long gained=goal.Stock(goal.CreditItem)-before;
                if(gained>0) goal.Credit?.Invoke(gained);
            }
            if(Observed()<=lastObserved) { Block(step.Name+" did not add the required item."); return; }
            owned=null;
            if(gathering!=null && goal.Stock(gathering)<gatherTarget) {
                Stop("Rechecking supplies after "+step.Name+".");
                return;
            }
            gathering=null;
            Status=step.Name+" completed. Rechecking supplies.";
            return;
        }
        awaitingStart=true;
        if(goal.CreditItem!=null && goal.Credit!=null) {
            ReleaseDrops();
            releaseDrops=step.WatchDrops?.Invoke(goal.CreditItem,goal.Credit);
        }
        step.Start();
        if(step.IsRunning()) awaitingStart=false;
        Status = (gathering == null ? "Training: " : "Gathering: ") + step.Name + " for " + goal.Name;
    }

    double Observed()=>gathering!=null ? goal.Stock(gathering) : goal.Observe?.Invoke() ?? -goal.Remaining();

    void StopPhase()
    {
        if(phaseStopDeadline==0) {
            ReleaseDrops();
            phaseStopDeadline=Environment.TickCount64+TransitionMs;
            owned.Stop();
        } else if(Environment.TickCount64>=phaseStopDeadline) Block("Timed out stopping "+owned.Name+".");
    }

    bool RestockFood()
    {
        if (!restocking)
        {
            restocking=true;
            if (owned?.IsRunning()==true) StopPhase();
            gathering=null;
            stoppingGather=false;
        }
        if (foodPhase != null)
        {
            if (owned?.IsRunning()==true)
            {
                if (phaseStopDeadline!=0 || foodPhase.Complete() || !owned.CanContinue()) StopPhase();
                else if (foodPhase.Observe!=null)
                {
                    double stock=foodPhase.Observe();
                    long tick=Environment.TickCount64;
                    if(stock>lastObserved) { lastObserved=stock; lastProgress=tick; }
                    if(tick-lastProgress>=180000) Block("Food supply stalled. Deferring this goal.");
                }
                return true;
            }
            owned=null;
            foodPhase=null;
            phaseStopDeadline=0;
        }
        else if (owned?.IsRunning()==true) { StopPhase(); return true; }
        else { owned=null; phaseStopDeadline=0; }
        if (!goal.Idle()) return true;
        if (goal.Train.NeedsFood?.Invoke()!=true)
        {
            restocking=false;
            nextFoodCheck=0;
            foodBlockedSince=0;
            return false;
        }
        long now=Environment.TickCount64;
        if (now<nextFoodCheck) return true;
        nextFoodCheck=now+2000;
        foodPhase=goal.FindFood();
        if (foodPhase==null || !foodPhase.Step.CanStart())
        {
            foodPhase=null;
            if(goal.Train.HasFood?.Invoke()==true)
            {
                foodReserveGrace=now+30000;
                foodBlockedSince=0;
                restocking=false;
                return false;
            }
            Status="Waiting for a reachable food source. Retrying automatically.";
            if(foodBlockedSince==0) foodBlockedSince=now;
            else if(now-foodBlockedSince>=12000) Block("Food route unavailable. Deferring this goal.");
            return true;
        }
        owned=foodPhase.Step;
        ownedStopVersion=owned.StopVersion?.Invoke()??0;
        lastObserved=foodPhase.Observe?.Invoke() ?? 0;
        lastProgress=now;
        phaseStarted=now;
        if(foodBlockedSince==0) foodBlockedSince=now;
        owned.Start();
        if(owned.Instant) {
            if((foodPhase.Observe?.Invoke()??0)<=lastObserved) {
                Block(owned.Name+" did not add supplies.");
                return true;
            }
            owned=null;foodPhase=null;foodBlockedSince=0;
            return true;
        }
        awaitingStart=!owned.IsRunning();
        if(!awaitingStart) foodBlockedSince=0;
        Status="Restocking food for "+goal.Name;
        return true;
    }
}
