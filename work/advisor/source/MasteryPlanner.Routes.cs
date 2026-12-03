using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.MasteryGuild;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Agility.Statistics;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Astrology.Statistics;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Cooking.Goals;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Herblore.Goals;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Hunting.Goals;
using GamesByMalcs.Melvor2.Entities.Hunting.Statistics;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Mining.Goals;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Thieving.Goals;
using GamesByMalcs.Melvor2.Entities.Woodcutting;
using GamesByMalcs.Melvor2.Entities.Woodcutting.Goals;

internal sealed partial class MasteryPlanner
{
    internal Route[] Routes(GameEntity owner)
    {
        if(!routes.TryGetValue(owner.Id,out var result))
            routes[owner.Id]=result=BuildRoutes(owner).ToArray();
        return result;
    }

    static Dictionary<string,long> Costs(IEnumerable<ItemQuantity> items,IEnumerable<CurrencyQuantity> currency)
        =>items.Select(i=>(i.Item.Id,Quantity:(long)i.Quantity)).Concat(currency.Select(c=>(c.Currency.Id,Quantity:(long)c.Quantity)))
            .Where(c=>c.Quantity>0).GroupBy(c=>c.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity));

    static Dictionary<Item,double> Yields(IEnumerable<ItemQuantityChance> drops)
        =>drops.Where(p=>p.Chance>0 && p.Quantity>0).GroupBy(p=>p.Item).ToDictionary(g=>g.Key,g=>g.Sum(p=>p.Quantity*p.Chance));

    IEnumerable<Route> BuildRoutes(GameEntity owner)
    {
        if(owner is WoodcuttingEntity || owner is MiningEntity) {
            foreach(var pick in Gathering.Sources(game,null,true,true).Where(p=>p.Step.SourceSkill==owner.LocalId)) {
                if(owner is WoodcuttingEntity wood) {
                    var tree=wood.Action.Trees.Values.First(t=>"woodcutting:"+t.Recipe.Id==pick.Step.SourceId);
                    var recipe=tree.Recipe;
                    var s=tree.Stats;
                    double hits=HarvestSkills.TreeHits(s.MaxHealth.Value,s.InstantCutChance.Total.Value,s.WeakSpotChance.Total.Value,s.DoubleDamageChance.Total.Value);
                    double seconds=hits*s.Interval.Value/1000;
                    yield return new(pick.Step,seconds,1,recipe,new[]{recipe.Requirements,recipe.DisplayRequirements,recipe.Category.Requirements,recipe.Category.DisplayRequirements},
                        Drops:pick.Drops.ToDictionary(v=>v.Key,v=>v.Value*seconds),SpecialRate:Math.Clamp(s.InstantCutChance.Total.Value*hits,0,1),XpPerRun:s.Experience.XpToAdd.Value);
                } else if(owner is MiningEntity mine) {
                    var rock=mine.Action.Rocks.Values.First(t=>"mining:"+t.Recipe.Id==pick.Step.SourceId);
                    var recipe=rock.Recipe;
                    var s=rock.Stats;
                    double seconds=pick.Step.SecondsPerItem*s.ProductQuantity.Value*(1+pick.Step.DoublingChance);
                    yield return new(pick.Step,seconds,1,recipe,new[]{recipe.Requirements,recipe.DisplayRequirements,recipe.Category.Requirements,recipe.Category.DisplayRequirements},
                        Drops:pick.Drops.ToDictionary(v=>v.Key,v=>v.Value*seconds),SpecialRate:Math.Clamp(s.RockBreakChance.Value,0,1),XpPerRun:s.Experience.XpToAdd.Value);
                }
            }
        }
        if(owner.Components.TryGetValue("Action",out var action) && action is ArtisanActionComponent artisan)
            foreach(var recipe in artisan.ActiveRecipes.Values)
                foreach(var mode in BeastcraftingRewards.Modes(artisan,recipe)) {
                    var s=recipe.Stats;
                    yield return new(ActionStep.For(artisan,recipe,mode),s.Interval.Value*Math.Max(1,s.Steps.Value)/1000d,s.Steps.Value,
                        recipe.Recipe,new[]{recipe.Requirements,recipe.DisplayRequirements,recipe.Category.Requirements,recipe.Category.DisplayRequirements},
                        Costs(s.ItemCost.Values.Select(n=>n.Value),s.CurrencyCost.Values.Select(n=>n.Value)),
                        Yields(BeastcraftingRewards.Products(artisan,recipe,mode)),Preservation:Math.Clamp(s.PreservationChance.Total.Value,0,1),
                        SpecialRate:Math.Clamp(s.SkipStepChance.Total.Value,0,1),XpPerRun:s.Experience.XpToAdd.Value);
                }
        if(action is FiremakingActionComponent fire)
            foreach(var recipe in fire.ActiveRecipes.Values) {
                var s=recipe.Stats;
                yield return new(ActionStep.For(fire,recipe),s.Interval.Value/1000d,1,recipe.Recipe,
                    new[]{recipe.Requirements,recipe.DisplayRequirements,recipe.Category.Requirements,recipe.Category.DisplayRequirements},
                    Costs(s.ItemCost.Values.Select(n=>n.Value),s.CurrencyCost.Values.Select(n=>n.Value)),
                    Yields(s.ProductChances.Values.Select(n=>n.Value)),Preservation:Math.Clamp(s.PreservationChance.Total.Value,0,1),
                    XpPerRun:s.Experience.XpToAdd.Value);
            }
        if(owner.LocalId is "Cooking" or "Fishing" or "Herblore") {
            foreach(var option in FoodSkills.Actions(game,bank,includeLocked:true).Where(o=>o.Skill==owner.LocalId)) {
                var drops=option.Step.Outputs.ToDictionary(i=>i,_=>1d);
                double preservation=0;
                if(owner is CookingEntity cooking) {
                    var data=cooking.Action.ActiveRecipes.Values.First(r=>r.Recipe==option.Recipe);
                    drops=Yields(data.Stats.Products.Values.Select(n=>n.Value));
                    preservation=data.Stats.PreservationChance.Total.Value;
                }
                if(owner is HerbloreEntity herbs) {
                    var data=herbs.Action.ActiveRecipes.Values.First(r=>r.Recipe==option.Recipe);
                    drops=Yields(data.Stats.Products.Values.Select(n=>n.Value));
                    preservation=data.Stats.PreservationChance.Total.Value;
                }
                if(owner is FishingEntity fish) {
                    var data=fish.Action.Recipes.Values.First(r=>r.Recipe==option.Recipe);
                    var recipe=data.Recipe;
                    drops=Yields(data.Stats.SpecialProductChances.Values.Select(n=>n.Value));
                    double weight=data.PriorityProduct==null?recipe.RandomProducts.TotalWeight:
                        recipe.RandomProducts.Items.Where(i=>i.Item==data.PriorityProduct).Sum(i=>(double)i.Weight);
                    if(weight>0)
                        foreach(var item in recipe.RandomProducts.Items.Where(i=>data.PriorityProduct==null || data.PriorityProduct==i.Item))
                            drops[item.Item]=drops.GetValueOrDefault(item.Item)+
                                item.Weight/weight*(item.MinQuantity+item.MaxQuantity)/2*data.Stats.FishChance.Value;
                }
                yield return new(option.Step,option.Seconds,1,option.Recipe,option.Gates,option.Costs,drops,Preservation:preservation,XpPerRun:option.Xp);
            }
        }
        if(owner is HuntingEntity hunter)
            foreach(bool bait in new[]{false,true})
            foreach(var option in SpecialSkills.Hunting(hunter,bank,withBait:bait)) {
                var animal=(ActiveHuntingAnimal)option.Target;
                var recipe=animal.Animal;
                var gates=new[]{recipe.Requirements,recipe.DisplayRequirements,recipe.Location.Requirements,recipe.Location.DisplayRequirements};
                var trap=animal.CompatibleTraps.FirstOrDefault(item=>!RuntimeState.Options.BlocksConsumption(item.Id) &&
                    !bank.Inventory.Stacks.Any(s=>s.Item==item && s.IsLocked) && bank.Inventory.GetQuantity(item)>0)
                    ?? animal.CompatibleTraps.FirstOrDefault(item=>!RuntimeState.Options.BlocksConsumption(item.Id) &&
                        !bank.Inventory.Stacks.Any(s=>s.Item==item && s.IsLocked));
                var costs=animal.TraplessEnabled || recipe.EnableTrapless && recipe.TraplessRequirements?.AreMet!=false || trap==null
                    ? new Dictionary<string,long>() : new(){{trap.Id,1}};
                if(bait || animal.UseBait && recipe.PreferredBait!=null) costs[recipe.PreferredBait.Id]=1;
                var drops=Yields(animal.Stats.Products.Values.Select(n=>n.Value).Concat(recipe.SurveyingProducts));
                yield return new(option.Step,option.CycleMs/1000,option.Success,animal,gates,costs,drops,option.NeedsResupply,Bait:bait || animal.UseBait);
            }
        if(owner is AstrologyEntity astrology)
            foreach(var option in SpecialSkills.Astrology(astrology)) {
                var active=(ActiveAstrologyConstellation)option.Target;
                var c=active.Constellation;
                yield return new(option.Step,option.CycleMs/1000,1,active,new[]{c.Requirements,c.DisplayRequirements,c.SecondaryRequirements,c.Category.Requirements,c.Category.DisplayRequirements});
            }
        if(owner is ThievingEntity thief && RuntimeState.Options.Thieving)
            foreach(var option in SpecialSkills.Thieving(thief,bank,includeLocked:true)) {
                var r=option.Theft.Recipe;
                yield return new(option.Step,option.CycleMs/1000,option.Success,r,ThievingTools.Gates(r));
            }
        if(owner is AgilityEntity agility && RuntimeState.Options.Agility)
            foreach(var course in agility.Action.Courses.Values) {
                var data=course.Course;
                foreach(var option in SpecialSkills.Agility(agility,bank,only:data))
                    yield return new(option.Step,option.CycleMs/1000,option.Success,(ActiveAgilityCoursePath)option.Target,
                        new[]{data.Requirements,data.DisplayRequirements,data.Location.Requirements,data.Location.DisplayRequirements},
                        data.EntryCost==null?null:Costs(data.EntryCost.Items,data.EntryCost.Currencies),
                        option.Step.Outputs.ToDictionary(i=>i,_=>option.Success));
            }
    }

    double Gain(ActiveMasteryGuildTask task,Route route)
    {
        double ItemRate(Item item)=>item==null?route.Drops?.Values.Sum()??0:route.Drops?.GetValueOrDefault(item)??0;
        double Value(Currency price,Item item)=>route.Drops?.Where(d=>Matches(item,d.Key) && d.Key.SellsFor?.Currency==price)
            .Sum(d=>bank.ItemSales.GetItemStats(d.Key).PricePerItem.Value*d.Value)??0;
        double Preserve(Item item)=>route.Preservation*(item==null?route.Costs?.Values.Sum()??0:route.Costs?.GetValueOrDefault(item.Id)??0);
        return task.Task.Goal switch {
            CutTreeGoal g when Matches(g.Recipe,route.Recipe)=>1,
            DamageTreeGoal g when Matches(g.Recipe,route.Recipe)=>route.PerRun,
            InstantCutGoal g when Matches(g.Recipe,route.Recipe)=>route.SpecialRate,
            MineRockGoal g when route.Recipe is MiningRecipe r && Matches(g.Category,r.Category) && Matches(g.Recipe,r)=>1,
            EarlyBreakGoal g when Matches(g.Recipe,route.Recipe)=>route.SpecialRate,
            FishRecipeGoal g when Matches(g.Recipe,route.Recipe)=>1,
            BurnRecipeGoal g when Matches(g.Recipe,route.Recipe)=>1,
            CookRecipeGoal g when route.Recipe is CookingRecipe r && Matches(g.Category,r.Category) &&
                Matches(g.Subcategory,r.Subcategory) && Matches(g.Recipe,r)=>1,
            PreserveCookingItemGoal g=>Preserve(g.Item),
            CreateRecipeGoal g when route.Recipe is ArtisanRecipe r && Matches(g.Category,r.Category) &&
                Matches(g.Subcategory,r.Subcategory) && Matches(g.Recipe,r)=>g.UseOutputQuantity?ItemRate(null):1,
            CreateRecipeGoalCategoryGoal g when route.Recipe is ArtisanRecipe r && r.GoalCategories.Contains(g.GoalCategory)=>1,
            CompleteStepGoal g when route.Recipe is ArtisanRecipe r && Matches(g.Category,r.Category) &&
                Matches(g.Subcategory,r.Subcategory) && Matches(g.Recipe,r)=>route.PerRun,
            PreserveItemGoal g=>Preserve(g.Item),
            SkipStepGoal g when Matches(g.Recipe,route.Recipe)=>route.PerRun*route.SpecialRate,
            BrewPotionCategoryGoal g when route.Recipe is HerbloreRecipe r && Matches(g.Category,r.Category) && Matches(g.Potency,r.Potency)=>1,
            BrewPotionGroupGoal g when route.Recipe is HerbloreRecipe r && Matches(g.PotionGroup,r.PotionGroup) && Matches(g.Potency,r.Potency)=>1,
            PreserveHerbloreItemGoal g=>Preserve(g.Item),
            PickpocketTargetTypeGoal g when route.Recipe is ThievingRecipe r && Matches(g.Location,r.Category) && Matches(g.TargetType,r.RecipeType)=>route.PerRun,
            TrapAnimalLocationGoal g when route.Recipe is ActiveHuntingAnimal r && Matches(g.Location,r.Animal.Location)=>route.PerRun,
            TrapAnimalGoal g when route.Recipe is ActiveHuntingAnimal r && Matches(g.Animal,r.Animal) &&
                MatchesHuntingSpecies(r,g.Species) && (!g.UsingBait || route.Bait)=>route.PerRun,
            GainItemGoal g=>ItemRate(g.Item),
            GainItemValueGoal g=>Value(g.Currency,g.Item),
            null=>task.ConditionGoal switch {
                GamesByMalcs.Melvor2.Components.Pets.PetUnlockedCondition=>0.0001,
                ItemStatisticCondition stat when stat.Statistic.LocalId.EndsWith("ItemGained",StringComparison.Ordinal)=>ItemRate(stat.Item),
                AgilityCourseStatisticCondition c when route.Recipe is ActiveAgilityCoursePath path && Equals(c.Course,path.Course.Course)=>route.PerRun,
                AgilityTechniqueLevelCondition c when route.Recipe is ActiveAgilityCoursePath path && path.Course.Course.GivesTechniqueXP &&
                    path.Path.Obstacles.Any(o=>o.Technique==c.Technique)=>route.PerRun*path.Path.Obstacles.Count(o=>o.Technique==c.Technique),
                AgilityNumTechniquesLevelCondition c when route.Recipe is ActiveAgilityCoursePath path && path.Course.Course.GivesTechniqueXP =>
                    route.PerRun*path.Path.Obstacles.Count(o=>o.Technique!=null &&
                        c.Component.ActiveTechniques.TryGetValue(o.Technique,out var active) && active.Experience.Level<c.Level),
                HuntingAnimalSpeciesStatisticCondition c when route.Recipe is ActiveHuntingAnimal r && MatchesHuntingSpecies(r,c.Species)=>route.PerRun,
                HuntingMaxLevelAnimalsCondition c when route.Recipe is ActiveHuntingAnimal r && r.JournalEntry.Experience.Level<c.Level=>route.PerRun,
                HuntingUniqueRareSpeciesFoundCondition or HuntingUniqueCollectablesFoundCondition when route.Recipe is ActiveHuntingAnimal=>route.PerRun,
                AstrologyEventStatisticCondition c when route.Recipe is ActiveAstrologyConstellation constellation && c.Event.Requirements?.AreMet!=false &&
                    (c.Event.IsMeta || constellation.Constellation.Events.Contains(c.Event))=>c.Event.Chance,
                _=>0
            },
            _=>0
        };
    }

    static Func<double> RouteProgress(GameEntity owner,ActiveMasteryGuildTask task,Route route)
    {
        return task.ConditionGoal switch {
            HuntingMaxLevelAnimalsCondition when route.Recipe is ActiveHuntingAnimal animal=>()=>animal.JournalEntry.Experience.Xp,
            AgilityTechniqueLevelCondition technique when technique.Component.ActiveTechniques.TryGetValue(technique.Technique,out var active)
                =>()=>active.Experience.Xp,
            AgilityNumTechniquesLevelCondition count=>()=>count.Component.ActiveTechniques.Values.Sum(t=>t.Experience.Xp),
            GamesByMalcs.Melvor2.Components.Pets.PetUnlockedCondition when owner.Components.Values.OfType<ExperienceComponent>().FirstOrDefault() is { } xp=>()=>xp.Xp,
            _=>null
        };
    }

    static bool MatchesHuntingSpecies(ActiveHuntingAnimal animal,HuntingAnimalSpecies species)
        =>species==null || animal.Animal.RareSpecies?.Items.Any(entry=>entry.Species==species)==true;
}
