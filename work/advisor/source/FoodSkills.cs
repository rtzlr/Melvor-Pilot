using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class FoodSkills
{
    internal sealed record RestockPhase(ActionStep Step, Func<bool> Complete, string Label)
    {
        internal Func<long> Observe { get; init; }
        internal double HealingPerSecond { get; init; }
    }
    internal sealed record Option(string Skill, ExperienceComponent Experience, ActionStep Step,
        double Xp, double Seconds, Dictionary<string,long> Costs, double XpMultiplier)
    {
        internal object Recipe { get; init; }
        internal GamesByMalcs.Melvor2.Conditions.ConditionGroup[] Gates { get; init; }
    }

    static bool Open(Game game,string id) =>
        game.Data.GetDataRegistryOutput<SkillNavigationOption>().TryGetObjectById(id,out var page)
        && (page.Requirements?.AreMet != false) && (page.DisplayRequirements?.AreMet != false);

    static bool Bank(Game game,out BankEntity bank)
    {
        game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity);
        bank=entity as BankEntity;
        return bank!=null;
    }

    static bool CanPrioritize(ActiveFishingRecipe spot)=>!RuntimeState.Options.LockLoadout && spot.Location.PriorityRequirements?.AreMet==true;

    static ActionStep FishingStep(FishingEntity skill,ActiveFishingRecipe spot,BankEntity bank,Item target=null,bool usePreference=true,Item requiredCatch=null)
    {
        var action=skill.Action;
        var recipe=spot.Recipe;
        var bait=skill.BaitComponent;
        bool CanConsume(Item item)=>item==null || (!RuntimeState.Options.BlocksConsumption(item.Id) &&
            !bank.Inventory.Stacks.Any(s=>s.Item==item && s.IsLocked) &&
            (InventoryReservations.ForConsumption(item.Id)==0 || bait.Inventory.GetQuantity(item)>InventoryReservations.ForConsumption(item.Id)));
        Item PreferredBait() {
            string id=RuntimeState.Options.FishingBait;
            if(!usePreference || RuntimeState.Options.LockLoadout || id.Length==0) return null;
            return bait.BaitItems.FirstOrDefault(i=>CanConsume(i) && bait.Inventory.GetQuantity(i)>0 &&
                (i.Id.Equals(id,StringComparison.OrdinalIgnoreCase) || i.LocalId.Equals(id,StringComparison.OrdinalIgnoreCase) ||
                 i.DisplayName.GetPluralText(1).Equals(id,StringComparison.OrdinalIgnoreCase)));
        }
        bool Ready() => (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
            && (recipe.Location.Requirements?.AreMet != false) && (recipe.Location.DisplayRequirements?.AreMet != false)
            && (target==null || target==spot.PriorityProduct || CanPrioritize(spot))
            && (requiredCatch==null || target==requiredCatch || spot.PriorityProduct==null || spot.PriorityProduct==requiredCatch)
            && CanConsume(PreferredBait()??bait.SelectedBait);
        bool Running() => action.IsStarted && ReferenceEquals(action.CurrentRecipe,spot);
        return new ActionStep(recipe.DisplayName.Text,Ready,
            () => {
                if(action.IsStarted || !Ready()) return;
                if(target!=null && target!=spot.PriorityProduct) spot.SetPriorityProduct(target);
                if(target!=null && target!=spot.PriorityProduct) return;
                if(PreferredBait() is { } wanted && wanted!=bait.SelectedBait) bait.SelectBait(wanted);
                if(!CanConsume(bait.SelectedBait)) return;
                action.SetCurrentLocation(spot.ActiveLocation);
                action.SelectRecipe(spot);
            },
            Running, () => { if (Running()) action.TryStop(); }, () => Ready() && CanConsume(bait.SelectedBait) &&
                (target==null || target==spot.PriorityProduct)) {
                StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SourceId="fishing:"+recipe.Id+(target==null?"":":"+target.Id),SourceSkill="Fishing",
                Outputs=recipe.RandomProducts.Items.Where(p=>(target??spot.PriorityProduct)==null || p.Item==(target??spot.PriorityProduct)).Select(p=>p.Item)
                    .Concat(spot.Stats.SpecialProductChances.Values.Where(n=>n.Value.Chance>0).Select(n=>n.Value.Item))
                    .Concat(new[]{recipe.JunkItem}).Where(item=>item!=null).Distinct().ToArray() };
    }

    static double FishingSeconds(ActiveFishingRecipe spot)
    {
        var (minimum,maximum)=spot.Stats.Interval.Value;
        return (minimum+maximum)/2000;
    }

    // Target a regular catch with a nonzero rate. The runner waits for the actual bank count.
    public static ActionStep FindFish(Game game,string itemId) => FishSources(game,itemId).FirstOrDefault();

    internal static IEnumerable<BankSales.Activity> FishingIncome(Game game,BankEntity bank)
    {
        if (!game.Entities.TryGetObjectById("MelvorBase:Fishing",out var entity) || entity is not FishingEntity skill ||
            !Open(game,skill.Id)) yield break;
        foreach(var spot in skill.Action.Recipes.Values)
        {
            double seconds=FishingSeconds(spot);
            var step=FishingStep(skill,spot,bank,usePreference:false);
            if(!(seconds>0) || !step.CanStart()) continue;
            var table=spot.Recipe.RandomProducts;
            var drops=new Dictionary<Item,double>();
            double multiplier=1+Math.Clamp(spot.Stats.DoublingChance.Total.Value,0,1);
            double fishChance=Math.Clamp(spot.Stats.FishChance.Value,0,1);
            double catchWeight=spot.PriorityProduct==null?table.TotalWeight:table.Items.Where(p=>p.Item==spot.PriorityProduct).Sum(p=>(double)p.Weight);
            if(catchWeight>0)
                foreach(var product in table.Items)
                {
                    if(spot.PriorityProduct!=null && product.Item.Id!=spot.PriorityProduct.Id) continue;
                    drops[product.Item]=drops.GetValueOrDefault(product.Item)+
                        (double)product.Weight/catchWeight*((double)product.MinQuantity+product.MaxQuantity)/2*fishChance*multiplier/seconds;
                }
            foreach(var stat in spot.Stats.SpecialProductChances.Values)
            {
                var product=stat.Value;
                drops[product.Item]=drops.GetValueOrDefault(product.Item)+product.Quantity*Math.Clamp(product.Chance,0,1)/seconds;
            }
            var bait=skill.BaitComponent.SelectedBait;
            double expense=bait==null ? 0 : bank.ItemSales.GetItemStats(bait).PricePerItem.Value/seconds;
            yield return new BankSales.Activity(step.SourceId,step,drops,0,expense);
        }
    }

    internal static IEnumerable<ActionStep> FishSources(Game game,string itemId) =>
        FishOptions(game,itemId).OrderBy(step=>step.SecondsPerItem);

    static IEnumerable<ActionStep> FishOptions(Game game,string itemId)
    {
        if (!Bank(game,out var bank) || !game.Entities.TryGetObjectById("MelvorBase:Fishing",out var entity)
            || entity is not FishingEntity skill || !Open(game,skill.Id)) yield break;
        if (bank.Inventory.Stacks.Any(s=>s.Item.Id==itemId && s.IsLocked)) yield break;
        if (!bank.Inventory.Stacks.Any(s=>s.Item.Id==itemId) && bank.Inventory.StackCount>=bank.Inventory.MaxStacks) yield break;
        foreach (var spot in skill.Action.Recipes.Values)
        {
            var table=spot.Recipe.RandomProducts;
            if (table.TotalWeight<=0 || FishingSeconds(spot)<=0) continue;
            var desired=table.Items.FirstOrDefault(p=>p.Item.Id==itemId)?.Item;
            if(desired==null) continue;
            bool retarget=CanPrioritize(spot);
            if(!RoutePlanner.CanTargetCatch(retarget,spot.PriorityProduct!=null,spot.PriorityProduct==desired)) continue;
            var target=retarget?desired:spot.PriorityProduct;
            double weight=target==null?table.TotalWeight:table.Items.Where(p=>p.Item==target).Sum(p=>(double)p.Weight);
            if(weight<=0)continue;
            double rate=table.Items.Where(p=>p.Item==desired).Sum(p=>
                p.Weight/weight*((double)p.MinQuantity+p.MaxQuantity)/2)
                *Math.Clamp(spot.Stats.FishChance.Value,0,1)*(1+Math.Clamp(spot.Stats.DoublingChance.Total.Value,0,1))/FishingSeconds(spot);
            var step=FishingStep(skill,spot,bank,target,requiredCatch:desired);
            if (!(rate>0) || !step.CanStart()) continue;
            yield return new ActionStep(step.Name,step.CanStart,step.Start,step.IsRunning,step.Stop,step.CanContinue) {
                StopVersion=step.StopVersion,WatchDrops=step.WatchDrops,SecondsPerItem=1/rate,SourceId=step.SourceId,SourceSkill=step.SourceSkill,Outputs=step.Outputs };
        }
        foreach(var option in FishingIncome(game,bank))
        {
            double rate=option.Drops.Where(drop=>drop.Key.Id==itemId).Sum(drop=>drop.Value);
            var step=option.Step;
            if(!(rate>0)) continue;
            yield return new ActionStep(step.Name,step.CanStart,step.Start,step.IsRunning,step.Stop,step.CanContinue) {
                StopVersion=step.StopVersion,WatchDrops=step.WatchDrops,SecondsPerItem=1/rate,SourceId=step.SourceId,SourceSkill=step.SourceSkill,Outputs=step.Outputs };
        }
    }

    static Dictionary<string,long> Costs(IEnumerable<ItemQuantity> items,IEnumerable<CurrencyQuantity> currencies)
    {
        var costs=new Dictionary<string,long>();
        foreach(var c in items.Where(c=>c.Quantity>0)) costs[c.Item.Id]=costs.GetValueOrDefault(c.Item.Id)+c.Quantity;
        foreach(var c in currencies.Where(c=>c.Quantity>0)) costs[c.Currency.Id]=costs.GetValueOrDefault(c.Currency.Id)+c.Quantity;
        return costs;
    }

    internal static RestockPhase FindRestock(Game game, BankEntity bank, int healingTarget)
    {
        var book=new SupplyChain.Book(game,bank);
        RestockPhase Phase(ActionStep step,string item,long target) =>
            new RestockPhase(step,()=>book.Stock(item)>=target,$"Restock {target:N0} {item.Split(':').Last()}") { Observe=()=>book.Stock(item) };
        int Batch(int healing)=> (int)Math.Clamp(Math.Ceiling((double)healingTarget/healing),3,120);
        bool Locked(string id)=>RuntimeState.Options.BlocksConsumption(id) || bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
        bool Food(Item item)=>item.Capabilities.TryGet<FoodCapability>(out var capability) && capability.BaseHealing>0;

        if (game.Entities.TryGetObjectById("MelvorBase:Cooking",out var entity) && entity is CookingEntity cooking && Open(game,cooking.Id))
        {
            var action=cooking.Action;
            var plans=new List<(RestockPhase Phase,bool Stocked,double Rate)>();
            foreach(var recipe in action.ActiveRecipes.Values)
            {
                bool Available()=>recipe.Requirements?.AreMet!=false && recipe.DisplayRequirements?.AreMet!=false &&
                    recipe.Category?.Requirements?.AreMet!=false && recipe.Category?.DisplayRequirements?.AreMet!=false;
                if(!Available()) continue;
                var stats=recipe.Stats;
                double seconds=stats.Interval.Value/1000;
                double chance=stats.SuccessChance.Value;
                if(!(seconds>0 && chance>0)) continue;
                var costs=Costs(stats.ItemCost.Values.Select(n=>n.Value),stats.CurrencyCost.Values.Select(n=>n.Value));
                bool CanPay()=>costs.All(cost=>!Locked(cost.Key) && !RuntimeState.Options.BlocksConsumption(cost.Key) &&
                    book.Stock(cost.Key)>=cost.Value+InventoryReservations.ForConsumption(cost.Key));
                bool Ready()=>Available() && CanPay() && action.CanCreateRecipe(recipe);
                bool Running()=>action.IsStarted && action.CreatingRecipe==recipe;
                var cook=new ActionStep(recipe.DisplayName.Text,Ready,
                    ()=>{if(!action.IsStarted && Ready()){action.SelectRecipe(recipe);action.StartCreating();}},
                    Running,()=>{if(Running())action.TryStop();},()=>Available() && CanPay()) {StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action)};
                foreach(var product in stats.Products.Values.Select(n=>n.Value).Where(p=>p.Quantity>0 && p.Chance>0 && Food(p.Item) && !Locked(p.Item.Id)))
                {
                    string id=product.Item.Id;
                    if(book.Stock(id)==0 && bank.Inventory.StackCount>=bank.Inventory.MaxStacks) continue;
                    product.Item.Capabilities.TryGet<FoodCapability>(out var food);
                    int batch=Batch(food.BaseHealing);
                    double rate=food.BaseHealing*product.Quantity*product.Chance*chance/seconds;
                    if(Ready()) plans.Add((Phase(cook,id,book.Stock(id)+batch) with {HealingPerSecond=rate},true,rate));
                    else {
                        int plannedBatch=batch;
                        bool planned=book.PlanUsableBatch(costs,plannedBatch,book.UsableStock,out var first,out _,out double supplySeconds);
                        if(!planned && plannedBatch>1) {
                            plannedBatch=1;
                            planned=book.PlanUsableBatch(costs,plannedBatch,book.UsableStock,out first,out _,out supplySeconds);
                        }
                        if(planned && first.Step?.CanStart()==true) {
                            double includingSupplies=rate/(1+supplySeconds/(plannedBatch*seconds));
                            plans.Add((Phase(first.Step,first.Item,first.Target) with {HealingPerSecond=includingSupplies},false,includingSupplies));
                        }
                    }
                }
            }
            var best=plans.OrderByDescending(p=>p.Stocked).ThenByDescending(p=>p.Rate).FirstOrDefault();
            if(best.Phase!=null) return best.Phase;
        }

        foreach(var item in game.Data.GetDataRegistryOutput<Item>().GetAllObjects().Where(i=>Food(i) && !Locked(i.Id)))
        {
            item.Capabilities.TryGet<FoodCapability>(out var food);
            int batch=Batch(food.BaseHealing);
            var result=book.Next(item.Id,book.Stock(item.Id)+batch,book.Stock);
            if(result.Step?.CanStart()==true) return Phase(result.Step,result.Item,result.Target) with {
                HealingPerSecond=result.Step.SecondsPerItem>0?food.BaseHealing/result.Step.SecondsPerItem:0
            };
        }
        return null;
    }

    internal static (string Reason,string Action) SupplyBlocker(Game game,BankEntity bank,string skill)
    {
        if(skill is not ("Cooking" or "Herblore"))return default;
        var recipes=Actions(game,bank).Where(o=>o.Skill==skill && o.Seconds>0 && o.Xp>0)
            .OrderByDescending(o=>o.Xp/o.Seconds).ToArray();
        if(recipes.Length==0)return default;
        var book=new SupplyChain.Book(game,bank);
        foreach(var recipe in recipes) {
            var missing=recipe.Costs.FirstOrDefault(c=>book.UsableStock(c.Key)<c.Value || RuntimeState.Options.BlocksConsumption(c.Key));
            if(missing.Key==null)continue;
            var detail=book.DescribeMissing(missing.Key,missing.Value,book.UsableStock);
            return (recipe.Step.Name+": "+detail.Reason,detail.Action);
        }
        return (recipes[0].Step.Name+" could not start.","Check the recipe, active game action and available bank slots in Melvor.");
    }

    internal static IEnumerable<Option> Actions(Game game,BankEntity bank,bool includeLocked=false)
    {
        if (game.Entities.TryGetObjectById("MelvorBase:Fishing",out var entity) && entity is FishingEntity fish && (includeLocked || Open(game,fish.Id)))
        {
            foreach(var spot in fish.Action.Recipes.Values)
            {
                var step=FishingStep(fish,spot,bank);
                if (includeLocked || step.CanStart()) yield return new("Fishing",fish.Experience,step,spot.Stats.Experience.XpToAdd.Value,FishingSeconds(spot),new(),1+spot.Stats.Experience.PercentXPGained.Total.Value) {
                    Recipe=spot.Recipe,Gates=new[]{spot.Recipe.Requirements,spot.Recipe.DisplayRequirements,spot.Recipe.Location.Requirements,spot.Recipe.Location.DisplayRequirements} };
            }
        }
        if (game.Entities.TryGetObjectById("MelvorBase:Cooking",out entity) && entity is CookingEntity cooking && (includeLocked || Open(game,cooking.Id)))
        {
            var action=cooking.Action;
            foreach(var r in action.ActiveRecipes.Values)
            {
                bool Unlocked()=>(r.Requirements?.AreMet != false) && (r.DisplayRequirements?.AreMet != false) && (r.Category.Requirements?.AreMet != false) && (r.Category.DisplayRequirements?.AreMet != false);
                if (!includeLocked && !Unlocked()) continue;
                bool Safe()=>r.Stats.ItemCost.Values.All(n=>!RuntimeState.Options.BlocksConsumption(n.Value.Item.Id) &&
                    !bank.Inventory.Stacks.Any(s=>s.Item==n.Value.Item && s.IsLocked));
                bool Ready()=>Unlocked() && Safe() && action.CanCreateRecipe(r);
                bool Running()=>action.IsStarted && ReferenceEquals(action.CreatingRecipe,r);
                var step=new ActionStep(r.DisplayName.Text,Ready,
                    ()=>{if(!action.IsStarted && Ready()){action.SelectRecipe(r);action.StartCreating();}},
                    Running,()=>{if(Running())action.TryStop();},Safe) {
                    StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SourceSkill=action.Entity.LocalId,StableId=action.Entity.Id+":"+r.Recipe.Id,
                    Outputs=r.Stats.Products.Values.Where(n=>n.Value.Chance>0).Select(n=>n.Value.Item).Distinct().ToArray() };
                var s=r.Stats;
                yield return new("Cooking",cooking.Experience,step,s.Experience.XpToAdd.Value*Math.Clamp(s.SuccessChance.Value,0,1),
                    s.Interval.Value/1000,Costs(s.ItemCost.Values.Select(v=>v.Value),s.CurrencyCost.Values.Select(v=>v.Value)),1+s.Experience.PercentXPGained.Total.Value) {
                    Recipe=r.Recipe,Gates=new[]{r.Requirements,r.DisplayRequirements,r.Category.Requirements,r.Category.DisplayRequirements} };
            }
        }
        if (game.Entities.TryGetObjectById("MelvorBase:Herblore",out entity) && entity is HerbloreEntity herbs && (includeLocked || Open(game,herbs.Id)))
        {
            var action=herbs.Action;
            foreach(var r in action.ActiveRecipes.Values)
            {
                var group=r.Recipe.PotionGroup;
                bool Unlocked()=>(r.Requirements?.AreMet != false) && (r.DisplayRequirements?.AreMet != false) && (r.Category.Requirements?.AreMet != false)
                    && (r.Category.DisplayRequirements?.AreMet != false) && (group.Requirements?.AreMet != false) && (group.DisplayRequirements?.AreMet != false);
                if(!includeLocked && !Unlocked())continue;
                bool Safe()=>r.Stats.ItemCost.Values.All(n=>!RuntimeState.Options.BlocksConsumption(n.Value.Item.Id) &&
                    !bank.Inventory.Stacks.Any(s=>s.Item==n.Value.Item && s.IsLocked)) &&
                    r.Stats.CurrencyCost.Values.All(n=>RuntimeState.Spendable(bank.Wallet.GetQuantity(n.Value.Currency),
                        n.Value.Currency.LocalId)>=n.Value.Quantity);
                bool Ready()=>Unlocked() && Safe() && action.CanCreateRecipe(r);
                bool Running()=>action.IsStarted && ReferenceEquals(action.CreatingRecipe,r);
                var step=new ActionStep(r.DisplayName.Text,Ready,
                    ()=>{if(!action.IsStarted && Ready()){action.SelectRecipe(r);action.StartCreating();}},
                    Running,()=>{if(Running())action.TryStop();},Safe) {
                    StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SourceSkill=action.Entity.LocalId,StableId=action.Entity.Id+":"+r.Recipe.Id,
                    Outputs=r.Stats.Products.Values.Where(n=>n.Value.Chance>0).Select(n=>n.Value.Item).Distinct().ToArray() };
                var s=r.Stats;
                yield return new("Herblore",herbs.Experience,step,s.Experience.XpToAdd.Value,
                    (s.PreparingInterval.Value+s.HeatingInterval.Value+s.StirringInterval.Value+s.BottlingInterval.Value)/1000,
                    Costs(s.ItemCost.Values.Select(v=>v.Value),s.CurrencyCost.Values.Select(v=>v.Value)),1+s.Experience.PercentXPGained.Total.Value) {
                    Recipe=r.Recipe,Gates=new[]{r.Requirements,r.DisplayRequirements,r.Category.Requirements,r.Category.DisplayRequirements,group.Requirements,group.DisplayRequirements} };
            }
        }
    }

    public static IEnumerable<SkillCandidate> Goals(Game game,Func<string,bool> available=null)
    {
        if (!Bank(game,out var bank))yield break;
        long Stock(string id)
        {
            if(game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById(id,out var cur))return RuntimeState.Spendable(bank.Wallet.GetQuantity(cur),cur.LocalId);
            return InventoryReservations.UsableStock(bank,id);
        }
        bool Locked(string id)=>RuntimeState.Options.BlocksConsumption(id) || bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
        var book=new Lazy<SupplyChain.Book>(()=>SupplyChain.Open(game,available));
        foreach(var group in Actions(game,bank).Where(o=>o.Xp>0 && double.IsFinite(o.Xp) && o.Seconds>0 && double.IsFinite(o.Seconds)).GroupBy(o=>o.Skill))
        {
            SkillCandidate best=null;
            double bestTime=double.PositiveInfinity;
            foreach(var op in group)
            {
                var xp=op.Experience;
                if(xp.Level>=xp.LevelCap || op.Costs.Keys.Any(Locked))continue;
                int level=xp.Level+1;
                int Remaining()=> (int)Math.Clamp(Math.Ceiling((xp.Table.GetXpForLevel(level)-xp.Xp)/op.Xp),0,int.MaxValue);
                int cycles=Remaining();
                if(cycles<=0)continue;
                var shortages=op.Costs.Where(c=>(double)c.Value*cycles>Stock(c.Key)).ToList();
                bool stocked=shortages.Count==0;
                double trainingTime=cycles*op.Seconds;
                double supplyTime=0;
                if(!stocked && !book.Value.PlanUsableBatch(op.Costs,cycles,Stock,out _,out _,out supplyTime)) {
                    int batch=Math.Min(cycles,RuntimeState.Options.CraftBatch);
                    while(batch>1 && !book.Value.PlanUsableBatch(op.Costs,batch,Stock,out _,out _,out supplyTime)) batch/=2;
                    if(batch==1 && !book.Value.PlanUsableBatch(op.Costs,1,Stock,out _,out _,out supplyTime))continue;
                    supplyTime*=cycles/(double)batch;
                }
                double totalTime=trainingTime+supplyTime;
                if(totalTime>=bestTime)continue;
                if(op.Costs.All(c=>Stock(c.Key)>=c.Value) && !op.Step.CanStart())continue;
                var goal=new GoalRunner.Goal(op.Skill+" "+level,()=>xp.Level>=level,Remaining,
                    op.Costs,Stock,Locked,id=>Gathering.Find(game,id) ?? FindFish(game,id),op.Step,()=>!game.ActionManager.ActiveActions.Any()) { PlanSupply=n=>book.Value.PlanUsableBatch(op.Costs,n,Stock,out var phase)?phase:default };
                best=new SkillCandidate(op.Skill,level,op.Step.Name,trainingTime,goal) {
                    NeedsSupplies=!stocked, ExactCycles=(xp.Table.GetXpForLevel(level)-xp.Xp)/op.Xp,
                    XpMultiplier=op.XpMultiplier, SupplySeconds=supplyTime };
                bestTime=totalTime;
            }
            if(best!=null)yield return best;
        }
    }
}

