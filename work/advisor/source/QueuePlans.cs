using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Shop;

internal static class QueuePlans
{
    internal const string TelescopeGroup="Telescope upgrades";

    internal static string ActivityKey(GamesByMalcs.Melvor2.Entities.GameEntity entity,MasteryPlanner.Route route)
        =>entity.Id+"|"+(route.Step.SourceId??route.Step.Name);

    internal static Item FindItem(Game game,string target)=>game.Data.GetDataRegistryOutput<Item>().GetAllObjects()
        .FirstOrDefault(i=>WorkspacePlanner.Matches(target,i.Id,i.DisplayName.GetPluralText(1)) ||
            WorkspacePlanner.Matches(target,i.Id,i.DisplayName.GetPluralText(2)));

    internal static ShopPurchase[] Purchases(Game game,string target)
    {
        if(!game.Entities.TryGetObjectById("MelvorBase:Shop",out var entity) || entity is not ShopEntity shop)
            return Array.Empty<ShopPurchase>();
        return game.Data.GetDataRegistryOutput<ShopPurchase>().GetAllObjects()
            .Where(p=>p.IsUpgrade && p.DefaultBuyLimit==1 && !shop.Shop.IsPurchased(p) &&
                (target==TelescopeGroup?p.DisplayName.Text.Contains("Telescope",StringComparison.OrdinalIgnoreCase):
                 WorkspacePlanner.Matches(target,p.Id,p.DisplayName.Text))).ToArray();
    }

