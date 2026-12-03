using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Components.Shop;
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
                (target==TelescopeGroup?p.LocalId.EndsWith("Telescope",StringComparison.Ordinal):
                 WorkspacePlanner.Matches(target,p.Id,p.DisplayName.Text))).ToArray();
    }

    internal static IEnumerable<ShopPurchase> PurchasePath(Game game,IEnumerable<ShopPurchase> targets)
    {
        if(!game.Entities.TryGetObjectById("MelvorBase:Shop",out var entity) || entity is not ShopEntity shop) yield break;
        var visited=new HashSet<string>(StringComparer.Ordinal);
        foreach(var target in targets)
            foreach(var purchase in Visit(target,0))yield return purchase;

        IEnumerable<ShopPurchase> Visit(ShopPurchase purchase,int depth) {
            if(depth>=32 || !purchase.IsUpgrade || purchase.DefaultBuyLimit!=1 || shop.Shop.IsPurchased(purchase) || !visited.Add(purchase.Id))yield break;
            foreach(var group in new[]{purchase.Requirements,purchase.DisplayRequirements}.Where(g=>g?.AreMet==false && !g.Conditions.Any(c=>c.IsOr)))
                foreach(var dependency in group.Conditions.OfType<ShopPurchaseCondition>().Where(c=>!c.IsMet && c.Amount==1))
                    foreach(var next in Visit(dependency.ShopPurchase,depth+1))yield return next;
            yield return purchase;
        }
    }

    internal static Dictionary<string,long> ItemCosts(IEnumerable<ShopPurchase> purchases)
        =>purchases.SelectMany(p=>p.Costs.Items).GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity));

    internal static string Preview(Game game,BankEntity bank,string document,ISet<string> completed)
    {
        var settings=GoalWorkspace.ReadSettings(document);
        var entries=GoalWorkspace.Parse(document).AsEnumerable();
        if(entries.Any(e=>e.Id==settings.Start))entries=entries.SkipWhile(e=>e.Id!=settings.Start);
        var rows=entries.Where(e=>!completed.Contains(e.Id) && e.Id!=settings.Fallback).ToArray();
        var planner=new MasteryPlanner(game,bank,null,null,null,null,null);
        var currencies=game.Data.GetDataRegistryOutput<Currency>();
        var book=new SupplyChain.Book(game,bank,allowTraining:true,trace:true,projectDeferredInputs:true);
        var delta=new Dictionary<string,long>();
        var exemptOwners=new HashSet<string>(StringComparer.Ordinal);
        var projectedLevels=new Dictionary<string,int>(StringComparer.Ordinal);
        var money=new Dictionary<Currency,long>();
        var bought=new HashSet<string>(StringComparer.Ordinal);
        var quoted=new HashSet<string>(StringComparer.Ordinal);
        long Stock(string id)=>Math.Max(0,book.Stock(id)+delta.GetValueOrDefault(id)-InventoryReservations.ForConsumptionExcept(id,exemptOwners));
        var lines=new List<string>();
        double total=0;
        bool strict=GoalWorkspace.QueueOnly(document);
        lines.Add(strict?"Queue only: estimates for the next pass.":"Flexible queue: estimates in saved order.");
        if(settings.Repeat || settings.Next.Length>0 || settings.Fallback.Length>0)
            lines.Add("Repeat, chained queues and fallback work are outside this estimate.");
        bool Rule(string kind,string target,int amount,double seconds) => GoalWorkspace.RuleMet(kind,target,amount,
            (long)Math.Clamp(seconds*1000d,0,long.MaxValue-1024d),
            id=>FindItem(game,id) is { } item?bank.Inventory.GetQuantity(item)+delta.GetValueOrDefault(item.Id):null,
            id=>game.LeveledEntities.FirstOrDefault(e=>WorkspacePlanner.Matches(id,e.Id,e.LocalId)) is { } skill
                ?projectedLevels.GetValueOrDefault(skill.Id,skill.Experience.Level):null);
        for(int index=0;index<rows.Length;index++) {
            if(settings.Stop.Length>0 && Rule(settings.Stop,settings.StopTarget,settings.StopAmount,total)) {
                lines.Add("Queue-wide stop reached in this estimate.");break;
            }
            var entry=rows[index];
            lines.Add(entry.ToString());
            if(entry.Condition.Length>0 && !Rule(entry.Condition,entry.ConditionTarget,entry.ConditionAmount,0)) {
                lines.Add(entry.SkipIfFalse?"  Skipped: entry condition is false.":"  Waiting: entry condition is false.");
                if(strict && !entry.SkipIfFalse)break;
                continue;
            }
            if(entry.Stop.Length>0 && Rule(entry.Stop,entry.StopTarget,entry.StopAmount,0)) {
                lines.Add("  The early finish condition is already met.");continue;
            }
            using var allocations=new InventoryReservations(game,bank,entry,null,rows.Skip(index+1),null);
            bool purchase=entry.Kind is "Purchase" or "Upgrade materials";
            bool materialsOnly=entry.Kind=="Upgrade materials";
            var candidates=purchase?Purchases(game,entry.Target):Array.Empty<ShopPurchase>();
            var purchases=(materialsOnly?candidates:PurchasePath(game,candidates)).Where(p=>!bought.Contains(p.Id)).ToArray();
            exemptOwners.Clear();
            exemptOwners.UnionWith(bought);
            exemptOwners.UnionWith(purchases.Select(p=>p.Id));
            var costs=ItemCosts(purchases);
            bool stockGoal=entry.Kind is "Item stock" or "Gather more";
            string actionKey=entry.Kind=="Action count"?entry.Target:entry.Activity;
            MasteryPlanner.Route activity=null;
            long runs=0;
            long fullRuns=0;
            string activitySkill=null;
            if(actionKey.Length>0) {
                var owner=game.LeveledEntities.OfType<GamesByMalcs.Melvor2.Entities.GameEntity>()
                    .FirstOrDefault(e=>actionKey.StartsWith(e.Id+"|",StringComparison.Ordinal));
                activity=owner==null?null:planner.Routes(owner).FirstOrDefault(r=>ActivityKey(owner,r)==actionKey);
                if(activity!=null) {
                    activitySkill=owner.Id;
                    var xp=game.LeveledEntities.First(e=>e.Id==owner.Id).Experience;
                    if(entry.Kind=="Skill level" && (entry.Quantity>xp.LevelCap || activity.XpPerRun<=0)) {
                        lines.Add("  No reliable level estimate for this activity and target.");continue;
                    }
                    runs=entry.Kind=="Action count"?entry.Quantity:(long)Math.Max(0,Math.Ceiling((xp.Table.GetXpForLevel(entry.Quantity)-xp.Xp)/activity.XpPerRun));
                    fullRuns=runs;
                    if(entry.Stop=="Stock remaining" && FindItem(game,entry.StopTarget) is { } stopItem &&
                        activity.Costs?.TryGetValue(stopItem.Id,out long units)==true)
                        runs=GoalRunner.LimitDepletingBatch((int)Math.Min(int.MaxValue,runs),Stock(stopItem.Id),
                            bank.Inventory.GetQuantity(stopItem)+delta.GetValueOrDefault(stopItem.Id),entry.StopAmount,units);
                    if(settings.Stop=="Stock remaining" && FindItem(game,settings.StopTarget) is { } queueStopItem &&
                        activity.Costs?.TryGetValue(queueStopItem.Id,out long queueUnits)==true)
                        runs=GoalRunner.LimitDepletingBatch((int)Math.Min(int.MaxValue,runs),Stock(queueStopItem.Id),
                            bank.Inventory.GetQuantity(queueStopItem)+delta.GetValueOrDefault(queueStopItem.Id),settings.StopAmount,queueUnits);
                    if(entry.Stop=="Minutes" && activity.Seconds>0)runs=Math.Min(runs,(long)Math.Ceiling(entry.StopAmount*60d/activity.Seconds));
                    if(settings.Stop=="Minutes" && activity.Seconds>0)runs=Math.Min(runs,(long)Math.Ceiling(Math.Max(0,settings.StopAmount*60d-total)/activity.Seconds));
                    foreach(var cost in activity.Costs??new Dictionary<string,long>()) {
                        long quantity=checked(cost.Value*runs);
                        if(currencies.TryGetObjectById(cost.Key,out var currency)) money[currency]=checked(money.GetValueOrDefault(currency)+quantity);
                        else if(quantity>0)costs[cost.Key]=quantity;
                    }
                    if(activity.Gates.Any(g=>g?.AreMet==false))lines.Add("  Activity has unmet requirements. Unlock time is outside this estimate.");
                    lines.Add($"  Estimated {runs:N0} completions of {activity.Step.Name}.");
                }
            }
            if(purchase && purchases.Length==0) {lines.Add("  No matching unowned upgrade remains.");continue;}
            if(entry.Kind is "Item stock" or "Gather more" && FindItem(game,entry.Target) is { } item) {
                long totalStock=bank.Inventory.GetQuantity(item)+delta.GetValueOrDefault(item.Id);
                long additional=entry.Kind=="Gather more"?entry.Quantity:Math.Max(0,entry.Quantity-totalStock);
                if(additional>0)costs[item.Id]=checked(Stock(item.Id)+additional);
            }
            if(purchase)
                foreach(var c in purchases.Where(p=>quoted.Add(p.Id)).SelectMany(p=>p.Costs.Currencies).GroupBy(c=>c.Currency))
                    money[c.Key]=checked(money.GetValueOrDefault(c.Key)+c.Sum(v=>v.Quantity));
            if(costs.Count==0 && !purchase && activity==null && !stockGoal) {
                var plan=WorkspacePlanner.Plan(game,bank,entry,false,null);
                lines.Add("  "+plan.Message);
                if(plan.NextStep!=null)lines.Add("  "+plan.NextStep);
                if(!plan.Complete)lines.Add("  Later estimates exclude this goal's changes to inventory and unlocks.");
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
                bool later=materialsOnly && phase.Kind!=SupplyPhaseKind.Gather;
                string prefix=materialsOnly && phase.Kind==SupplyPhaseKind.Purchase?"Missing shop ingredient: ":later?"Later: ":"";
                lines.Add($"  {prefix}{phase.Label} for {phase.Quantity:N0} {Name(phase.Item)} ({GoalRunner.Duration(phase.Seconds)})");
                if(!later)total+=phase.Seconds;
            }
            if(!reachable || phases.Any(p=>p.Kind==SupplyPhaseKind.Funding) && !materialsOnly) {
                foreach(var pair in costs.Where(c=>Stock(c.Key)+changes.GetValueOrDefault(c.Key)+c.Value<c.Value))
                    lines.Add("  "+book.DescribeMissing(pair.Key,pair.Value,Stock).Reason);
                lines.Add("  The full route is blocked. Estimates stop here.");
                break;
            }
            if(materialsOnly) {
                foreach(var phase in phases.Where(p=>p.Kind==SupplyPhaseKind.Gather))
                    delta[phase.Item]=checked(delta.GetValueOrDefault(phase.Item)+phase.Quantity);
                lines.Add("  Crafting and purchases are left for later.");
            } else {
                foreach(var change in changes)
                    delta[change.Key]=checked(delta.GetValueOrDefault(change.Key)+change.Value);
                foreach(var p in purchases)bought.Add(p.Id);
                if(stockGoal)
                    foreach(var pair in costs)delta[pair.Key]=checked(delta.GetValueOrDefault(pair.Key)+pair.Value);
                if(activity!=null) {
                    total+=runs*activity.Seconds;
                    if(entry.Kind=="Skill level" && runs==fullRuns)projectedLevels[activitySkill]=entry.Quantity;
                    if(activity.Drops!=null)
                        foreach(var drop in activity.Drops)delta[drop.Key.Id]=checked(delta.GetValueOrDefault(drop.Key.Id)+(long)Math.Floor(drop.Value*runs));
                    lines.Add("  Output estimates use average yields.");
                }
                if(phases.Count==0)lines.Add("  Materials are already available.");
            }
        }
        foreach(var pair in money) {
            long available=RuntimeState.Spendable(bank.Wallet.GetQuantity(pair.Key),pair.Key.LocalId);
            lines.Add($"{pair.Key.DisplayName.Text}: {pair.Value:N0} required, {Math.Max(0,pair.Value-available):N0} short");
        }
        lines.Add("Modeled action, gathering and crafting time: "+GoalRunner.Duration(total));
        return string.Join("\n",lines);
        string Name(string id)=>game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(id,out var item)?item.DisplayName.GetPluralText(2):id;
    }
}
