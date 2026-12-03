using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Woodcutting;
using GamesByMalcs.Melvor2.GameMenus.Pages;
using GamesByMalcs.Melvor2.Data.Items;

internal static class Gathering
{
    internal static LevelCondition[] LevelGates(Game game,string itemId)
    {
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        LevelCondition[] For(string skill, ConditionGroup requirements, ConditionGroup display,
            ConditionGroup categoryRequirements, ConditionGroup categoryDisplay)
        {
            if(!pages.TryGetObjectById(skill,out var page)) return null;
            return SupplyChain.LevelGates(page.Requirements,page.DisplayRequirements,requirements,display,
                categoryRequirements,categoryDisplay);
        }
        if(game.Entities.TryGetObjectById("MelvorBase:Woodcutting",out var wood) && wood is WoodcuttingEntity cutting)
            foreach(var tree in cutting.Action.Trees.Values)
            {
                var recipe=tree.Recipe;
                if(recipe.Product.Item.Id!=itemId || tree.Stats.ProductQuantity.Value<=0) continue;
                var gates=For(cutting.Id,recipe.Requirements,recipe.DisplayRequirements,
                    recipe.Category?.Requirements,recipe.Category?.DisplayRequirements);
                if(gates is {Length:>0}) return gates;
            }
        if(game.Entities.TryGetObjectById("MelvorBase:Mining",out var mine) && mine is MiningEntity mining)
            foreach(var rock in mining.Action.Rocks.Values)
            {
                var recipe=rock.Recipe;
                if(recipe.Product.Item.Id!=itemId || rock.Stats.ProductQuantity.Value<=0) continue;
                var gates=For(mining.Id,recipe.Requirements,recipe.DisplayRequirements,
                    recipe.Category?.Requirements,recipe.Category?.DisplayRequirements);
                if(gates is {Length:>0}) return gates;
            }
        return null;
    }

    // Use a guaranteed main product. Rare drops cannot establish a reliable supply route.
    internal static ActionStep Find(Game game,string itemId)=> DirectSources(game,itemId).FirstOrDefault();

    internal static IEnumerable<ActionStep> DirectSources(Game game,string itemId) =>
        Sources(game,itemId).Select(source=>source.Step).OrderBy(step=>step.SecondsPerItem);

    internal static IEnumerable<BankSales.Activity> SideIncome(Game game) =>
        Sources(game,null,true).Where(source=>source.Drops.Count>1);

    internal static IEnumerable<BankSales.Activity> DirectIncome(Game game) => Sources(game,null);

    internal static ActionStep FindByproduct(BankEntity bank,string itemId,IEnumerable<BankSales.Activity> sources,Func<ActionStep,bool> available=null)
    {
        if(!HasRoom(bank,itemId) || RuntimeState.Options.BlocksConsumption(itemId)) return null;
        var best=sources.Where(source=>available?.Invoke(source.Step)!=false).Select(source=>(source.Step,Rate:source.Drops
                .Where(drop=>drop.Key.Id==itemId).Sum(drop=>drop.Value)))
            .Where(source=>source.Rate>0 && double.IsFinite(source.Rate) && source.Step.CanStart())
            .OrderByDescending(source=>source.Rate).FirstOrDefault();
        if(best.Step==null) return null;
        var step=best.Step;
        bool CanCollect()=>HasRoom(bank,itemId) && !RuntimeState.Options.BlocksConsumption(itemId);
        return new ActionStep(step.Name,()=>CanCollect() && step.CanStart(),
            ()=>{ if(CanCollect()) step.Start(); },step.IsRunning,step.Stop,
            ()=>CanCollect() && step.CanContinue()) {
            StopVersion=step.StopVersion,WatchDrops=step.WatchDrops,SecondsPerItem=1/best.Rate,SourceSkill=step.SourceSkill,SourceId=step.SourceId,Outputs=step.Outputs
        };
    }

    static bool HasRoom(BankEntity bank,string id)
    {
        var existing=bank.Inventory.Stacks.Where(stack=>stack.Item.Id==id).ToList();
        return !existing.Any(stack=>stack.IsLocked) &&
            (existing.Count>0 || bank.Inventory.StackCount<bank.Inventory.MaxStacks);
    }

