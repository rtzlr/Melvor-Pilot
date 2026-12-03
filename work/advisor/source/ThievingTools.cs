using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.Toolbelt.Conditions;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Thieving.Triggers;

internal static class ThievingTools
{
    internal sealed record Loadout(Item Item, ToolbeltSlot Slot, int Quantity);

    internal static int Priority(ThievingRecipe recipe) => recipe.RecipeType?.LocalId switch {
        "Chest" or "Heist" => 2,
        "Stall" => 1,
        _ => 0
    };

    internal static ConditionGroup[] Gates(ThievingRecipe recipe) => new[]{
        recipe.Requirements,recipe.AccessRequirements,recipe.DisplayRequirements,
        recipe.Category?.Requirements,recipe.Category?.DisplayRequirements
    };

    internal static bool Protected(Item item) => RuntimeState.Options.Thieving &&
        item.Capabilities.TryGet<ToolbeltCapability>(out var gear) && gear.FitsInSlot?.LocalId=="ThievingTool";

    internal static bool Plan(ThievingEntity thief,BankEntity bank,ActiveThievingRecipe recipe,out Loadout loadout)
    {
        loadout=null;
        var data=recipe.Recipe;
        if(recipe.IsComplete) return false;
        var gates=Gates(data).Where(group=>group!=null).ToArray();
        bool ready=gates.All(group=>group.AreMet) && thief.Action.CanThieveRecipe(recipe);
        if(Priority(data)==0 || RuntimeState.Options.LockLoadout) return ready;
        var required=gates.SelectMany(g=>g.Conditions).OfType<ToolbeltItemEquippedCondition>().Select(g=>g.Item).ToHashSet();
        double best=double.NegativeInfinity;
        if(ready) {
            foreach(var definition in thief.Toolbelt.Config.ToolbeltSlots)
                if(thief.Toolbelt.TryGetActiveSlot(definition,out var slot) && slot.Equipped is { } equipped &&
                    required.Contains(equipped.Item) && (equipped.Toolbelt.ConsumesOn?.Count??0)==0)
                    best=113;
        }
        foreach(var stack in bank.Inventory.Stacks.Where(s=>!s.IsPlaceholder && s.Quantity>0).GroupBy(s=>s.Item))
        {
            var item=stack.Key;
            if(stack.Any(s=>s.IsLocked) || RuntimeState.Options.BlocksConsumption(item.Id) || !item.Capabilities.TryGet<ToolbeltCapability>(out var gear) ||
                gear.FitsInSlot==null || gear.Requirements?.AreMet==false) continue;
            bool gateItem=required.Contains(item);
            if(!gateItem && (required.Count>0 || gear.FitsInSlot.LocalId!="ThievingTool" || !UsefulFor(gear,data))) continue;
            var slots=thief.Toolbelt.GetAvailableSlotsForItem(item);
            bool alreadyEquipped=thief.Toolbelt.IsItemEquipped(item);
            foreach(var slot in slots.Where(s=>s.Slot.UnlockRequirements?.AreMet!=false &&
                (!alreadyEquipped || s.Equipped?.Item==item)))
            {
                long available=stack.Sum(s=>(long)s.Quantity)-InventoryReservations.ForConsumption(item.Id);
                if(available<=0)continue;
                int quantity=gear.CanEquipQuantity ? (int)Math.Min(int.MaxValue,available) : 1;
                if(gear.ConsumesOn?.Count>0)
                    quantity=Math.Max(0,Math.Min(quantity,RuntimeState.Options.ThievingToolLimit-
                        thief.Toolbelt.GetEquippedQuantity(item)));
                if(quantity==0) continue;
                if(!gates.All(group=>Projected(group,thief.Toolbelt,slot,item,quantity))) continue;
                // Prefer a reusable matching key. A compatible consumable is the fallback.
                double score=(gateItem?100:0)+(gear.ConsumesOn?.Count>0?0:10) +
                    (slot.Equipped?.Item==item?2:0)+(slot.Equipped==null?1:0);
                if(score<=best) continue;
                best=score;
                loadout=new(item,slot.Slot,alreadyEquipped && !gear.CanEquipQuantity ? 0 : quantity);
            }
        }
        return ready || loadout!=null;
    }

    static bool UsefulFor(ToolbeltCapability gear,ThievingRecipe target) =>
        gear.ConsumesOn?.OfType<ThievingActionPerformedTrigger>().Any(trigger=>
            (trigger.Recipe==null || trigger.Recipe==target) &&
            (trigger.RecipeType==null || trigger.RecipeType==target.RecipeType))==true ||
        gear.Bonuses?.Component?.Any(b=>b.LocalContext is ThievingActionModifierContext scope &&
            scope.Recipe==target && b.Condition?.IsMet!=false)==true;

    internal static double Success(ThievingEntity thief,ActiveThievingRecipe target,Loadout loadout)
    {
        if(loadout==null || thief.Toolbelt.IsItemEquipped(loadout.Item) ||
            !loadout.Item.Capabilities.TryGet<ToolbeltCapability>(out var gear))
            return Math.Clamp(thief.Action.GetSuccessChance(target),0,1);
        double bonus=Stealth(gear);
        if(thief.Toolbelt.TryGetActiveSlot(loadout.Slot,out var slot) && slot.Equipped is { } old)
            bonus-=Stealth(old.Toolbelt);
        var stats=target.Stats;
        // The native success formula uses (stealth + 100) / (perception + 100).
        double stealth=Math.Max(0,stats.Stealth.Value+bonus*(1+stats.PercentStealth.Total.Value));
        return Math.Clamp((100+stealth)/(100+stats.Perception.Value),0,1);

        double Stealth(ToolbeltCapability capability)=>capability.Bonuses?.Component?.Where(b=>
            b.Stat.Name=="FlatStealth" && b.Condition?.IsMet!=false &&
            b.LocalContext is ThievingActionModifierContext scope &&
            (scope.Component==null || scope.Component==thief.Action) &&
            (scope.Recipe==null || scope.Recipe==target.Recipe) &&
            (scope.RecipeType==null || scope.RecipeType==target.Recipe.RecipeType) &&
            (scope.Category==null || scope.Category==target.Recipe.Category)).Sum(b=>b.Value)??0;
    }

    static bool Projected(ConditionGroup group,ToolbeltComponent belt,IActiveToolbeltSlot slot,Item item,int quantity)
    {
        bool previousGroupMet=true;
        foreach(var condition in group.Conditions) {
            if(!condition.IsOr) {
                if(!previousGroupMet) return false;
                previousGroupMet=false;
            }
            if(condition is ToolbeltItemEquippedCondition requirement &&
                (requirement.Item==item || requirement.Item==slot.Equipped?.Item)) {
                long equipped=belt.GetEquippedQuantity(requirement.Item);
                if(requirement.Item==item)
                    equipped=slot.Equipped?.Item==item ? equipped+quantity : quantity;
                else equipped-=slot.Quantity;
                previousGroupMet|=equipped>=requirement.Quantity;
            } else previousGroupMet|=condition.IsMet;
        }
        return previousGroupMet;
    }

    internal static bool Equip(ThievingEntity thief,ActiveThievingRecipe target,Loadout loadout)
    {
        if(loadout?.Quantity>0)
            thief.ToolbeltEquipping.EquipItem(loadout.Item,loadout.Quantity,loadout.Slot);
        return thief.Action.CanThieveRecipe(target);
    }
}
