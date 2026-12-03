using System;
using System.Linq;
using System.Collections.Generic;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Data.Recipes;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Firemaking;

public sealed partial class SkillAdvisor
{
    List<SkillCandidate> CollectTraining(Game game,BankEntity bank)
    {
        var candidates = new List<SkillCandidate>();
        var supplyBook = new Lazy<SupplyChain.Book>(()=>SupplyChain.Open(game,AvailableRoute));
        var steps = new Dictionary<RoutePlanner.Recipe, ActionStep>();
        var xpMultipliers = new Dictionary<RoutePlanner.Recipe, double>();
        var wallet = bank.Inventory.Stacks.Where(stack => !stack.IsLocked && !stack.IsPlaceholder).GroupBy(stack => stack.Item.Id).ToDictionary(group => group.Key, group => Math.Max(0,group.Sum(stack => (long)stack.Quantity)-InventoryReservations.ForConsumption(group.Key)));
        var names = new Dictionary<string,string>();
        var locked = bank.Inventory.Stacks.Where(v => v.IsLocked || RuntimeState.Options.BlocksConsumption(v.Item.Id)).Select(v => v.Item.Id).ToHashSet();
        double EstimateSupply(RoutePlanner.Route route)
        {
            if(route.Train.Cost.Keys.Any(locked.Contains)) return double.PositiveInfinity;
            if(route.Missing.Count==0) return 0;
            if(supplyBook.Value.PlanUsableBatch(route.Train.Cost,route.Runs,supplyBook.Value.UsableStock,out _,out _,out var duration))
                return duration;
            int batch=Math.Min(route.Runs,RuntimeState.Options.CraftBatch);
            while(batch>=1) {
                if(supplyBook.Value.PlanUsableBatch(route.Train.Cost,batch,supplyBook.Value.UsableStock,out _,out _,out duration))
                    return duration*route.Runs/batch;
                batch/=2;
            }
            return double.PositiveInfinity;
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
            var firemakingValue=new Dictionary<RoutePlanner.Recipe,double>();
            var firemakingBlocked=new List<string>();
            double Price(Item item)=>item.SellsFor?.Currency?.LocalId=="GoldPieces"?
                bank.ItemSales.GetItemStats(item).PricePerItem.Value:0;
            void Inspect(string name, RecipeCategory category, ConditionGroup requirements, ConditionGroup display, ExperienceStats experience, double seconds,
                         IEnumerable<ItemQuantity> items, IEnumerable<CurrencyQuantity> currencies, Func<bool> available, Func<ActionStep> step, double preserve=0,double netValue=0)
            {
                var groups = new[] { category?.Requirements, category?.DisplayRequirements, requirements, display }.Where(group=>group!=null).ToArray();
                int requiredLevel = 0;
                if (groups.Any(group => !group.AreMet))
                {
                    var unmet = groups.Where(group => !group.AreMet).SelectMany(group => group.Conditions)
                        .Where(condition => !condition.IsMet).ToArray();
                    if (unmet.Length == 0 || unmet.Any(c => c is not LevelCondition l || l.Component != xp || c.IsOr)) {
                        if(component is FiremakingActionComponent)
                            firemakingBlocked.Add(name+": "+string.Join(", ",unmet.OfType<LevelCondition>()
                                .Select(g=>$"{g.Component.Entity.LocalId} level {g.Level}").Distinct()));
                        return;
                    }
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
                if (gain > 0 && seconds > 0 && double.IsFinite(gain) && double.IsFinite(seconds)) { options.Add(recipe); steps[recipe]=step(); xpMultipliers[recipe]=1+experience.PercentXPGained.Total.Value; preservation[recipe]=preserve; firemakingValue[recipe]=netValue; }
            }
            if (component is ArtisanActionComponent artisan)
                foreach (var recipe in artisan.ActiveRecipes.Values) {
                    var s=recipe.Stats;
                    // Retain a selected supported mode for XP when keeping the current loadout has the same base reward.
                    var mode=BeastcraftingRewards.Modes(artisan,recipe).OrderByDescending(m=>m==recipe.CurrentRewardMode).FirstOrDefault();
                    if(!BeastcraftingRewards.CanUse(artisan,recipe,mode)) continue;
                    var action=ActionStep.For(artisan,recipe,mode);
                    Inspect(action.Name,recipe.Category,recipe.Requirements,recipe.DisplayRequirements,
                        s.Experience,s.Interval.Value*Math.Max(1,s.Steps.Value)/1000d,
                        s.ItemCost.Values.Select(n=>n.Value),s.CurrencyCost.Values.Select(n=>n.Value),
                        action.CanStart,()=>action);
                }
            if (component is FiremakingActionComponent fires)
                foreach (var recipe in fires.ActiveRecipes.Values) {
                    var s = recipe.Stats;
                    double fuel=s.ItemCost.Values.Sum(n=>n.Value.Quantity*Price(n.Value.Item))*(1-Math.Clamp(s.PreservationChance.Total.Value,0,1));
                    double output=s.ProductChances.Values.Sum(n=>n.Value.Quantity*Math.Clamp(n.Value.Chance,0,1)*Price(n.Value.Item));
                    Inspect(recipe.DisplayName.Text, recipe.Category, recipe.Requirements, recipe.DisplayRequirements,
                        s.Experience, s.Interval.Value / 1000.0, s.ItemCost.Values.Select(n => n.Value), s.CurrencyCost.Values.Select(n => n.Value),
                        () => fires.CanCreateRecipe(recipe), () => ActionStep.For(fires,recipe),s.PreservationChance.Total.Value,output-fuel);
                }
            // After the final recipe unlock, keep training toward the skill cap.
            if (goals.Count==0 && xp.Level<xp.LevelCap && options.Count>0)
                goals.Add(new(xp.Level+1,new RoutePlanner.Recipe("Level "+(xp.Level+1),0,0,new())));
            foreach (var target in goals.GroupBy(g => g.Level).OrderBy(g => g.Key).Take(1))
            {
                double gap = xp.Table.GetXpForLevel(target.Key) - xp.Xp;
                double Score(RoutePlanner.Route option)
                {
                    double supply=EstimateSupply(option);
                    return RuntimeState.Options.Priority=="Progression" && component is FiremakingActionComponent
                        ?supply+RoutePlanner.ProgressionValueSeconds(option.Seconds,option.Runs*firemakingValue[option.Train],BankSales.GoldPerSecond)
                        :supply;
                }
                var route = RoutePlanner.Best(part.LocalId,gap,target.ToList(),options,wallet,Score);
                if (route == null) continue;

                long Stock(string id) {
                    var currencies=game.Data.GetDataRegistryOutput<Currency>();
                    if(currencies.TryGetObjectById(id,out var currency)) return RuntimeState.Spendable(bank.Wallet.GetQuantity(currency),currency.LocalId);
                    return InventoryReservations.UsableStock(bank,id);
                }
                var execution=new GoalRunner.Goal(part.LocalId+" "+target.Key,
                    () => xp.Level>=target.Key,
                    () => checked((int)Math.Ceiling((xp.Table.GetXpForLevel(target.Key)-xp.Xp)/route.Train.Xp)),
                    route.Train.Cost, Stock,
                    id => RuntimeState.Options.BlocksConsumption(id) || bank.Inventory.Stacks.Any(v=>v.Item.Id==id && v.IsLocked),
                    id => Gathering.Find(game,id), steps[route.Train],
                    () => !game.ActionManager.ActiveActions.Any()) { PlanSupply=runs=>supplyBook.Value.PlanUsableBatch(route.Train.Cost,runs,Stock,out var phase)?phase:default };
                string detail=route.Missing.Count>0 ? "Gather or craft: " + string.Join(", ",route.Missing.Select(c=>$"{c.Value:N0} {names[c.Key]}"))
                    : "Unlock: "+route.Goal.Recipe.Name;
                double supplySeconds=EstimateSupply(route);
                if(component is FiremakingActionComponent) {
                    var yields=execution.Train.Outputs.Select(i=>i.DisplayName.GetPluralText(2)).Distinct().ToArray();
                    var alternatives=options.Where(o=>o!=route.Train).Select(o=>
                        (o.Name,Route:RoutePlanner.Best(part.LocalId,gap,target.ToList(),new[]{o},wallet,Score)))
                        .Select(o=>o.Route==null?o.Name+": no fuel route":o.Name+": "+GoalRunner.Duration(o.Route.Seconds+EstimateSupply(o.Route))+
                            $", {firemakingValue[o.Route.Train]:+0.0;-0.0;0.0} GP fuel/output value per burn").Take(4);
                    execution=execution with {Decision=string.Join("\n",new[]{
                        "Best Firemaking route: "+route.Train.Name+" in "+GoalRunner.Duration(route.Seconds+supplySeconds),
                        "Fuel preparation: "+GoalRunner.Duration(supplySeconds),
                        "Byproducts: "+(yields.Length==0?"none":string.Join(", ",yields)),
                        $"Fuel/output value: {firemakingValue[route.Train]:+0.0;-0.0;0.0} GP per burn (estimated)"
                    }.Concat(alternatives).Concat(firemakingBlocked.Take(3)))};
                }
                candidates.Add(new(part.LocalId,target.Key,route.Train.Name,route.Seconds,execution) {
                    Detail=detail,NeedsSupplies=route.Missing.Count>0,ExactCycles=gap/route.Train.Xp,
                    XpMultiplier=xpMultipliers[route.Train],SupplySeconds=supplySeconds,CurrentPreservation=preservation[route.Train] });
            }
        }
        candidates.AddRange(HarvestSkills.Goals(game));
        candidates.AddRange(FoodSkills.Goals(game,AvailableRoute));
        candidates.AddRange(SpecialSkills.Goals(game,AvailableRoute));
        return candidates;
    }
}
