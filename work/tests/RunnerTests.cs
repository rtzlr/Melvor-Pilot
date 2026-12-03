using System;
using System.Collections.Generic;
using System.Reflection;

// Test adapters let the real runner and counter run without loading a game or save.
internal sealed class ActionStep
{
    internal readonly string Name;
    internal readonly Func<bool> CanStart, IsRunning, CanContinue;
    internal readonly Action Start, Stop;
    internal Action Release { get; init; }
    internal bool Instant { get; init; }
    internal Func<bool> StoppedAndRestarted { get; init; }
    internal Func<long> StopVersion { get; init; }
    internal Func<string,Action<long>,Action> WatchDrops { get; init; }
    internal string StableId { get; init; }
    internal string SupplyKey => "supply:"+(StableId??SourceId??Name);
    internal string SourceId { get; init; }
    internal string SourceSkill { get; init; }
    internal double SecondsPerItem { get; init; }
    internal double DoublingChance { get; init; }
    internal object Outputs { get; init; }
    internal Func<bool> NeedsFood { get; init; }
    internal Func<int> FoodTarget { get; init; }
    internal Func<bool> HasFood { get; init; }

    internal ActionStep(string name, Func<bool> canStart, Action start, Func<bool> running, Action stop, Func<bool> canContinue=null)
    {
        Name=name; CanStart=canStart; Start=start; IsRunning=running; Stop=stop;
        CanContinue=canContinue??(()=>true);
    }
}

internal static class InventoryReservations
{
    internal static long ForConsumption(string item)=>0;
}

internal static class FoodSkills
{
    internal sealed record RestockPhase(ActionStep Step, Func<bool> Complete, Func<double> Observe)
    {
        internal string Label=>Step.Name;
    }
}

internal static class RunnerTests
{
    static void Check(bool success,string message)
    {
        if(!success)throw new InvalidOperationException(message);
    }

    sealed class Recipe
    {
        internal int Starts, Remaining=100;
        internal long Fish=7;
        internal bool Running;
        internal long Stops;
        public event EventHandler<EventArgs> RecipeCreated, Stopped;
        internal void Complete() { Remaining--; Fish--; RecipeCreated?.Invoke(this,EventArgs.Empty); }
        internal void Stop() { Stops++; Running=false; Stopped?.Invoke(this,EventArgs.Empty); }
        internal ActionStep Step()=>new("Cook",()=>true,()=>{Starts++;Running=true;},()=>Running,Stop) {StopVersion=()=>Stops};
        internal GoalRunner.Goal Goal(ActionStep step)=>new("Cook",()=>Remaining==0,()=>Remaining,
            new Dictionary<string,long>{{"fish",1}},_=>Fish,_=>false,_=>null,step,()=>!Running);
    }

    internal static void CookingUsesExistingFish()
    {
        var recipe=new Recipe();
        bool fetched=false;
        var supply=new ActionStep("Fish",()=>true,()=>fetched=true,()=>fetched,()=>{});
        var runner=new GoalRunner();
        runner.Start(recipe.Goal(recipe.Step()) with {
            LimitBatch=runs=>GoalRunner.LimitDepletingBatch(runs,recipe.Fish,recipe.Fish,0,1),
            PlanSupply=runs=>(supply,"fish",runs)
        });
        Check(recipe.Running && !fetched,"Cooking must use seven stocked fish before fishing.");
        Check(GoalRunner.LimitDepletingBatch(20,0,0,0,1)==0,"No recipe can run with no fish.");
        Check(GoalRunner.LimitDepletingBatch(20,21,21,0,1)==20,"A batch can use the configured maximum.");
        Check(GoalRunner.LimitDepletingBatch(20,7,7,2,2)==3,"Multi-input recipes can reach the depletion threshold.");
        Check(GoalRunner.LimitDepletingBatch(20,2,7,0,2)==1,"Reserved supplies are unavailable to the batch.");
    }

    internal static void ManualStopIsRespected()
    {
        var recipe=new Recipe();
        var runner=new GoalRunner {MaxBatchRuns=1};
        runner.Start(recipe.Goal(recipe.Step()));
        recipe.Complete();
        recipe.Stop();
        runner.Tick();
        Check(runner.InterruptedByPlayer && recipe.Starts==1 && !recipe.Running,"Pilot must yield to a manual stop.");
    }

    internal static void DelayedStartIsCancelled()
    {
        var recipe=new Recipe();
        var runner=new GoalRunner {MaxBatchRuns=1};
        var delayed=new ActionStep("Delayed",()=>true,()=>{},()=>recipe.Running,recipe.Stop);
        runner.Start(recipe.Goal(delayed));
        typeof(GoalRunner).GetField("phaseStarted",BindingFlags.Instance|BindingFlags.NonPublic)
            .SetValue(runner,Environment.TickCount64-9000);
        runner.Tick();
        Check(runner.Stopping,"Keep ownership after a start timeout while cancellation is pending.");
        recipe.Running=true;
        runner.PollStop();
        Check(!recipe.Running && !runner.Stopping,"Cancel a late game start.");
    }

