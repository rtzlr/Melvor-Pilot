using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions.Conditions;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.MasteryGuild;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat.Statistics;
using GamesByMalcs.Melvor2.GameMenus.Pages;
using Result=WorkspacePlanner.Result;

internal sealed partial class MasteryPlanner
{
    internal sealed record Route(ActionStep Step,double Seconds,double PerRun,object Recipe,ConditionGroup[] Gates,
        IReadOnlyDictionary<string,long> Costs=null,IReadOnlyDictionary<Item,double> Drops=null,
        Func<bool> NeedsResupply=null,double Preservation=0,double SpecialRate=0,bool Bait=false,double XpPerRun=1);
    static readonly IReadOnlyDictionary<string,long> noCosts=new Dictionary<string,long>();

    readonly Game game;
    readonly BankEntity bank;
    readonly Func<string,bool> available;
    readonly Func<ConditionGroup[],Result> gate;
    readonly Func<string,int,Result> train;
    readonly Func<Item,long,Result> stock;
    readonly Func<long,string,IEnumerable<string>,Result> fund;
    readonly Func<bool> idle;
    readonly Dictionary<string,Route[]> routes=new();
    readonly Lazy<SupplyChain.Book> supply;
    readonly Lazy<SupplyChain.Book> projected;
    internal MasteryPlanner(Game game,BankEntity bank,Func<string,bool> available,
        Func<ConditionGroup[],Result> gate,Func<string,int,Result> train,Func<Item,long,Result> stock,
        Func<long,string,IEnumerable<string>,Result> fund)
    {
        this.game=game; this.bank=bank; this.available=available; this.gate=gate;
        this.train=train; this.stock=stock; this.fund=fund;
        idle=()=>!game.ActionManager.ActiveActions.Any();
        supply=new(()=>SupplyChain.Open(game,available));
        projected=new(()=>new SupplyChain.Book(game,bank,true,false,routeAvailable:available));
    }

    internal Result Plan(string focus, int points=0, bool rank=false,string preferredTask=null)
    {
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        var pending=new List<(Result Work,PlannedTransaction Draft,double Seconds,string Id,bool Random)>();
        var blockers=new List<string>();
        Result blocked=null;
        int guilds=0, incomplete=0;
        foreach(var owner in game.LeveledEntities.OfType<GameEntity>()
            .Where(s=>SkillAdvisor.SkillNames.Contains(s.LocalId) && (focus=="All skills" || WorkspacePlanner.Matches(focus,s.Id,s.LocalId)))) {
            var guild=owner.Components.Values.OfType<MasteryGuildComponent>().FirstOrDefault();
            if(guild==null) continue;
            guilds++;
            int target=points;
            if(rank) {
                var next=guild.GetRankForPoints(0);
                for(int i=1;i<points && next!=null;i++) next=guild.GetNextRank(next);
                if(next==null) return new("Guild rank is outside the game's rank range.");
                target=guild.GetPointsForRank(next);
            }
            if(points>0 && guild.CurrentPoints>=target) return new("Guild target reached.",Complete:true);
            if(points>0 && target>guild.TotalTaskPoints) return new($"Guild has {guild.TotalTaskPoints:N0} total task points.");
            var tasks=guild.ActiveTasks.Values.Where(t=>!t.IsComplete).ToArray();
            incomplete+=tasks.Length;
            if(tasks.Length==0) continue;
            if(pages.TryGetObjectById(owner.Id,out var page) &&
                (page.Requirements?.AreMet==false || page.DisplayRequirements?.AreMet==false)) {
                Offer("unlock:"+owner.Id,1,()=>{
                    var groups=new[]{page.Requirements,page.DisplayRequirements};
                    var unmet=gate(groups);
                    if(groups.Where(g=>g?.AreMet==false).SelectMany(g=>g.Conditions)
                        .Any(c=>c is EnemyStatisticCondition && !c.IsMet && !c.IsOr)) {
                        return new("Unlock "+owner.LocalId+" for its Mastery Guild. "+unmet?.Message,
                            NextStep:"Complete the combat unlock requirement in Melvor.");
                    }
                    return new("Unlock "+owner.LocalId+" for its Mastery Guild. "+unmet?.Message,Skill:owner.LocalId,
                        Seconds:900,NextStep:unmet?.NextStep);
                });
                continue;
            }
            foreach(var task in tasks) {
                // The game activates linked tasks in order.
                if(task.Task.LinkedTask is { } link && guild.ActiveTasks.TryGetValue(link,out var linked) && !linked.IsComplete)
                    continue;
                Offer(task.Task.Id,task.Category.BasePoints,()=>Task(owner,task),
                    task.ConditionGoal is GamesByMalcs.Melvor2.Components.Pets.PetUnlockedCondition);
            }
        }
        void Offer(string id,int reward,Func<Result> plan,bool random=false)
        {
            if(available?.Invoke("mastery-task:"+id)==false)return;
            var draft=new PlannedTransaction();
            Result work;
            using(draft) work=plan();
            if(work==null || work.Complete) return;
            if(draft.HasAction || work.Goal!=null || work.Skill!=null || work.Background) {
                double seconds=work.Seconds;
                if(!double.IsFinite(seconds) && work.Skill!=null) seconds=900;
                // In-progress passive work can run while Pilot handles another mastery task.
                if(work.Background && !draft.HasAction) seconds+=3600;
                double score=seconds/(points>0?Math.Max(1,reward):1);
                pending.Add((work,draft,score,id,random));
            } else {
                blocked??=work;
                if(blockers.Count<3)blockers.Add(work.Message);
            }
        }
        var ranked=pending.OrderBy(c=>RoutePlanner.MasteryRank(c.Random,c.Work.Background,c.Seconds,c.Id==preferredTask))
            .ThenBy(c=>c.Id,StringComparer.Ordinal).Take(3).ToArray();
        if(ranked.Length>0) {
            var best=ranked[0];
            var goal=best.Work.Goal;
            string details=string.Join("\n",ranked.Select(c=>c.Work.Message+(c.Random?" (random drop)":
                double.IsFinite(c.Work.Seconds)?" ("+GoalRunner.Duration(c.Work.Seconds)+")":" (time unknown)"))
                .Concat(blockers.Select(reason=>"Blocked: "+reason)).Take(5));
            if(goal!=null) goal=goal with {Decision=details,MasteryTaskId=best.Id};
            return best.Work with {Goal=goal,MasteryTaskId=best.Id,Details=details,Message=best.Draft.Select(best.Work.Message,false)};
        }
        return guilds==0 ? new("No Mastery Guild was found for "+focus+".",NextStep:"Choose another skill on the dashboard.")
            : incomplete==0 ? new("All "+focus+" Mastery Guild tasks are complete.",Complete:true)
            : blocked??new("Waiting for a Mastery Guild task to become available.",
                NextStep:"Check remaining tasks and their requirements in the Mastery Guild.");
    }

