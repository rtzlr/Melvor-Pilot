using System;
using System.Linq;
using GamesByMalcs.Melvor2.Components.MasteryGuild;
using GamesByMalcs.Melvor2.Components.Pets;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.Toolbelt.Triggers;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Components.ToolbeltEquipping;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Astrology.Conditions;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Farming.Goals;
using GamesByMalcs.Melvor2.Entities.Ranching;
using GamesByMalcs.Melvor2.Entities.Ranching.Goals;
using GamesByMalcs.Melvor2.Entities.Ranching.Statistics;
using GamesByMalcs.Melvor2.Entities.Ranching.Triggers;
using Result=WorkspacePlanner.Result;

internal sealed partial class MasteryPlanner
{
    Result Passive(GameEntity owner,ActiveMasteryGuildTask task)
    {
        bool petUnlock=task.ConditionGoal is PetUnlockedCondition;
        if(owner is FarmingEntity farming) {
            var harvest=task.Task.Goal as HarvestRecipeGoal;
            var item=(task.ConditionGoal as ItemStatisticCondition)?.Item;
            if(harvest==null && item==null && !petUnlock) return null;
            if(!RuntimeState.Options.Farming)
                return new("Farming upkeep is disabled.",NextStep:"Enable Farming upkeep in Preferences > Passive.");
            var crops=farming.Passive.ActiveCategories.Values.SelectMany(c=>c.Recipes)
                .Where(r=>harvest!=null ? Matches(harvest.Recipe,r) && Matches(harvest.Category,r.Category) &&
                    Matches(harvest.Subcategory,r.Subcategory) : petUnlock || r.Product.Item==item)
                .OrderBy(r=>new[]{r.Requirements,r.DisplayRequirements,r.Category.Requirements,r.Category.DisplayRequirements}
                    .Any(g=>g?.AreMet==false)).ThenBy(r=>r.BaseInterval).ToArray();
            Result waiting=null;
            foreach(var crop in crops) {
                var unmet=gate(new[]{crop.Requirements,crop.DisplayRequirements,crop.Category.Requirements,crop.Category.DisplayRequirements});
                if(unmet!=null) { waiting??=unmet; continue; }
                bool Available(GoalRunner.Goal goal)=>goal!=null && available?.Invoke(goal.RetryKey??goal.Name)!=false;
                var work=PassiveSkills.PrepareFocused(game,bank,Available,available,false,null,"Farming",requiredCrop:crop);
                if(work.Transaction!=null) return new(work.Transaction,PassiveProduct:crop.Product.Item,PassiveCrop:crop);
                if(work.Goal!=null) return new(work.Goal.Name,work.Goal,PassiveProduct:crop.Product.Item,PassiveCrop:crop);
                return new("Tend "+crop.DisplayName.Text+" and wait for harvest.",Background:true,
                    Seconds:crop.BaseInterval/1000d,PassiveProduct:crop.Product.Item,PassiveCrop:crop);
            }
            return waiting;
        }
        if(owner is RanchingEntity ranching) {
            var pet=task.Task.Goal as PetAnimalGoal;
            var condition=task.ConditionGoal as RanchingAnimalStatisticCondition;
            var item=(task.ConditionGoal as ItemStatisticCondition)?.Item;
            if(pet==null && condition==null && item==null && !petUnlock) return null;
            if(!RuntimeState.Options.Ranching)
                return new("Ranching upkeep is disabled.",NextStep:"Enable Ranching upkeep in Preferences > Passive.");
            var animals=Animals(ranching).Where(a=>pet!=null?Matches(pet.Animal,a.Recipe) && Matches(pet.Variant,a.CurrentVariant.Item1):
                condition!=null?condition.Animal==a.Recipe:petUnlock || a.Stats.Products.Values.Any(p=>p.Value.Item==item)).ToArray();
            if(pet!=null && animals.FirstOrDefault(a=>a.WantsPets) is { } ready)
                return new(PlannedTransaction.Propose("Pet "+ready.DisplayName.Text,()=>{
                    if(!ready.WantsPets) return null;
                    ready.Pet();
                    return "Petted "+ready.DisplayName.Text;
                },false));
            if(animals.Length>0 || pet is {Variant:not null} && Animals(ranching).Any(a=>Matches(pet.Animal,a.Recipe)))
                return new("Wait for Ranching animals to contribute progress.",Background:true,Seconds:600);
            return PrepareRanch(owner,condition?.Animal??pet?.Animal,item);
        }
        return null;
    }

