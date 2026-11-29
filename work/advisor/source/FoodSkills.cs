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

    static ActionStep FishingStep(FishingEntity skill,ActiveFishingRecipe spot,BankEntity bank,Item target=null,bool usePreference=true)
    {
        var action=skill.Action;
        var recipe=spot.Recipe;
        var bait=skill.BaitComponent;
        bool CanConsume(Item item)=>item==null || (!RuntimeState.Options.BlocksConsumption(item.Id) &&
            !bank.Inventory.Stacks.Any(s=>s.Item==item && s.IsLocked));
        Item PreferredBait() {
            string id=RuntimeState.Options.FishingBait;
            if(!usePreference || RuntimeState.Options.LockLoadout || id.Length==0) return null;
            return bait.BaitItems.FirstOrDefault(i=>CanConsume(i) && bait.Inventory.GetQuantity(i)>0 &&
                (i.Id.Equals(id,StringComparison.OrdinalIgnoreCase) || i.LocalId.Equals(id,StringComparison.OrdinalIgnoreCase) ||
                 i.DisplayName.GetPluralText(1).Equals(id,StringComparison.OrdinalIgnoreCase)));
        }
        bool Ready() => (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
            && (recipe.Location.Requirements?.AreMet != false) && (recipe.Location.DisplayRequirements?.AreMet != false)
            && (target==null || target==spot.PriorityProduct || (!RuntimeState.Options.LockLoadout &&
                spot.Location.PriorityRequirements?.AreMet!=false))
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
                SourceId="fishing:"+recipe.Id+(target==null?"":":"+target.Id),SourceSkill="Fishing",
                Outputs=recipe.RandomProducts.Items.Where(p=>target==null || p.Item==target).Select(p=>p.Item)
                    .Concat(spot.Stats.SpecialProductChances.Values.Where(n=>n.Value.Chance>0).Select(n=>n.Value.Item))
                    .Concat(new[]{recipe.JunkItem}).Where(item=>item!=null).Distinct().ToArray() };
    }

    static double FishingSeconds(ActiveFishingRecipe spot)
    {
        var (minimum,maximum)=spot.Stats.Interval.Value;
        return (minimum+maximum)/2000;
    }

    // Target a regular catch with a nonzero rate. The runner waits for the actual bank count.
    public static ActionStep FindFish(Game game,string itemId) => FindFish(game,itemId,out _);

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
            if(table.TotalWeight>0)
                foreach(var product in table.Items)
                {
                    if(spot.PriorityProduct!=null && product.Item.Id!=spot.PriorityProduct.Id) continue;
                    drops[product.Item]=drops.GetValueOrDefault(product.Item)+
                        (double)product.Weight/table.TotalWeight*(product.MinQuantity+product.MaxQuantity)/2*fishChance*multiplier/seconds;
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

    static ActionStep FindFish(Game game,string itemId,out double bestRate)
    {
        bestRate=0;
        if (!Bank(game,out var bank) || !game.Entities.TryGetObjectById("MelvorBase:Fishing",out var entity)
            || entity is not FishingEntity skill || !Open(game,skill.Id)) return null;
        if (bank.Inventory.Stacks.Any(s=>s.Item.Id==itemId && s.IsLocked)) return null;
        if (!bank.Inventory.Stacks.Any(s=>s.Item.Id==itemId) && bank.Inventory.StackCount>=bank.Inventory.MaxStacks) return null;
        ActionStep best=null;
        foreach (var spot in skill.Action.Recipes.Values)
        {
            var table=spot.Recipe.RandomProducts;
            if (table.TotalWeight<=0 || FishingSeconds(spot)<=0) continue;
            bool retarget=spot.PriorityProduct!=null || !RuntimeState.Options.LockLoadout && spot.Location.PriorityRequirements?.AreMet==true;
            var target=retarget?table.Items.FirstOrDefault(p=>p.Item.Id==itemId)?.Item:null;
            double rate=table.Items.Where(p=>p.Item.Id==itemId).Sum(p=>
                (double)p.Weight/table.TotalWeight*(p.MinQuantity+p.MaxQuantity)/2)
                *spot.Stats.FishChance.Value/FishingSeconds(spot);
            if (rate<=bestRate) continue;
            var step=FishingStep(skill,spot,bank,target);
            if (!step.CanStart()) continue;
            bestRate=rate; best=step;
        }
        return best==null ? null : new ActionStep(best.Name,best.CanStart,best.Start,best.IsRunning,best.Stop,best.CanContinue) {
            SecondsPerItem=1/bestRate,SourceId=best.SourceId,Outputs=best.Outputs };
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
        bool Locked(string id)=>bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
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
                    book.Stock(cost.Key)>=cost.Value+InventoryReservations.StockTarget(cost.Key));
                bool Ready()=>Available() && CanPay() && action.CanCreateRecipe(recipe);
                bool Running()=>action.IsStarted && action.CreatingRecipe==recipe;
                var cook=new ActionStep(recipe.DisplayName.Text,Ready,
                    ()=>{if(!action.IsStarted && Ready()){action.SelectRecipe(recipe);action.StartCreating();}},
                    Running,()=>{if(Running())action.TryStop();},()=>Available() && CanPay());
                foreach(var product in stats.Products.Values.Select(n=>n.Value).Where(p=>p.Quantity>0 && p.Chance>0 && Food(p.Item) && !Locked(p.Item.Id)))
                {
                    string id=product.Item.Id;
                    if(book.Stock(id)==0 && bank.Inventory.StackCount>=bank.Inventory.MaxStacks) continue;
                    product.Item.Capabilities.TryGet<FoodCapability>(out var food);
                    int batch=Batch(food.BaseHealing);
                    double rate=food.BaseHealing*product.Quantity*product.Chance*chance/seconds;
                    if(Ready()) plans.Add((Phase(cook,id,book.Stock(id)+batch),true,rate));
                    else if(book.PlanBatch(costs,batch,id=>book.Stock(id)-InventoryReservations.StockTarget(id),out var first) ||
                        book.PlanBatch(costs,1,id=>book.Stock(id)-InventoryReservations.StockTarget(id),out first))
                        if(first.Step?.CanStart()==true) plans.Add((Phase(first.Step,first.Item,first.Target),false,rate));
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
            if(result.Step?.CanStart()==true) return Phase(result.Step,result.Item,result.Target);
        }
        return null;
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
                    Outputs=r.Stats.Products.Values.Where(n=>n.Value.Chance>0).Select(n=>n.Value.Item).Distinct().ToArray() };
                var s=r.Stats;
                yield return new("Herblore",herbs.Experience,step,s.Experience.XpToAdd.Value,
                    (s.PreparingInterval.Value+s.HeatingInterval.Value+s.StirringInterval.Value+s.BottlingInterval.Value)/1000,
                    Costs(s.ItemCost.Values.Select(v=>v.Value),s.CurrencyCost.Values.Select(v=>v.Value)),1+s.Experience.PercentXPGained.Total.Value) {
                    Recipe=r.Recipe,Gates=new[]{r.Requirements,r.DisplayRequirements,r.Category.Requirements,r.Category.DisplayRequirements,group.Requirements,group.DisplayRequirements} };
            }
        }
    }

    public static IEnumerable<SkillCandidate> Goals(Game game)
    {
        if (!Bank(game,out var bank))yield break;
        long Stock(string id)
        {
            if(game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById(id,out var cur))return RuntimeState.Spendable(bank.Wallet.GetQuantity(cur),cur.LocalId);
            return bank.Inventory.Stacks.Where(s=>s.Item.Id==id && !s.IsLocked && !s.IsPlaceholder).Sum(s=>(long)s.Quantity);
        }
        bool Locked(string id)=>bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
        var book=new Lazy<SupplyChain.Book>(()=>SupplyChain.Open(game));
        foreach(var group in Actions(game,bank).Where(o=>o.Xp>0 && double.IsFinite(o.Xp) && o.Seconds>0 && double.IsFinite(o.Seconds)).GroupBy(o=>o.Skill))
        {
            SkillCandidate best=null;
            double bestTime=double.PositiveInfinity;
            bool bestHasEstimate=false;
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
                double totalTime=trainingTime;
                bool hasEstimate=true;
                foreach(var shortage in shortages) {
                    FindFish(game,shortage.Key,out double rate);
                    if(rate<=0) { hasEstimate=false; break; }
                    totalTime+=((double)shortage.Value*cycles-Stock(shortage.Key))/rate;
                }
                if(best!=null && ((bestHasEstimate && !hasEstimate) || (bestHasEstimate==hasEstimate && totalTime>=bestTime)))continue;
                if(!stocked && !book.Value.PlanBatch(op.Costs,cycles,Stock,out _) &&
                    !book.Value.PlanBatch(op.Costs,Math.Min(cycles,20),Stock,out _) &&
                    !book.Value.PlanBatch(op.Costs,1,Stock,out _))continue;
                if(op.Costs.All(c=>Stock(c.Key)>=c.Value) && !op.Step.CanStart())continue;
                var goal=new GoalRunner.Goal(op.Skill+" "+level,()=>xp.Level>=level,Remaining,
                    op.Costs,Stock,Locked,id=>Gathering.Find(game,id) ?? FindFish(game,id),op.Step,()=>!game.ActionManager.ActiveActions.Any()) { PlanSupply=n=>SupplyChain.Plan(game,op.Costs,n,Stock) };
                double supplyTime=totalTime-trainingTime;
                if(!hasEstimate && !book.Value.PlanBatch(op.Costs,cycles,Stock,out _,out _,out supplyTime))
                    supplyTime=trainingTime;
                best=new SkillCandidate(op.Skill,level,op.Step.Name,trainingTime,goal) {
                    NeedsSupplies=!stocked, ExactCycles=(xp.Table.GetXpForLevel(level)-xp.Xp)/op.Xp,
                    XpMultiplier=op.XpMultiplier, SupplySeconds=supplyTime };
                bestTime=totalTime;
                bestHasEstimate=hasEstimate;
            }
            if(best!=null)yield return best;
        }
    }
}

