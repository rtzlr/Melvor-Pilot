using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class SpecialSkills
{
    internal sealed record Option(ActionStep Step, double Xp, double CycleMs, double XpMultiplier, double MaxTrackingShare=0)
    {
        internal BankSales.Activity Income { get; init; }
        internal int Priority { get; init; }
        internal string RetryKey { get; init; }
        internal Func<bool> Complete { get; init; }
        internal Func<bool> NeedsResupply { get; init; }
        internal Func<double> Observe { get; init; }
        internal Func<int> Runs { get; init; }
        internal object Target { get; init; }
        internal ActiveThievingRecipe Theft { get; init; }
        internal double Success { get; init; }
    }
    static bool Met(params ConditionGroup[] groups) => groups.All(group => group?.AreMet != false);
    static bool Locked(BankEntity bank, Item item) => item != null &&
        (RuntimeState.Options.BlocksConsumption(item.Id) || bank.Inventory.Stacks.Any(s => s.Item == item && s.IsLocked));

    internal static IEnumerable<BankSales.Activity> OtherIncome(Game game,BankEntity bank,Currency currency)
    {
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        foreach(var skill in game.LeveledEntities)
        {
            if(!pages.TryGetObjectById(skill.Id,out var page) || !Met(page.Requirements,page.DisplayRequirements)) continue;
            var options=skill switch {
                AgilityEntity agility when RuntimeState.Options.Agility => Agility(agility,bank,currency),
                HuntingEntity hunting => Hunting(hunting,bank,gold:currency),
                _ => Enumerable.Empty<Option>()
            };
            foreach(var option in options)
                if(option.Income!=null && option.Step.CanStart()) yield return option.Income;
        }
    }

    static double SaleValue(BankEntity bank,Item item,Currency gold)=>
        item?.SellsFor?.Currency==gold && item!=null ? bank.ItemSales.GetItemStats(item).PricePerItem.Value : 0;

    static ActionStep Step(string name, ActionComponent component, Func<bool> available,
        Action begin, Func<bool> matches, Func<bool> canContinue, Func<bool> prepare = null, Func<bool> needsFood = null,
        Func<int> foodTarget = null, Func<bool> hasFood = null,string sourceId=null,IEnumerable<Item> outputs=null)
    {
        bool Running() => component.IsStarted && matches();
        return new(name, available,
            () => { if (!component.IsStarted && available() && (prepare?.Invoke() ?? true)) begin(); },
            Running, () => { if (Running()) component.TryStop(); }, canContinue) {
                NeedsFood=needsFood, FoodTarget=foodTarget, HasFood=hasFood, SourceId=sourceId,
                Outputs=outputs?.Distinct().ToArray()??Array.Empty<Item>()
            };
    }

    public static IEnumerable<SkillCandidate> Goals(Game game,Func<string,bool> available=null)
    {
        if (!game.Entities.TryGetObjectById("MelvorBase:Bank",out var e) || e is not BankEntity bank) yield break;
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        foreach(var skill in game.LeveledEntities)
        {
            if (!pages.TryGetObjectById(skill.Id,out var page) || !Met(page.Requirements,page.DisplayRequirements)) continue;
            var xp=skill.Experience;
            if (xp.IsAtLevelCap && skill is not ThievingEntity) continue;
            IEnumerable<Option> options=skill switch {
                AgilityEntity agility when RuntimeState.Options.Agility => Agility(agility,bank),
                ThievingEntity thieving when RuntimeState.Options.Thieving => Thieving(thieving,bank),
                AstrologyEntity astrology => Astrology(astrology),
                HuntingEntity hunting => Hunting(hunting,bank),
                _ => Array.Empty<Option>()
            };
            var settings=RuntimeState.Options;
            var best=options.Where(o => (!xp.IsAtLevelCap || o.Priority>0) && o.Xp>0 && o.CycleMs>0 &&
                    (o.Theft==null || settings.ThievingPriority!="Specific loot" || settings.ThievingTarget.Length==0 ||
                        MatchingLoot(o,settings.ThievingTarget)>0) &&
                    double.IsFinite(o.Xp/o.CycleMs) && (o.RetryKey==null || available?.Invoke(o.RetryKey)!=false) && o.Step.CanStart())
                .OrderByDescending(o=>o.Theft==null?0:settings.ThievingPriority switch {
                    "GP"=>ThievingGold(o,bank),
                    "XP"=>o.Xp/o.CycleMs,
                    "Specific loot" when settings.ThievingTarget.Length>0=>MatchingLoot(o,settings.ThievingTarget),
                    _=>o.Priority
                }).ThenByDescending(o => o.Xp/o.CycleMs).FirstOrDefault();
            if(best==null) {
                if(skill is HuntingEntity hunter && PrepareHunt(game,bank,hunter,available) is { } supplies)
                    yield return supplies;
                if(skill is AgilityEntity agility && RuntimeState.Options.Agility &&
                    PrepareAgility(game,bank,agility,available) is { } entry)
                    yield return entry;
                continue;
            }
            int level=Math.Min(xp.LevelCap,xp.Level+1);
            string name=skill.Id.Split(':').Last();
            double threshold=xp.Table.GetXpForLevel(level);
            int Remaining()=>best.Runs?.Invoke() ??
                Math.Max(0,(int)Math.Min(int.MaxValue,Math.Ceiling((threshold-xp.Xp)/best.Xp)));
            bool Done()=>best.Complete?.Invoke()==true || (best.Runs==null && xp.Level>=level);
            string label=best.Priority>0 ? "Thieving special: "+best.Step.Name : name+" "+level;
            var goal=new GoalRunner.Goal(label,Done,Remaining,new Dictionary<string,long>(),
                _=>0,_=>false,_=>null,best.Step,()=>!game.ActionManager.ActiveActions.Any()) {
                    RetryKey=best.RetryKey, Observe=best.Observe,
                    NeedsResupply=best.NeedsResupply,
                    FindFood=best.Step.NeedsFood==null || !RuntimeState.Options.Restock ? null : () => FoodSkills.FindRestock(game,bank,best.Step.FoodTarget())
                };
            yield return new SkillCandidate(name,level,best.Step.Name,Remaining()*best.CycleMs/1000,goal) {
                ExactCycles=Math.Max(0,threshold-xp.Xp)/best.Xp, XpMultiplier=best.XpMultiplier,
                MaxTrackingShare=best.MaxTrackingShare };
        }
    }

    static SkillCandidate PrepareHunt(Game game,BankEntity bank,HuntingEntity hunter,Func<string,bool> available)
        => PrepareHuntFor(game,bank,hunter,available,null);

    internal static SkillCandidate PrepareHuntFor(Game game,BankEntity bank,HuntingEntity hunter,Func<string,bool> available,string targetId)
    {
        var xp=hunter.Experience;
        if(xp.IsAtLevelCap) return null;
        int level=xp.Level+1;
        var book=new SupplyChain.Book(game,bank);
        SkillCandidate quickest=null;
        foreach(var (animal,trap) in HuntRequirements(hunter,bank).Where(p=>targetId==null || p.Target.Id==targetId)) {
            SkillCandidate Make(int amount)=>PrepareCost(game,book,new Dictionary<string,long>{{trap.Id,amount}},
                "Hunting",level,"Make "+trap.DisplayName.GetPluralText(amount)+" to hunt "+animal.DisplayName.Text,
                "Hunt "+animal.DisplayName.Text,available);
            var prep=Make(3)??Make(1);
            if(prep!=null && (quickest==null || prep.EstimatedSeconds<quickest.EstimatedSeconds)) quickest=prep;
        }
        return quickest;
    }

    static IEnumerable<(HuntingAnimal Target,Item Trap)> HuntRequirements(HuntingEntity hunter,BankEntity bank)
    {
        foreach(var target in hunter.Action.Animals.Values) {
            var animal=target.Animal;
            if(!Met(animal.Requirements,animal.DisplayRequirements,animal.Location?.Requirements,animal.Location?.DisplayRequirements) ||
                target.TraplessEnabled || animal.EnableTrapless && Met(animal.TraplessRequirements)) continue;
            foreach(var trap in target.CompatibleTraps.Where(t=>!Locked(bank,t) && bank.Inventory.GetQuantity(t)==0))
                yield return (animal,trap);
        }
    }

    internal static LevelCondition HuntSupplyLevel(Game game,BankEntity bank)
    {
        if(!game.Entities.TryGetObjectById("MelvorBase:Hunting",out var entity) || entity is not HuntingEntity hunter ||
            !game.Data.GetDataRegistryOutput<SkillNavigationOption>().TryGetObjectById(hunter.Id,out var page) ||
            !Met(page.Requirements,page.DisplayRequirements)) return null;
        var book=new SupplyChain.Book(game,bank,allowTraining:true);
        return HuntRequirements(hunter,bank).Select(p=>p.Trap).Distinct()
            .Select(trap=>book.PlanBatch(new Dictionary<string,long>{{trap.Id,1}},1,book.Stock,
                out _,out var gates) ? gates.FirstOrDefault(g=>g.Component!=hunter.Experience) : null)
            .Where(level=>level!=null).OrderBy(level=>level.Level-level.Component.Level).FirstOrDefault();
    }

    static SkillCandidate PrepareAgility(Game game,BankEntity bank,AgilityEntity agility,Func<string,bool> available)
    {
        var xp=agility.Experience;
        if(xp.IsAtLevelCap || agility.Action.Health.Current<=0) return null;
        var book=new SupplyChain.Book(game,bank);
        return agility.Action.Courses.Values.Where(c=>Met(c.Course.Requirements,c.Course.DisplayRequirements,
                c.Course.Location?.Requirements,c.Course.Location?.DisplayRequirements) &&
            c.ActivePaths.Values.Any(p=>agility.Action.Health.Max>p.GetMaxDamageOnFail()) && c.Course.EntryCost!=null &&
            c.Course.EntryCost.Currencies.All(q=>RuntimeState.Spendable(bank.Wallet.GetQuantity(q.Currency),q.Currency.LocalId)>=q.Quantity))
            .Select(c=>{
                var cost=c.Course.EntryCost.Items.GroupBy(q=>q.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(q=>(long)q.Quantity));
                return PrepareCost(game,book,cost,"Agility",xp.Level+1,"Prepare entry supplies for "+c.Course.DisplayName.Text,
                    "Run "+c.Course.DisplayName.Text,available);
            }).Where(c=>c!=null).OrderBy(c=>c.EstimatedSeconds).FirstOrDefault();
    }

    static SkillCandidate PrepareCost(Game game,SupplyChain.Book book,IReadOnlyDictionary<string,long> costs,string skill,
        int level,string purpose,string next,Func<string,bool> available)
    {
        if(!book.PlanBatch(costs,1,book.Stock,out var phase,out _,out double seconds) || phase.Step?.CanStart()!=true)
            return null;
        string key="prepare:"+skill+":"+phase.Item+":"+phase.Step.Name;
        if(available?.Invoke(key)==false) return null;
        int Remaining()=>(int)Math.Clamp(phase.Target-book.Stock(phase.Item),0,int.MaxValue);
        var goal=new GoalRunner.Goal(purpose,()=>Remaining()==0,Remaining,new Dictionary<string,long>(),book.Stock,
            _=>false,_=>null,phase.Step,()=>!game.ActionManager.ActiveActions.Any()) {
            Observe=()=>book.Stock(phase.Item),RetryKey=key,IsIntermediate=true,NextAction=next
        };
        return new SkillCandidate(skill,level,phase.Step.Name,seconds,goal) {NeedsSupplies=true,Detail=purpose};
    }

    internal static IEnumerable<Option> Astrology(AstrologyEntity entity)
    {
        var action=entity.Action;
        foreach(var constellation in action.ActiveConstellations.Values)
        {
            var data=constellation.Constellation;
            bool Available()=>Met(data.Requirements,data.DisplayRequirements,data.SecondaryRequirements,
                data.Category?.Requirements,data.Category?.DisplayRequirements);
            var step=Step(data.DisplayName.Text,action,Available,()=>action.StudyConstellation(constellation),
                ()=>action.StudiedConstellation==constellation,Available);
            yield return new(step,constellation.Stats.Experience.XpToAdd.Value,constellation.Stats.Interval.Value,1+constellation.Stats.Experience.PercentXPGained.Total.Value) {Target=constellation};
        }
    }

    sealed class ThievingProgress
    {
        readonly Dictionary<ActiveThievingRecipe,long> successes=new(), completed=new();
        internal ThievingProgress(ThievingActionComponent action)
        {
            action.ThievingActionPerformed+=(_,e)=>{
                if(e.WasSuccessful) successes[e.ActiveRecipe]=Successful(e.ActiveRecipe)+1;
            };
            action.ThievingActionComplete+=(_,e)=>completed[e.Recipe]=Completed(e.Recipe)+1;
        }
        internal long Successful(ActiveThievingRecipe recipe)=>successes.GetValueOrDefault(recipe);
        internal long Completed(ActiveThievingRecipe recipe)=>completed.GetValueOrDefault(recipe);
    }
    static readonly ConditionalWeakTable<ThievingActionComponent,ThievingProgress> thievingProgress=new();

    internal static IEnumerable<Option> Thieving(ThievingEntity entity,BankEntity bank,bool includeLocked=false)
    {
        var action=entity.Action;
        foreach(var recipe in action.ActiveRecipes.Values)
        {
            var data=recipe.Recipe;
            int priority=ThievingTools.Priority(data);
            if(recipe.IsComplete || !ThievingTools.Plan(entity,bank,recipe,out var loadout) && !includeLocked) continue;
            ThievingProgress progress=null;
            long successfulAtStart=0, completedAtStart=0;
            bool Safe()=>action.GetSuccessChance(recipe)>=1 || EmergencyFood.Maintain(entity.Food,action.Health,data.Damage);
            bool Eligible()=>action.Health.Current>0 && ThievingTools.Plan(entity,bank,recipe,out var latest) &&
                (action.Health.Max>data.Damage || ThievingTools.Success(entity,recipe,latest)>=1);
            void Begin() {
                if(ThievingTools.Plan(entity,bank,recipe,out var latest) && ThievingTools.Equip(entity,recipe,latest) && Safe()) {
                    if(progress==null) {
                        progress=thievingProgress.GetValue(action,c=>new ThievingProgress(c));
                        successfulAtStart=progress.Successful(recipe);
                        completedAtStart=progress.Completed(recipe);
                    }
                    action.TryStartActiveRecipe(recipe);
                }
            }
            var p=ThievingTools.Success(entity,recipe,loadout);
            var reserve=new EmergencyFood.Reserve(entity.Food,action.Health);
            var cycle=recipe.Stats.Interval.Value+(1-p)*recipe.Stats.StunInterval.Value;
            string id="thieving:"+data.Id;
            bool finite=recipe.Stats.MaxStages.Value>1;
            bool capped=entity.Experience.IsAtLevelCap;
            long Successes()=>progress==null?0:progress.Successful(recipe)-successfulAtStart;
            bool Complete()=>recipe.IsComplete || (finite && progress?.Completed(recipe)>completedAtStart) ||
                (capped && !finite && Successes()>=20);
            yield return new Option(Step(data.DisplayName.Text,action,Eligible,Begin,
                ()=>action.CurrentRecipe==recipe,()=>action.CanThieveRecipe(recipe)&&Safe(),null,
                ()=>data.Damage>0 && (action.IsStarted ? action.GetSuccessChance(recipe) : p)<1 && reserve.Low(action.IsStarted),
                ()=>reserve.Target,()=>EmergencyFood.HasFood(entity.Food),id,
                new[]{data.CommonDropTable,data.RareDropTable,data.CompletionDropTable}.Where(t=>t!=null)
                    .SelectMany(t=>t.Items).Select(d=>d.Item)),
                p*Math.Max(priority>0?1:0,recipe.Stats.Experience.XpToAdd.Value),cycle,1+recipe.Stats.Experience.PercentXPGained.Total.Value) {
                    Priority=priority,RetryKey=id,Complete=Complete,Theft=recipe,Target=recipe,Success=p,
                    Runs=finite?()=>Math.Max(1,recipe.Stats.MaxStages.Value-recipe.CurrentStage):
                        capped?()=>Math.Max(0,20-(int)Successes()):null,
                    Observe=priority>0?()=>Successes():()=>entity.Experience.Xp
                };
        }
    }

    static IEnumerable<(Item Item,double Rate)> LootRates(Option option)
    {
        var active=option.Theft;
        if(active==null || option.CycleMs<=0) yield break;
        var data=active.Recipe;
        var stats=active.Stats;
        var tables=new[]{(data.CommonDropTable,stats.CommonLootChance.Value),
            (data.RareDropTable,stats.RareLootChance.Value),
            (data.CompletionDropTable,1d/Math.Max(1,stats.MaxStages.Value))};
        foreach(var (table,chance) in tables)
            if(table!=null && table.TotalWeight>0)
                foreach(var drop in table.Items)
                    yield return (drop.Item,option.Success*chance*drop.Weight/table.TotalWeight*
                        ((double)drop.MinQuantity+drop.MaxQuantity)/2/option.CycleMs);
    }

    static double MatchingLoot(Option option,string name)=>LootRates(option).Where(d=>
        d.Item.Id.Equals(name,StringComparison.OrdinalIgnoreCase) ||
        d.Item.LocalId.Equals(name,StringComparison.OrdinalIgnoreCase) ||
        d.Item.DisplayName.GetPluralText(1).Equals(name,StringComparison.OrdinalIgnoreCase)).Sum(d=>d.Rate);

    static double ThievingGold(Option option,BankEntity bank)
    {
        var reward=option.Theft.Stats.CurrencyReward.Value;
        double direct=reward.Currency?.LocalId=="GoldPieces" ? option.Success*option.Theft.Stats.CurrencyLootChance.Value*
            ((double)reward.MinQuantity+reward.MaxQuantity)/2/option.CycleMs : 0;
        return direct+LootRates(option).Where(d=>d.Item.SellsFor?.Currency?.LocalId=="GoldPieces" &&
            !RuntimeState.Options.BlocksSale(d.Item.Id)).Sum(d=>d.Rate*bank.ItemSales.GetItemStats(d.Item).PricePerItem.Value);
    }

    internal static GoalRunner.Goal LootGoal(Game game,BankEntity bank,Item item,int quantity,Func<string,bool> available)
    {
        if(!RuntimeState.Options.Thieving ||
            !game.Entities.TryGetObjectById("MelvorBase:Thieving",out var entity) || entity is not ThievingEntity thief ||
            !game.Data.GetDataRegistryOutput<SkillNavigationOption>().TryGetObjectById(thief.Id,out var page) ||
            !Met(page.Requirements,page.DisplayRequirements)) return null;
        var best=Thieving(thief,bank).Where(o=>o.Step.CanStart() && available?.Invoke(o.RetryKey)!=false)
            .Select(o=>(Option:o,Rate:LootRates(o).Where(d=>d.Item==item).Sum(d=>d.Rate)))
            .Where(o=>o.Rate>0).OrderByDescending(o=>o.Rate).FirstOrDefault();
        if(best.Option==null) return null;
        var option=best.Option;
        int Left()=>(int)Math.Max(0,quantity-bank.Inventory.GetQuantity(item));
        return new GoalRunner.Goal("Acquire "+item.DisplayName.GetPluralText(quantity)+" from "+option.Step.Name,
            ()=>Left()==0 || option.Complete?.Invoke()==true,Left,new Dictionary<string,long>(),_=>0,_=>false,_=>null,
            option.Step,()=>!game.ActionManager.ActiveActions.Any()) {
            RetryKey=option.RetryKey,Observe=()=>bank.Inventory.GetQuantity(item),SecondsPerRun=.001/best.Rate,IsIntermediate=true,
            FindFood=RuntimeState.Options.Restock?()=>FoodSkills.FindRestock(game,bank,option.Step.FoodTarget()):null
        };
    }

    internal static IEnumerable<BankSales.Activity> ThievingIncome(Game game,BankEntity bank,Currency currency)
    {
        if(!game.Entities.TryGetObjectById("MelvorBase:Thieving",out var entity) || entity is not ThievingEntity thief ||
            !game.Data.GetDataRegistryOutput<SkillNavigationOption>().TryGetObjectById(thief.Id,out var page) ||
            !Met(page.Requirements,page.DisplayRequirements)) yield break;
        var action=thief.Action;
        foreach(var recipe in action.ActiveRecipes.Values)
        {
            var data=recipe.Recipe;
            var stats=recipe.Stats;
            var reward=stats.CurrencyReward.Value;
            if(!ThievingTools.Plan(thief,bank,recipe,out var loadout))
                continue;
            // A finite special may contribute loot, but cannot fund an unlimited repeatable route.
            if(stats.MaxStages.Value!=1 || ThievingTools.Priority(data)>=2) continue;
            double success=ThievingTools.Success(thief,recipe,loadout);
            double cycle=(stats.Interval.Value+(1-success)*stats.StunInterval.Value)/1000;
            if(!(cycle>0)) continue;
            bool risky=success<1 && data.Damage>0;
            double healingPerSecond=risky ? (1-success)*data.Damage/cycle : 0;
            if(risky && (action.Health.Max<=data.Damage ||
                EmergencyFood.HealingStock(thief.Food)<Math.Max(action.Health.Max,healingPerSecond*90))) continue;
            double expense=risky ? healingPerSecond*EmergencyFood.PricePerHealing(thief.Food,bank) : 0;
            double direct=reward.Currency==currency ? success*Math.Clamp(stats.CurrencyLootChance.Value,0,1)*
                ((double)reward.MinQuantity+reward.MaxQuantity)/2/cycle : 0;
            var drops=new Dictionary<Item,double>();
            void AddLoot(GamesByMalcs.Melvor2.Random.IReadOnlyWeightedTable<GamesByMalcs.Melvor2.Data.DropTables.WeightedItemDrop> table,double chance)
            {
                if(table==null || table.TotalWeight<=0) return;
                foreach(var drop in table.Items)
                    drops[drop.Item]=drops.GetValueOrDefault(drop.Item)+success*Math.Clamp(chance,0,1)*
                        (double)drop.Weight/table.TotalWeight*(drop.MinQuantity+drop.MaxQuantity)/2/cycle;
            }
            AddLoot(data.CommonDropTable,stats.CommonLootChance.Value);
            AddLoot(data.RareDropTable,stats.RareLootChance.Value);
            bool Available()=>ThievingTools.Plan(thief,bank,recipe,out var latest) &&
                (data.Damage==0 || ThievingTools.Success(thief,recipe,latest)>=1 ||
                 (action.Health.Current>0 && action.Health.Max>data.Damage && EmergencyFood.HasFood(thief.Food)));
            bool Safe()=>data.Damage==0 || action.GetSuccessChance(recipe)>=1 ||
                (EmergencyFood.HasFood(thief.Food) && EmergencyFood.Maintain(thief.Food,action.Health,data.Damage));
            void Begin() {
                if(ThievingTools.Plan(thief,bank,recipe,out var latest) && ThievingTools.Equip(thief,recipe,latest) && Safe())
                    action.TryStartActiveRecipe(recipe);
            }
            var step=Step(data.DisplayName.Text,action,Available,Begin,
                ()=>action.CurrentRecipe==recipe,()=>action.CanThieveRecipe(recipe)&&Safe(),sourceId:"thieving:"+data.Id,outputs:drops.Keys);
            if(step.CanStart()) yield return new("thieving:"+data.Id,step,drops,direct,expense);
        }
    }

    internal static IEnumerable<Option> Agility(AgilityEntity entity,BankEntity bank,Currency gold=null,AgilityCourse only=null)
    {
        var action=entity.Action;
        foreach(var course in action.Courses.Values.Where(c=>only==null || c.Course==only))
        foreach(var path in course.ActivePaths.Values)
        {
            var data=course.Course;
            bool Resources()=> (data.EntryCost?.Items.All(i => !Locked(bank,i.Item) && !RuntimeState.Options.BlocksConsumption(i.Item.Id) &&
                bank.Inventory.GetQuantity(i.Item)>=i.Quantity) ?? true) &&
                (data.EntryCost?.Currencies.All(c=>RuntimeState.Spendable(bank.Wallet.GetQuantity(c.Currency),c.Currency.LocalId)>=c.Quantity) ?? true);
            bool Safe()=>EmergencyFood.Maintain(entity.Food,action.Health,path.GetMaxDamageOnFail());
            bool Eligible()=> action.Health.Current>0 && action.Health.Max>path.GetMaxDamageOnFail() && Resources() && Met(data.Requirements,data.DisplayRequirements,
                data.Location?.Requirements,data.Location?.DisplayRequirements);
            var p=Math.Clamp(path.GetTotalSuccessChance(),0,1);
            var reserve=new EmergencyFood.Reserve(entity.Food,action.Health);
            var step=Step(data.DisplayName.Text+" / "+path.Path.DisplayName.Text,action,Eligible,
                ()=> { course.SelectPath(path);action.SelectCourse(course); },()=>action.CurrentPath==path,()=>Safe() && Resources(),Safe,
                ()=>path.GetMaxDamageOnFail()>0 && (p<1 || action.Health.Current<=path.GetMaxDamageOnFail()) && reserve.Low(action.IsStarted),
                ()=>reserve.Target,()=>EmergencyFood.HasFood(entity.Food),outputs:path.Stats.ItemRewards.Values.Select(n=>n.Value.Item));
            double cycle=path.GetTotalInterval();
            var option=new Option(step,p*path.Stats.Experience.XpToAdd.Value,cycle,1+path.Stats.Experience.PercentXPGained.Total.Value) {Target=path,Success=p};
            if(gold!=null && cycle>0 && p>0)
            {
                double seconds=cycle/1000;
                double damage=(1-p)*path.GetMaxDamageOnFail();
                if(damage>0 && reserve.Low(false)) continue;
                if(data.EntryCost?.Currencies.Any(c=>c.Currency!=gold && c.Quantity>0)==true) continue;
                double cash=data.EntryCost?.Currencies.Sum(c=>(double)c.Quantity)??0;
                double expense=(data.EntryCost?.Items.Sum(c=>c.Quantity*SaleValue(bank,c.Item,gold))??0)+cash
                    +damage*EmergencyFood.PricePerHealing(entity.Food,bank);
                var drops=path.Stats.ItemRewards.Values.Select(n=>n.Value).GroupBy(c=>c.Item)
                    .ToDictionary(g=>g.Key,g=>g.Sum(c=>c.Quantity*p/seconds));
                double direct=path.Stats.CurrencyRewards.Values.Select(n=>n.Value).Where(c=>c.Currency==gold)
                    .Sum(c=>c.Quantity*p/seconds);
                option=option with {Income=new("agility:"+data.Id+":"+path.Path.Id,step,drops,direct,expense/seconds,cash/seconds)};
            }
            yield return option;
        }
    }

    internal static ActionStep HuntFor(HuntingEntity hunting,BankEntity bank,string animalId) =>
        Hunting(hunting,bank,animalId).Where(opt=>opt.Step.CanStart()).Select(opt=>opt.Step).FirstOrDefault();

    internal static IEnumerable<Option> Hunting(HuntingEntity entity,BankEntity bank,string only=null,Currency gold=null,bool withBait=false)
    {
        var action=entity.Action;
        foreach(var animal in action.Animals.Values)
        {
            var data=animal.Animal;
            if (only!=null && data.Id!=only) continue;
            if(withBait && (data.PreferredBait==null || RuntimeState.Options.LockLoadout && !animal.UseBait)) continue;
            bool AvailableTrap(Item item)=>item!=null && !Locked(bank,item) && bank.Inventory.GetQuantity(item)>0;
            Item Trap()=>AvailableTrap(animal.SelectedTrap)?animal.SelectedTrap:animal.CompatibleTraps.FirstOrDefault(AvailableTrap);
            bool CanGoTrapless()=>data.EnableTrapless && Met(data.TraplessRequirements);
            bool Consumables()=> (!(withBait || animal.UseBait) || !Locked(bank,data.PreferredBait)) &&
                (!action.AutoSwapToNextTrap || !animal.CompatibleTraps.Any(t=>Locked(bank,t)));
            bool Eligible()=> Met(data.Requirements,data.DisplayRequirements,data.Location?.Requirements,
                data.Location?.DisplayRequirements) && Consumables() && (!withBait || bank.Inventory.GetQuantity(data.PreferredBait)>0) && (animal.TraplessEnabled || CanGoTrapless() || Trap()!=null);
            void Start()
            {
                if(!animal.TraplessEnabled && !AvailableTrap(animal.SelectedTrap)){
                    var trap=Trap();
                    if(trap!=null) animal.SelectTrap(trap); else if(CanGoTrapless()) animal.EnableTrapless();
                }
                if(withBait && !animal.UseBait) animal.ToggleBaitUsage(true);
                if(!action.CanTrackAnimal(animal)) return;
                action.SelectLocation(animal.Location);
                action.SelectAnimal(animal);
                action.StartTracking();
            }
            var stats=animal.Stats;
            var (minSteps,maxSteps)=stats.TrackingSteps.Value;
            var (minTrack,maxTrack)=stats.TrackingInterval.Value;
            var (minTrap,maxTrap)=stats.TrappingInterval.Value;
            double success=Math.Clamp(stats.TrappingSuccessChance.Value,0,1);
            double trackSuccess=Math.Clamp(stats.TrackingSuccessChance.Value,0,1);
            if(trackSuccess<=0 || success<=0) continue;
            double cycle=stats.SurveyInterval.Value + (minSteps+maxSteps)*0.5*(minTrack+maxTrack)*0.5/trackSuccess +
                (minTrap+maxTrap)*0.5;
            var step=Step(data.DisplayName.Text,action,Eligible,Start,()=>action.CurrentAnimal==animal,
                ()=>Consumables() && (animal.TraplessEnabled || !Locked(bank,animal.SelectedTrap)),
                outputs:stats.Products.Values.Select(n=>n.Value.Item).Concat(data.SurveyingProducts.Select(p=>p.Item)));
            double maxTrackingShare=(minSteps+maxSteps)*0.5*maxTrack*0.5/trackSuccess/cycle;
            var option=new Option(step,stats.Experience.XpToAdd.Value*success,cycle,1+stats.Experience.PercentXPGained.Total.Value,maxTrackingShare) {
                RetryKey="hunt:"+data.Id,Target=animal,Success=success,
                NeedsResupply=()=>!animal.TraplessEnabled && !AvailableTrap(animal.SelectedTrap)
            };
            if(gold!=null && cycle>0)
            {
                double seconds=cycle/1000;
                var drops=stats.Products.Values.Select(n=>n.Value).GroupBy(c=>c.Item)
                    .ToDictionary(g=>g.Key,g=>g.Sum(c=>c.Quantity*Math.Clamp(c.Chance,0,1)*success/seconds));
                foreach(var item in data.SurveyingProducts)
                    drops[item.Item]=drops.GetValueOrDefault(item.Item)+item.Quantity*Math.Clamp(item.Chance,0,1)/seconds;
                double expense=(animal.TraplessEnabled?0:SaleValue(bank,Trap(),gold))
                    +(animal.UseBait?SaleValue(bank,data.PreferredBait,gold):0);
                option=option with {Income=new("hunting:"+data.Id,step,drops,0,expense/seconds)};
            }
            yield return option;
        }
    }
}