    static System.Collections.Generic.IEnumerable<ActiveRanchingAnimal> Animals(RanchingEntity ranching)
        =>ranching.Passive.ActiveLand.Values.Where(l=>l.ActiveEnclosure!=null)
            .SelectMany(l=>l.ActiveEnclosure.ActiveAnimals);

    Result PrepareRanch(GameEntity owner,RanchingAnimal animal,GamesByMalcs.Melvor2.Data.Items.Item item=null,int count=1,bool sameEnclosure=true)
    {
        if(!RuntimeState.Options.BuyRanchAnimals)
            return new("The required Ranching animals are missing.",NextStep:"Buy the animals in Melvor or enable automatic animal purchases.");
        if(animal!=null && gate(new[]{animal.Requirements,animal.DisplayRequirements,animal.Category.Requirements,animal.Category.DisplayRequirements}) is { } needs)
            return needs;
        bool Available(GoalRunner.Goal goal)=>goal!=null && available?.Invoke(goal.RetryKey??goal.Name)!=false;
        var work=PassiveSkills.PrepareFocused(game,bank,Available,available,false,null,owner.LocalId,
            requiredAnimal:animal,requiredAnimalProduct:item,requiredAnimalCount:count,requireSameEnclosure:sameEnclosure);
        if(work.Transaction!=null) return new(work.Transaction);
        if(work.Goal!=null) return new(work.Goal.Name,work.Goal,Seconds:work.Goal.FundingSeconds>0?work.Goal.FundingSeconds:900);
        return new("No eligible enclosure or animal purchase for this task.",
            NextStep:"Check the Ranching enclosure, animal unlock requirements, and purchase preferences.");
    }

    Result PrepareTrigger(GameEntity owner,ActiveMasteryGuildTask task)
    {
        if(task.Task.TriggerGoal is SameAnimalCountTrigger herd)
            return PrepareRanch(owner,herd.Animal,count:herd.MinimumCount,sameEnclosure:herd.SameEnclosure);
        if(task.Task.TriggerGoal is ToolbeltItemEquippedTrigger tool)
            return gate(new[]{tool.Conditions}) ?? PlanTool(bank,tool.Component,tool.Item,1,stock,gate);
        return new("This task requires an equipment or game trigger.",
            NextStep:"Check the required equipment or event in the Mastery Guild.");
    }

    internal static Result PlanTool(GamesByMalcs.Melvor2.Entities.Bank.BankEntity bank,ToolbeltComponent belt,Item item,int quantity,
        Func<Item,long,Result> stock,Func<ConditionGroup[],Result> gate)
    {
        if(RuntimeState.Options.LockLoadout) return new("Toolbelt loadout is locked.",NextStep:"Equip the required tool or unlock the loadout in Preferences.");
        if(RuntimeState.Options.BlocksConsumption(item.Id) || bank.Inventory.Stacks.Any(s=>s.Item==item && s.IsLocked))
            return new("The required tool is protected.",NextStep:"Review its bank lock and item protection.");
        int missing=Math.Max(1,quantity-belt.GetEquippedQuantity(item));
        if(bank.Inventory.GetQuantity(item)<missing) return stock(item,missing);
        if(!item.Capabilities.TryGet<ToolbeltCapability>(out var capability)) return new("This item cannot be equipped in the toolbelt.");
        if(gate(new[]{capability.Requirements}) is { } equipGate) return equipGate;
        var slots=belt.GetAvailableSlotsForItem(item).Where(s=>s.Equipped==null || s.Equipped.Item==item).ToArray();
        var slot=slots.FirstOrDefault(s=>s.Slot.UnlockRequirements?.AreMet!=false);
        if(slot==null) {
            foreach(var candidate in slots)
                if(gate(new[]{candidate.Slot.UnlockRequirements}) is { } unlock && (unlock.Skill!=null || unlock.Goal!=null)) return unlock;
            return new("No empty toolbelt slot for "+item.DisplayName.GetPluralText(1)+".",NextStep:"Free a compatible toolbelt slot or equip the item in Melvor.");
        }
        var owner=belt.Entity;
        var equipper=owner.Components.Values.OfType<ToolbeltEquippingComponent>().FirstOrDefault();
        if(equipper==null) return new("The required tool cannot be equipped automatically for this skill.",
            NextStep:"Equip "+item.DisplayName.GetPluralText(1)+" in Melvor.");
        return new(PlannedTransaction.Propose("Equip "+item.DisplayName.GetPluralText(1),()=>{
            if(slot.Equipped?.Item!=null && slot.Equipped.Item!=item || RuntimeState.Options.LockLoadout ||
                bank.Inventory.GetQuantity(item)<missing || bank.Inventory.Stacks.Any(s=>s.Item==item && s.IsLocked)) return null;
            int before=belt.GetEquippedQuantity(item);
            equipper.EquipItem(item,missing,slot.Slot);
            return belt.GetEquippedQuantity(item)>before?"Equipped "+item.DisplayName.GetPluralText(1):null;
        },false));
    }