    internal static Dictionary<string,long> ItemCosts(IEnumerable<ShopPurchase> purchases)
        =>purchases.SelectMany(p=>p.Costs.Items).GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity));

    internal static long Acquired(Game game,string target)
    {
        var item=FindItem(game,target);
        if(item==null)return -1;
        return (long)game.Data.GetDataRegistryOutput<ItemStatistic>().GetAllObjects().Where(stat=>
            stat.LocalId.EndsWith("ItemGained",StringComparison.Ordinal) && SkillAdvisor.SkillNames.Any(skill=>stat.LocalId==skill+"ItemGained"))
            .Sum(stat=>stat.GetValue(item));
    }

    internal static string Preview(Game game,BankEntity bank,IEnumerable<GoalWorkspace.Entry> entries)
    {
        var book=new SupplyChain.Book(game,bank,allowTraining:true,trace:true);
        var delta=new Dictionary<string,long>();
        var held=new Dictionary<string,long>();
        var money=new Dictionary<Currency,long>();
        var bought=new HashSet<string>(StringComparer.Ordinal);
        var quoted=new HashSet<string>(StringComparer.Ordinal);
        long Stock(string id)=>Math.Max(0,book.Stock(id)+delta.GetValueOrDefault(id)-held.GetValueOrDefault(id));
        var lines=new List<string>();
        double total=0;
        foreach(var entry in entries.Take(GoalWorkspace.MaxEntries)) {
            lines.Add(entry.ToString());
            bool purchase=entry.Kind is "Purchase" or "Upgrade materials";
            bool materialsOnly=entry.Kind=="Upgrade materials";
            var purchases=purchase?Purchases(game,entry.Target).Where(p=>!bought.Contains(p.Id)).ToArray():Array.Empty<ShopPurchase>();
            var costs=ItemCosts(purchases);
            if(purchase && purchases.Length==0) {lines.Add("  No matching unowned upgrade remains.");continue;}
            if(entry.Kind is "Item stock" or "Gather more" && FindItem(game,entry.Target) is { } item) {
                long alreadyHeld=held.GetValueOrDefault(item.Id);
                long needs=entry.Kind=="Gather more"?entry.Quantity:Math.Max(0,entry.Quantity-alreadyHeld);
                if(entry.Kind=="Item stock" && alreadyHeld>0)
                    lines.Add($"  {Math.Min(alreadyHeld,entry.Quantity):N0} already covered by an earlier stockpile goal.");
                costs[item.Id]=entry.Kind=="Gather more"?checked(Stock(item.Id)+needs):needs;
            }
            if(purchase)
                foreach(var c in purchases.Where(p=>quoted.Add(p.Id)).SelectMany(p=>p.Costs.Currencies).GroupBy(c=>c.Currency))
                    money[c.Key]=checked(money.GetValueOrDefault(c.Key)+c.Sum(v=>v.Quantity));
            if(costs.Count==0 && !purchase) {
                var plan=WorkspacePlanner.Plan(game,bank,entry,false,null);
                lines.Add("  "+plan.Message);
                if(plan.NextStep!=null)lines.Add("  "+plan.NextStep);
                continue;
            }
            if(purchase && !materialsOnly) {
                foreach(var pending in purchases) {
                    var blockers=new[]{pending.Requirements,pending.DisplayRequirements}.Where(g=>g?.AreMet==false)
                        .SelectMany(g=>g.Conditions).Where(c=>!c.IsMet)
                        .Select(c=>System.Text.RegularExpressions.Regex.Replace(c.GetTaskDescription(false,false),
                            @"\[img[^\]]*\].*?\[/img\]|\[[^\]]*\]","").Trim());
                    foreach(string blocker in blockers.Distinct())
                        lines.Add("  "+pending.DisplayName.Text+" requires "+blocker);
                }
            }
            if(entry.Condition.Length>0)
                lines.Add($"  Condition: {entry.Condition} {entry.ConditionTarget} {entry.ConditionAmount:N0}; {(entry.SkipIfFalse?"skip":"wait")} if false.");
            foreach(var pair in costs)
                lines.Add($"  {Name(pair.Key)}: {pair.Value:N0} required, {Math.Min(pair.Value,Stock(pair.Key)):N0} available");
            bool reachable=book.Project(costs,Stock,out var phases,out var gates,out var changes);
            foreach(var gate in gates.Distinct())
                lines.Add($"  Unlock prerequisite: {gate.Component.Entity.LocalId} level {gate.Level}");
            foreach(var phase in phases) {
                bool later=materialsOnly && !phase.Gathering;
                lines.Add($"  {(later?"Later: ":"")}{phase.Step.Name} for {phase.Quantity:N0} {Name(phase.Item)} ({GoalRunner.Duration(phase.Seconds)})");
                if(!later)total+=phase.Seconds;
            }
            if(!reachable) {
                foreach(var pair in costs.Where(c=>Stock(c.Key)+changes.GetValueOrDefault(c.Key)+c.Value<c.Value))
                    lines.Add("  "+book.DescribeMissing(pair.Key,pair.Value,Stock).Reason);
                lines.Add("  The full route is blocked. Estimates stop here.");
                break;
            }
            if(materialsOnly) {
                foreach(var phase in phases.Where(p=>p.Gathering))
                    delta[phase.Item]=checked(delta.GetValueOrDefault(phase.Item)+phase.Quantity);
                lines.Add("  Crafting and purchases are left for later.");
            } else {
                foreach(var change in changes)
                    delta[change.Key]=checked(delta.GetValueOrDefault(change.Key)+change.Value);
                foreach(var p in purchases)bought.Add(p.Id);
                if(!purchase)
                    foreach(var pair in costs) {
                        delta[pair.Key]=checked(delta.GetValueOrDefault(pair.Key)+pair.Value);
                        held[pair.Key]=checked(held.GetValueOrDefault(pair.Key)+
                            (entry.Kind=="Gather more"?entry.Quantity:pair.Value));
                    }
                if(phases.Count==0)lines.Add("  Materials are already available.");
            }
        }
        foreach(var pair in money) {
            long available=RuntimeState.Spendable(bank.Wallet.GetQuantity(pair.Key),pair.Key.LocalId);
            lines.Add($"{pair.Key.DisplayName.Text}: {pair.Value:N0} required, {Math.Max(0,pair.Value-available):N0} short");
        }
        lines.Add("Modeled gathering and crafting time: "+GoalRunner.Duration(total));
        return string.Join("\n",lines);
        string Name(string id)=>game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(id,out var item)?item.DisplayName.GetPluralText(2):id;
    }
}
