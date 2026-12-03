using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data.Items;

internal static class BeastcraftingRewards
{
    internal static bool CanUse(ArtisanActionComponent component,ActiveArtisanRecipe recipe,AlternativeRewardMode mode)
    {
        if(mode==null && recipe.CurrentRewardMode==null) return true;
        if(component.Entity.LocalId!="Beastcrafting") return false;
        if(mode!=null && (!(mode is AstralOfferingsRewardMode or SacrificialAnvilRewardMode) ||
            mode.UnlockRequirements?.AreMet!=true || !mode.ShowAlternativeMode(recipe))) return false;
        if(recipe.CurrentRewardMode==mode) return true;
        return !RuntimeState.Options.LockLoadout && (mode!=null || recipe.CurrentRewardMode?.UnlockRequirements?.AreMet==true);
    }

    internal static IEnumerable<AlternativeRewardMode> Modes(ArtisanActionComponent component,ActiveArtisanRecipe recipe)
    {
        if(CanUse(component,recipe,null)) yield return null;
        if(component.Entity.LocalId!="Beastcrafting") yield break;
        foreach(var mode in component.Config.RewardModes)
            if(CanUse(component,recipe,mode)) yield return mode;
    }

    internal static double GoldPerCycle(ActiveArtisanRecipe recipe,AlternativeRewardMode mode)
    {
        if(mode is not SacrificialAnvilRewardMode anvil) return 0;
        double weight=anvil.CollectableWeight+anvil.BonusXpWeight+anvil.BonusSaleValueWeight;
        if(weight<=0) return 0;
        double bonus=anvil.BonusSaleValueWeight/weight;
        double multiplier=1+bonus*(anvil.BonusSaleValueMultiplier-1);
        double doubled=1+Math.Clamp(recipe.Stats.DoublingChance.Total.Value,0,1);
        return recipe.Stats.Products.Values.Select(n=>n.Value)
            .Where(p=>p.Item.SellsFor?.Currency?.LocalId=="GoldPieces")
            .Sum(p=>p.Quantity*Math.Clamp(p.Chance,0,1)*p.Item.SellsFor.Quantity*doubled*multiplier);
    }

    internal static IEnumerable<ItemQuantityChance> Products(ArtisanActionComponent component,ActiveArtisanRecipe recipe,
        AlternativeRewardMode mode)
    {
        int steps=Math.Max(1,recipe.Recipe.Steps);
        if(mode is AstralOfferingsRewardMode astral)
        {
            // The installed game rolls once per completed recipe. The roll probability accounts for its queued steps.
            double offering=RoutePlanner.AtLeastOne(.01,steps);
            int level=recipe.Requirements?.Conditions.OfType<LevelCondition>()
                .FirstOrDefault(condition=>condition.Component==component.Experience)?.Level??0;
            foreach(var item in astral.Rewards.Where(reward=>level>=reward.MinLevel && level<=reward.MaxLevel))
                yield return new ItemQuantityChance(offering,item.Item,item.Quantity);
            foreach(var output in recipe.Stats.Products.Values.Select(n=>n.Value))
                yield return new ItemQuantityChance((1-offering)*output.Chance,output.Item,output.Quantity);
        }
        else if(mode is SacrificialAnvilRewardMode anvil)
        {
            // Native regular products are converted to wallet income. Collectables are independent weighted rolls.
            var table=anvil.Collectables;
            double totalWeight=table.TotalWeight;
            double weight=anvil.CollectableWeight+anvil.BonusXpWeight+anvil.BonusSaleValueWeight;
            if(totalWeight<=0 || weight<=0) yield break;
            foreach(var drop in table.Items)
            {
                double trial=anvil.CollectableWeight/weight*drop.Weight/totalWeight;
                yield return new ItemQuantityChance(RoutePlanner.AtLeastOne(trial,steps),drop.Item,
                    Math.Max(1,(int)(((long)drop.MinQuantity+drop.MaxQuantity)/2)));
            }
        }
        else foreach(var output in recipe.Stats.Products.Values.Select(n=>n.Value)) yield return output;
    }
}
