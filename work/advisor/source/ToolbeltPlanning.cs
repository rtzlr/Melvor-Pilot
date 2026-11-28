using System;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.ToolbeltEquipping;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;

internal static class ToolbeltPlanning
{
    internal static string Equip(Game game,GoalRunner.Goal goal)
    {
        var options=RuntimeState.Options;
        string skill=goal.TrainingSkill??goal.Train?.SourceSkill;
        if(!options.AutoToolbelt || options.LockLoadout || skill==null || skill=="Thieving" ||
            game.ActionManager.ActiveActions.Any() ||
            !game.Entities.TryGetObjectById("MelvorBase:"+skill,out var owner) || owner is not GameEntity entity ||
            !game.Entities.TryGetObjectById("MelvorBase:Bank",out var storage) || storage is not BankEntity bank)
            return null;
        var equipping=entity.Components.Values.OfType<ToolbeltEquippingComponent>().FirstOrDefault();
        if(equipping==null) return null;
        var belt=equipping.Toolbelt;
        var best=(from stacks in bank.Inventory.Stacks.GroupBy(stack=>stack.Item)
            where stacks.All(stack=>!stack.IsLocked && !stack.IsPlaceholder) && stacks.Any(stack=>stack.Quantity>0)
            let item=stacks.Key
            where !options.BlocksConsumption(item.Id) && !belt.IsItemEquipped(item)
            let capability=item.Capabilities.TryGet<ToolbeltCapability>(out var gear)?gear:null
            where capability!=null && capability.FitsInSlot!=null && capability.Requirements?.AreMet!=false &&
                !(capability.ConsumesOn?.Count>0)
            let score=Score(capability)
            where score>0
            from slot in belt.GetAvailableSlotsForItem(item)
            where slot.Equipped==null && slot.Slot.UnlockRequirements?.AreMet!=false
            orderby score descending,item.Id
            select (Item:item,Slot:slot.Slot)).FirstOrDefault();
        if(best.Item==null) return null;
        equipping.EquipItem(best.Item,1,best.Slot);
        return belt.IsItemEquipped(best.Item) ? "Equipped "+best.Item.DisplayName.GetPluralText(1)+" for "+skill : null;
    }

    static double Score(ToolbeltCapability gear)
    {
        var bonuses=gear.Bonuses?.Component;
        if(bonuses==null) return 0;
        double score=0;
        foreach(var bonus in bonuses)
        {
            if(bonus.Condition?.IsMet==false) continue;
            string stat=bonus.Stat.Name;
            double value=stat.EndsWith("Interval",StringComparison.Ordinal) || stat.EndsWith("IngredientCost",StringComparison.Ordinal)
                ? -bonus.Value : bonus.Value;
            if(value<0) return 0;
            if(stat.EndsWith("Interval",StringComparison.Ordinal) || stat.EndsWith("XPGained",StringComparison.Ordinal) ||
                stat.EndsWith("PreservationChance",StringComparison.Ordinal) || stat.EndsWith("DoublingChance",StringComparison.Ordinal) ||
                stat.EndsWith("ProductQuantity",StringComparison.Ordinal))
                score+=Math.Min(.5,value*(bonus.Stat.IsPercent?1:.01));
        }
        return score;
    }
}
