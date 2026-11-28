using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Shop;

internal sealed class InventoryReservations : IDisposable
{
    [ThreadStatic] static InventoryReservations current;
    readonly InventoryReservations previous;
    readonly Dictionary<string,(Item Item,long Quantity,string Reason)> held=new(StringComparer.OrdinalIgnoreCase);

    readonly Dictionary<string,long> stockTargets=new(StringComparer.OrdinalIgnoreCase);

    internal InventoryReservations(Game game,BankEntity bank,GoalWorkspace.Entry goal,string purchase)
        :this(game,bank,goal,purchase,Array.Empty<GoalWorkspace.Entry>(),null) { }

    internal InventoryReservations(Game game,BankEntity bank,GoalWorkspace.Entry goal,string purchase,
        IEnumerable<GoalWorkspace.Entry> pending,GoalRunner.Goal active)
    {
        previous=current;
        current=this;
        var items=game.Data.GetDataRegistryOutput<Item>();
        foreach(var cost in PassiveSkills.UpkeepInputs(game))
            Hold(cost.Item,cost.Quantity,"Passive upkeep");
        var work=pending.Prepend(goal).Where(e=>e!=null).DistinctBy(e=>e.Id).ToArray();
        foreach(var entry in work.Where(e=>e.Kind is "Item stock" or "Thieving loot")) {
            var item=items.GetAllObjects().FirstOrDefault(i=>WorkspacePlanner.Matches(entry.Target,i.Id,i.DisplayName.GetPluralText(1)) ||
                WorkspacePlanner.Matches(entry.Target,i.Id,i.DisplayName.GetPluralText(2)));
            if(item==null) continue;
            stockTargets[item.Id]=Math.Max(stockTargets.GetValueOrDefault(item.Id),entry.Quantity);
            Hold(item,entry.Quantity,"Queued stock target");
        }
        if(active!=null && active.Costs.Count>0) {
            int runs=Math.Clamp(active.Remaining(),1,RuntimeState.Options.CraftBatch);
            foreach(var cost in active.Costs)
                if(items.TryGetObjectById(cost.Key,out var item) && cost.Value<=long.MaxValue/runs)
                    Hold(item,cost.Value*runs,"In-flight batch");
        }
        foreach(var target in work.Where(e=>e.Kind=="Purchase").Select(e=>e.Target).Prepend(purchase)
            .Where(t=>!string.IsNullOrWhiteSpace(t)).Distinct()) {
            var p=game.Data.GetDataRegistryOutput<ShopPurchase>().GetAllObjects()
                .FirstOrDefault(p=>WorkspacePlanner.Matches(target,p.Id,p.DisplayName.Text));
            if(p!=null)
                foreach(var cost in p.Costs.Items.GroupBy(c=>c.Item))
                    Hold(cost.Key,cost.Sum(c=>(long)c.Quantity),p.DisplayName.Text);
        }
    }

    void Hold(Item item,long quantity,string reason)
    {
        if(quantity<=0) return;
        if(held.TryGetValue(item.Id,out var existing))
            held[item.Id]=(item,Math.Max(quantity,existing.Quantity),existing.Reason.Contains(reason)?existing.Reason:existing.Reason+", "+reason);
        else held[item.Id]=(item,quantity,reason);
    }

    internal static long Floor(string id)=>Math.Max(RuntimeState.Options.ReserveFor(id),
        HeldForWork(id));

    internal static long StockTarget(string id)=>current?.stockTargets.GetValueOrDefault(id)??0;

    internal static long HeldForWork(string id)=>current!=null && current.held.TryGetValue(id,out var entry)?entry.Quantity:0;

    internal string Describe(BankEntity bank)
    {
        var protectedItems=bank.Inventory.Stacks.Where(s=>!s.IsPlaceholder && (s.IsLocked || RuntimeState.Options.BlocksSale(s.Item.Id)))
            .GroupBy(s=>s.Item).Take(12).Select(g=>$"{g.Key.DisplayName.GetPluralText(1)} • {g.Sum(s=>(long)s.Quantity):N0} protected by you");
        var budget=held.Values.Take(15).Select(r=>{
            long stock=bank.Inventory.GetQuantity(r.Item), locked=Math.Min(stock,Floor(r.Item.Id));
            return $"{r.Item.DisplayName.GetPluralText(1)} • {locked:N0} reserved, {stock-locked:N0} available • {r.Reason}";
        });
        return string.Join("\t",budget.Concat(protectedItems));
    }

    public void Dispose()=>current=previous;
}