    Result SpecialCondition(GameEntity owner,ActiveMasteryGuildTask task)
    {
        if(task.ConditionGoal is AgilityTechniqueLevelCondition technique && technique.Technique.UnlockRequirements?.AreMet==false)
            return gate(new[]{technique.Technique.UnlockRequirements});
        if(owner is not AstrologyEntity astrology) return null;
        var major=task.ConditionGoal as MajorNodeUnlockCountCondition;
        var minor=task.ConditionGoal as MinorNodeUnlockCountCondition;
        var stat=task.ConditionGoal as ValueStatisticCondition;
        bool isMajor=major!=null || stat?.Statistic.LocalId.Contains("MajorNode",StringComparison.OrdinalIgnoreCase)==true;
        if(major==null && minor==null && stat?.Statistic.LocalId.Contains("Node",StringComparison.OrdinalIgnoreCase)!=true) return null;
        if(!RuntimeState.Options.Astrology) return new("Astrology node upgrades are disabled.",NextStep:"Enable Astrology detours in Preferences.");
        var constellation=major?.Constellation??minor?.Constellation;
        Result preparation=null;
        foreach(var active in astrology.Action.ActiveConstellations.Values.Where(a=>constellation==null || a.Constellation==constellation)) {
            var c=active.Constellation;
            if(gate(new[]{c.Requirements,c.DisplayRequirements,c.SecondaryRequirements,c.Category.Requirements,c.Category.DisplayRequirements}) is { } unmet) {
                preparation??=unmet;continue;
            }
            bool useMajor=isMajor && active.AvailableMajorNodeCount>active.MajorNodeUnlockCount;
            if(!useMajor && active.MinorNodeUnlockCount>=c.MinorNodes.Count) continue;
            bool Available()=>useMajor?active.AvailableMajorNodeCount>active.MajorNodeUnlockCount:
                active.AvailableMinorNodeCount>active.MinorNodeUnlockCount;
            var nodes=useMajor?c.MajorNodes:c.MinorNodes;
            foreach(var node in nodes.Where(n=>useMajor?!active.IsMajorNodeUnlocked(n):!active.IsMinorNodeUnlocked(n))) {
                if(gate(new[]{node.UnlockRequirements}) is { } nodeGate) { preparation??=nodeGate;continue; }
                if(Available()) return new(PlannedTransaction.Propose("Unlock "+node.DisplayName.Text,()=>{
                    if(!Available() || node.UnlockRequirements?.AreMet==false) return null;
                    bool done=useMajor?active.UnlockMajorNode(node):active.UnlockMinorNode(node);
                    return done?"Unlocked "+node.DisplayName.Text:null;
                },false));
                if(!useMajor && active.MinorNodeUnlockCount<c.MinorNodeUnlockKnowledge.Count) {
                    var route=Routes(owner).FirstOrDefault(r=>r.Recipe==active);
                    if(route!=null) {
                        double goal=c.MinorNodeUnlockKnowledge[active.MinorNodeUnlockCount];
                        return RouteTo(owner,task,route,()=>active.Knowledge,goal,
                            Math.Max(1,active.Stats.Knowledge.Value),"study "+c.DisplayName.Text,
                            phaseComplete:Available);
                    }
                }
            }
        }
        return preparation??new("No further Astrology nodes are available for this task.",
            NextStep:"Check the constellation's level, knowledge, and node requirements.");
    }
}