    Result Task(GameEntity owner,ActiveMasteryGuildTask task)
    {
        string skill=owner.LocalId;
        var condition=task.ConditionGoal;
        var native=task.Task.Goal;
        string description=Clean(task.Task.CustomDescription?.Text ??
            condition?.GetTaskDescription(false,false) ?? (native==null?null:FriendlyType(native.GetType().Name)) ?? task.Task.TriggerGoal?.GetType().Name ?? task.Task.LocalId);
        string title=skill+" mastery: "+description;
        Result Show(Result plan)=>plan with {Message=title+" | "+plan.Message,
            Goal=plan.Goal==null?null:plan.Goal with {Name=title+" | "+plan.Goal.Name,
                IsIntermediate=plan.Goal.IsIntermediate || plan.Goal.RetryKey?.StartsWith("mastery:",StringComparison.Ordinal)!=true}};
        if(task.ActiveGoal?.Conditions is { AreMet:false } requirements && gate(new[]{requirements}) is { } prerequisite)
            return Show(prerequisite);
        if(condition is LevelCondition level)
            return Show(Training(level));
        if(condition is ItemOwnedCondition own)
            return Show(stock(own.Item,own.Quantity));
        if(task.Task.TriggerGoal!=null && !task.TriggerGoalMet)
            return Show(PrepareTrigger(owner,task));
        if(Passive(owner,task) is { } passive) return Show(passive);
        if(SpecialCondition(owner,task) is { } special) return Show(special);
        var candidates=Routes(owner);
        Func<double> progress=task.ActiveGoal!=null ? ()=>task.ActiveGoal.CurrentProgress :
            condition is ItemStatisticCondition stat ? ()=>stat.Statistic.GetValue(stat.Item) :
            condition!=null ? ()=>condition.ProgressPercent : ()=>0;
        double target=task.ActiveGoal?.MaxProgress ?? (condition is ItemStatisticCondition itemStat ? itemStat.Value : 1);
        Result fallback=null;
        Result best=null;
        PlannedTransaction bestDraft=null;
        foreach(var candidate in candidates) {
            double gain=Gain(task,candidate);
            if(!(gain>0) || !(candidate.Seconds>0) || !double.IsFinite(candidate.Seconds)) continue;
            var draft=new PlannedTransaction();
            Result plan;
            using(draft) plan=RouteTo(owner,task,candidate,progress,target,gain,description);
            if(plan==null) continue;
            if(plan.Goal!=null || plan.Skill!=null || draft.HasAction || plan.Background) {
                if(best==null || plan.Seconds<best.Seconds) { best=plan;bestDraft=draft; }
            } else fallback??=plan;
        }
        if(best!=null) return Show(best with {Message=bestDraft.Select(best.Message,false)});
        return Show(fallback??new("No eligible route is available for this task.",NextStep:"Check the task requirements in the Mastery Guild."));
    }

    Result Training(LevelCondition level)=>train(level.Component.Entity.Id,level.Level);