    internal static IEnumerable<BankSales.Activity> Sources(Game game,string itemId,bool includeExtras=false,bool includeLocked=false)
    {
        if (!game.Entities.TryGetObjectById("MelvorBase:Bank", out var entity) || entity is not BankEntity bank)
            yield break;

        bool SkillAvailable(string id)
        {
            var pages = game.Data.GetDataRegistryOutput<SkillNavigationOption>();
            return pages.TryGetObjectById(id, out var page) && (page.Requirements?.AreMet != false) && (page.DisplayRequirements?.AreMet != false);
        }

        if (itemId!=null && !HasRoom(bank,itemId)) yield break;

        if (game.Entities.TryGetObjectById("MelvorBase:Woodcutting", out var woodEntity) &&
            woodEntity is WoodcuttingEntity wood && (includeLocked || SkillAvailable(wood.Id)))
        {
            var action = wood.Action;
            foreach (var tree in action.Trees.Values)
            {
                var recipe = tree.Recipe;
                var product=recipe.Product.Item;
                if ((itemId!=null && product.Id!=itemId) || tree.Stats.ProductQuantity.Value<=0) continue;
                bool Eligible() => !tree.IsHidden && (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
                    && (recipe.Category.Requirements?.AreMet != false) && (recipe.Category.DisplayRequirements?.AreMet != false)
                    && SkillAvailable(wood.Id) && HasRoom(bank,product.Id);
                if (!includeLocked && !Eligible()) continue;
                bool Running() => action.IsStarted && ReferenceEquals(action.CuttingTree, tree);
                var stats=tree.Stats;
                double hits=HarvestSkills.TreeHits(stats.MaxHealth.Value,stats.InstantCutChance.Total.Value,
                    stats.WeakSpotChance.Total.Value,stats.DoubleDamageChance.Total.Value);
                var step=new ActionStep(recipe.DisplayName.Text, Eligible,
                    () => { if (!Running() && Eligible()) action.SelectTree(tree); }, Running,
                    () => { if (Running()) action.TryStop(); }, Eligible) {
                        StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SecondsPerItem=hits*stats.Interval.Value/1000/stats.ProductQuantity.Value/(1+Math.Clamp(stats.DoublingChance.Total.Value,0,1)),
                        SourceSkill="Woodcutting", SourceId="woodcutting:"+recipe.Id,DoublingChance=Math.Clamp(stats.DoublingChance.Total.Value,0,1)
                        ,Outputs=new[]{product}.Concat(stats.OnHitItemChances.Values.Concat(stats.OnCutItemChances.Values)
                            .Select(n=>n.Value).Where(n=>n.Chance>0).Select(n=>n.Item)).Distinct().ToArray()
                    };
                if(!(step.SecondsPerItem>0) || !double.IsFinite(step.SecondsPerItem)) continue;
                var drops=new Dictionary<Item,double> { [product]=1/step.SecondsPerItem };
                if(includeExtras) {
                    AddDrops(drops,stats.OnHitItemChances.Values.Select(n=>n.Value),1000/stats.Interval.Value);
                    AddDrops(drops,stats.OnCutItemChances.Values.Select(n=>n.Value),1000/(hits*stats.Interval.Value));
                }
                yield return new(step.SourceId,step,drops,0,0);
            }
        }

        if (game.Entities.TryGetObjectById("MelvorBase:Mining", out var mineEntity) &&
            mineEntity is MiningEntity mining && (includeLocked || SkillAvailable(mining.Id)))
        {
            var action = mining.Action;
            foreach (var rock in action.Rocks.Values)
            {
                var recipe = rock.Recipe;
                var product=recipe.Product.Item;
                if ((itemId!=null && product.Id!=itemId) || rock.Stats.ProductQuantity.Value<=0) continue;
                bool Eligible() => !rock.IsHidden && (recipe.Requirements?.AreMet != false) && (recipe.DisplayRequirements?.AreMet != false)
                    && (recipe.Category.Requirements?.AreMet != false) && (recipe.Category.DisplayRequirements?.AreMet != false)
                    && SkillAvailable(mining.Id) && HasRoom(bank,product.Id);
                if (!includeLocked && !Eligible()) continue;
                bool Running() => action.IsStarted && ReferenceEquals(action.CurrentRock, rock);
                var stats=rock.Stats;
                double chance=Math.Clamp(stats.RockBreakChance.Value,0,1);
                double cap=chance>0 ? Math.Max(1,Math.Ceiling((0.9999-stats.MinimumProspecting.Value)/chance)) : double.PositiveInfinity;
                double hits=chance>0 ? (1-Math.Pow(1-chance,cap))/chance : double.PositiveInfinity;
                var step=new ActionStep(recipe.DisplayName.Text, Eligible,
                    () => { if (!Running() && Eligible()) action.SelectRock(rock); }, Running,
                    () => { if (Running()) action.TryStop(); }, Eligible) {
                        StopVersion=ActionStep.Watch(action),WatchDrops=ActionStep.Drops(action),SecondsPerItem=hits*stats.Interval.Value/1000/stats.ProductQuantity.Value/(1+Math.Clamp(stats.DoublingChance.Total.Value,0,1)),
                        SourceSkill="Mining", SourceId="mining:"+recipe.Id,DoublingChance=Math.Clamp(stats.DoublingChance.Total.Value,0,1)
                        ,Outputs=new[]{product}.Concat(stats.OnHitItemChances.Values.Select(n=>n.Value)
                            .Where(n=>n.Chance>0).Select(n=>n.Item)).Distinct().ToArray()
                    };
                if(!(step.SecondsPerItem>0) || !double.IsFinite(step.SecondsPerItem)) continue;
                var drops=new Dictionary<Item,double> { [product]=1/step.SecondsPerItem };
                if(includeExtras) AddDrops(drops,stats.OnHitItemChances.Values.Select(n=>n.Value),1000/stats.Interval.Value);
                yield return new(step.SourceId,step,drops,0,0);
            }
        }
    }

    static void AddDrops(Dictionary<Item,double> drops,IEnumerable<ItemQuantityChance> outputs,double events)
    {
        foreach(var output in outputs.Where(o=>o.Chance>0 && o.Quantity>0))
            drops[output.Item]=drops.GetValueOrDefault(output.Item)+output.Quantity*Math.Clamp(output.Chance,0,1)*events;
    }
}