    internal static void InstantShopSupplyReachesTarget()
    {
        int sand=0,purchases=0;
        var buy=new ActionStep("Buy sand",()=>true,()=>{sand+=8;purchases++;},()=>false,()=>{}) {Instant=true};
        var runner=new GoalRunner();
        runner.Start(new GoalRunner.Goal("Stack sand",()=>sand>=8,()=>8-sand,new Dictionary<string,long>(),
            _=>sand,_=>false,_=>null,buy,()=>true){Observe=()=>sand});
        runner.Tick();
        Check(runner.Completed && !runner.Stopping && purchases==1,"Immediate purchases must finish without waiting for a running game action.");
    }

    internal static void UntrackedManualRestartIsRespected()
    {
        var recipe=new Recipe();
        var runner=new GoalRunner {MaxBatchRuns=1};
        var step=recipe.Step();
        runner.Start(recipe.Goal(step));
        recipe.Stop();
        step.Start();
        runner.Tick();
        Check(recipe.Running && runner.InterruptedByPlayer,"Even ordinary training must release a manual restart between polls.");
        recipe.Stop();
        runner.Start(recipe.Goal(step));
        recipe.Stop();
        step.Start();
        runner.Stop("Pilot disconnect");
        Check(recipe.Running,"Disconnect must leave the replacement action running before the next Poll.");
    }

    internal static void ItemCreditStopsWithOwnership()
    {
        int credits=0;
        var recipe=new Recipe();
        var step=new ActionStep("Fish",()=>true,()=>recipe.Running=true,()=>recipe.Running,recipe.Stop) {
            StopVersion=()=>recipe.Stops,
            WatchDrops=(_,credit)=>{
                long version=recipe.Stops;
                void Finish(object sender,EventArgs args) { if(version==recipe.Stops) credit(2); }
                recipe.RecipeCreated+=Finish;
                return ()=>recipe.RecipeCreated-=Finish;
            }
        };
        var runner=new GoalRunner {MaxBatchRuns=1};
        runner.Start(recipe.Goal(step) with {CreditItem="fish",Credit=amount=>credits+=(int)amount});
        recipe.Complete();
        recipe.Stop();
        step.Start();
        recipe.Complete();
        runner.Tick();
        Check(credits==2 && recipe.Running,"A restarted player action must not add owned acquisition credit.");
    }

    internal static void CookThenFishAfterRestart()
    {
        var recipe=new Recipe{Fish=2};
        var runner=new GoalRunner();
        runner.Start(recipe.Goal(recipe.Step()) with {
            LimitBatch=runs=>GoalRunner.LimitDepletingBatch(runs,recipe.Fish,recipe.Fish,0,1)
        });
        Check(recipe.Running,"Use existing fish.");
        recipe.Complete(); recipe.Complete();
        runner.Stop("Saved checkpoint");
        var cookFinished=GoalWorkspace.RuleMet("Stock remaining","fish",0,0,_=>recipe.Fish,_=>null);
        bool fishing=false;
        var fish=new ActionStep("Fish",()=>true,()=>fishing=true,()=>fishing,()=>fishing=false);
        runner=new GoalRunner();
        if(cookFinished) runner.Start(new GoalRunner.Goal("Fish",()=>false,()=>10,new Dictionary<string,long>(),
            _=>0,_=>false,_=>null,fish,()=>true));
        Check(fishing && !recipe.Running,"A reconnected depletion queue must continue on the next step.");
    }

    internal static void ManualCompletionsAreExcluded()
    {
        var recipe=new Recipe();
        var counter=QueueActionCounter.For(recipe);
        counter.Track(recipe.Step(),"first").Start();
        recipe.Complete();
        recipe.Stop();
        recipe.Step().Start();
        recipe.Complete();
        recipe.Stop();
        counter.Track(recipe.Step(),"second").Start();
        recipe.Complete();
        Check(counter.Value("first")==1 && counter.Value("second")==1,"Count only completions owned by the correct queue row.");
        recipe.Stop();
        var runner=new GoalRunner {MaxBatchRuns=1};
        runner.Start(recipe.Goal(counter.Track(recipe.Step(),"third")));
        recipe.Stop();
        recipe.Step().Start();
        runner.Tick();
        Check(recipe.Running && runner.InterruptedByPlayer,"A manual restart between ticks should stay under player control.");
    }
}