    Result RouteTo(GameEntity owner,ActiveMasteryGuildTask task,Route route,Func<double> progress,double target,double gain,string description,Func<bool> phaseComplete=null)
    {
        string key="mastery:"+task.Task.Id+":"+ (route.Step.SourceId??route.Step.Name);
        if(available?.Invoke(key)==false) return null;
        bool Done()=>task.IsComplete || phaseComplete?.Invoke()==true;
        int Runs()=>Done()?0:(int)Math.Clamp(Math.Ceiling((target-progress())/gain),1,int.MaxValue);
        int batch=Math.Max(1,Math.Min(Runs(),RuntimeState.Options.CraftBatch));
        var costs=route.Costs??noCosts;
        var currencies=game.Data.GetDataRegistryOutput<Currency>();
        long Stock(string id)=>currencies.TryGetObjectById(id,out var currency)
            ? RuntimeState.Spendable(bank.Wallet.GetQuantity(currency),currency.LocalId) : Math.Max(0,supply.Value.Stock(id)-InventoryReservations.ForConsumption(id));
        bool Locked(string id)=>RuntimeState.Options.BlocksConsumption(id) ||
            bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
        int totalRuns=Runs();
        double seconds=totalRuns*route.Seconds;
        if(route.Gates.Any(g=>g?.AreMet==false) && gate(route.Gates) is { } missing)
            return missing with {Seconds=seconds+missing.Seconds};
        if(costs.Keys.Any(Locked))
            return new("An ingredient is protected.",NextStep:"Review bank locks and item protections for "+route.Step.Name+".");
        double prepSeconds=0;
        if(costs.Count>0 && !supply.Value.PlanUsableBatch(costs,batch,Stock,out _,out _,out prepSeconds)) {
            if(projected.Value.PlanUsableBatch(costs,batch,Stock,out _,out var gates,out _) && gates.FirstOrDefault() is { } level) {
                var training=Training(level);
                return training with {Seconds=seconds+training.Seconds};
            }
            foreach(var cost in costs.Where(p=>p.Value*batch>Stock(p.Key))) {
                if(currencies.TryGetObjectById(cost.Key,out var currency) && currency.LocalId=="GoldPieces")
                    return fund(cost.Value*batch-Stock(cost.Key),description,costs.Keys) with {Seconds=seconds+300};
                if(game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(cost.Key,out var item)) {
                    var source=stock(item,checked(cost.Value*batch+InventoryReservations.ForConsumption(item.Id)));
                    if(!source.Complete && (source.Goal!=null || source.Skill!=null || source.Background || source.PassiveProduct!=null))
                        return source with {Seconds=seconds+source.Seconds};
                }
            }
            if(costs.Any(p=>p.Value>Stock(p.Key)))
                return new("No route for the ingredients needed by "+route.Step.Name+".",NextStep:"Check the recipe inputs and their unlock requirements.");
            prepSeconds=0;
        }
        if(costs.Count>0 && totalRuns>batch)
        {
            if(supply.Value.PlanUsableBatch(costs,totalRuns,Stock,out _,out _,out double fullPrep)) prepSeconds=fullPrep;
            else if(costs.All(p=>p.Value>0 && p.Value<=long.MaxValue/totalRuns))
            {
                // A stocked first batch is not evidence that the later batches are free.
                var restock=costs.Where(p=>Stock(p.Key)<p.Value*totalRuns)
                    .ToDictionary(p=>p.Key,p=>p.Value);
                if(restock.Count>0 && supply.Value.PlanUsableBatch(restock,batch,_=>0,out _,out _,out double replacement))
                    prepSeconds=RoutePlanner.RepeatedSupplySeconds(prepSeconds,replacement,totalRuns,batch);
                else if(restock.Count>0) prepSeconds=double.PositiveInfinity;
            }
        }
        if(costs.All(p=>p.Value<=Stock(p.Key)) && !route.Step.CanStart())
            return new(route.Step.Name+" is unavailable.",NextStep:"Check the activity's requirements, health, and loadout in Melvor.");
        var goal=new GoalRunner.Goal(route.Step.Name,Done,Runs,costs,Stock,Locked,_=>null,route.Step,idle) {
            PlanSupply=costs.Count==0?null:runs=>supply.Value.PlanUsableBatch(costs,runs,Stock,out var phase)?phase:default,
            RetryKey=key,SecondsPerRun=route.Seconds,ExpectedProgressSeconds=route.Seconds/Math.Min(1,gain),
            Observe=RouteProgress(owner,task,route)??progress,NeedsResupply=route.NeedsResupply,
            FindFood=route.Step.NeedsFood==null || !RuntimeState.Options.Restock?null:()=>FoodSkills.FindRestock(game,bank,route.Step.FoodTarget()),
            TrainingSkill=owner.LocalId,FinishBatch=true,IsIntermediate=phaseComplete!=null,NextAction="Choose the next Mastery Guild task"
        };
        return new("Run "+route.Step.Name,goal,Seconds:seconds+prepSeconds);
    }

    static string Clean(string text)=>System.Text.RegularExpressions.Regex.Replace(text,
        @"\[img[^\]]*\].*?\[/img\]|\[[^\]]*\]","").Trim();

    static string FriendlyType(string name)=>System.Text.RegularExpressions.Regex.Replace(
        name.EndsWith("Goal",StringComparison.Ordinal)?name[..^4]:name,@"(?<=[a-z])(?=[A-Z])"," ");

    static bool Matches(object filter,object value)=>filter==null || Equals(filter,value);
}
