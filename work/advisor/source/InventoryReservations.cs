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

    readonly Dictionary<string,Dictionary<string,long>> allocations=new(StringComparer.OrdinalIgnoreCase);
    internal const string BatchOwner="Active batch", PassiveOwner="Passive upkeep";
    string consumer, secondaryConsumer;

    internal static IDisposable Use(string owner,string extraOwner=null)=>current==null?null:new ConsumptionScope(current,owner,extraOwner);
    sealed class ConsumptionScope : IDisposable {
        readonly InventoryReservations ledger;
        readonly string previous, previousSecondary;
        internal ConsumptionScope(InventoryReservations ledger,string owner,string extraOwner) {
            this.ledger=ledger; previous=ledger.consumer; previousSecondary=ledger.secondaryConsumer;
            ledger.consumer=owner;ledger.secondaryConsumer=extraOwner;
        }
        public void Dispose() { ledger.consumer=previous;ledger.secondaryConsumer=previousSecondary; }
    }

    internal InventoryReservations(Game game,BankEntity bank,GoalWorkspace.Entry goal,string purchase)
        :this(game,bank,goal,purchase,Array.Empty<GoalWorkspace.Entry>(),null) { }

    internal InventoryReservations(Game game,BankEntity bank,GoalWorkspace.Entry goal,string purchase,
        IEnumerable<GoalWorkspace.Entry> pending,GoalRunner.Goal active)
    {
        previous=current;
        var items=game.Data.GetDataRegistryOutput<Item>();
        foreach(var cost in PassiveSkills.UpkeepInputs(game))
            Hold(cost.Item,cost.Quantity,PassiveOwner,PassiveOwner);
        var work=pending.Prepend(goal).Where(e=>e!=null).DistinctBy(e=>e.Id).ToArray();
        foreach(var entry in work.Where(e=>e.Kind is "Item stock" or "Thieving loot")) {
            var item=items.GetAllObjects().FirstOrDefault(i=>WorkspacePlanner.Matches(entry.Target,i.Id,i.DisplayName.GetPluralText(1)) ||
                WorkspacePlanner.Matches(entry.Target,i.Id,i.DisplayName.GetPluralText(2)));
            if(item==null) continue;
            Hold(item,entry.Quantity,"Queued stock target");
        }
        if(active!=null && active.Costs.Count>0) {
            int runs=Math.Clamp(active.Remaining(),1,RuntimeState.Options.CraftBatch);
            foreach(var cost in active.Costs)
                if(items.TryGetObjectById(cost.Key,out var item) && cost.Value<=long.MaxValue/runs)
                    Hold(item,cost.Value*runs,"In-flight batch",BatchOwner);
        }
        var purchases=work.Where(e=>e.Kind=="Purchase").Select(e=>e.Target).Prepend(purchase)
            .Where(t=>!string.IsNullOrWhiteSpace(t)).Distinct()
            .SelectMany(t=>QueuePlans.Purchases(game,t)).DistinctBy(p=>p.Id).ToArray();
        foreach(var target in QueuePlans.PurchasePath(game,purchases))
            foreach(var cost in target.Costs.Items.GroupBy(c=>c.Item))
                Hold(cost.Key,cost.Sum(c=>(long)c.Quantity),"Pending shop upgrades",target.Id);
        var materialTargets=work.Where(e=>e.Kind=="Upgrade materials").Select(e=>e.Target).Distinct().ToArray();
        if(materialTargets.Length>0) {
            var book=new SupplyChain.Book(game,bank,allowTraining:true,trace:true);
            foreach(var target in materialTargets.SelectMany(t=>QueuePlans.Purchases(game,t)).DistinctBy(p=>p.Id)) {
                long Stock(string id)=>Math.Max(0,book.Stock(id)-ReservedForOthers(id,target.Id));
                book.Project(QueuePlans.ItemCosts(new[]{target}),Stock,out _,out _,out var materialDelta);
                foreach(var change in materialDelta.Where(v=>v.Value<0))
                    if(items.TryGetObjectById(change.Key,out var item))
                        Hold(item,-change.Value,"Upgrade materials",target.Id);
            }
        }
        current=this;
    }

    long ReservedForOthers(string id,string owner)=>allocations.TryGetValue(id,out var owners)
        ?owners.Where(pair=>pair.Key!=owner).Sum(pair=>pair.Value):0;

    void Hold(Item item,long quantity,string reason,string owner=null)
    {
        if(quantity<=0) return;
        if(!allocations.TryGetValue(item.Id,out var owners)) allocations[item.Id]=owners=new(StringComparer.Ordinal);
        string key=owner??reason;
        owners[key]=Math.Max(quantity,owners.GetValueOrDefault(key));
        string previousReason=held.TryGetValue(item.Id,out var existing)?existing.Reason:"";
        held[item.Id]=(item,owners.Values.Sum(),previousReason.Length==0?reason:
            previousReason.Contains(reason)?previousReason:previousReason+", "+reason);
    }

    // The native bank uses item-wide locks. Keep mixed imported stacks protected too.
    internal static bool BlocksConsumption(BankEntity bank,string id) =>
        RuntimeState.Options.BlocksConsumption(id) || bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);

    internal static long UnlockedStock(BankEntity bank,string id) =>
        bank.Inventory.Stacks.Where(s=>s.Item.Id==id && !s.IsPlaceholder && !s.IsLocked).Sum(s=>(long)s.Quantity);

    internal static long UsableStock(BankEntity bank,string id) =>
        BlocksConsumption(bank,id)?0:Math.Max(0,UnlockedStock(bank,id)-ForConsumption(id));

    internal static long Floor(string id)=>Math.Max(RuntimeState.Options.ReserveFor(id),
        HeldForWork(id));

    internal static long ForConsumption(string id,string owner=null)
    {
        long reserved=HeldForWork(id);
        string allowed=owner??current?.consumer;
        if(current?.allocations.TryGetValue(id,out var owners)==true) {
            if(allowed!=null)reserved-=owners.GetValueOrDefault(allowed);
            string extra=current.secondaryConsumer;
            if(owner==null && extra!=null && extra!=allowed)reserved-=owners.GetValueOrDefault(extra);
        }
        return Math.Max(0,reserved);
    }

    internal static long ForConsumptionExcept(string id,ISet<string> owners) =>
        current!=null && current.allocations.TryGetValue(id,out var allocations)
            ?allocations.Where(pair=>!owners.Contains(pair.Key)).Sum(pair=>pair.Value):0;

    internal static long HeldForWork(string id)=>current!=null && current.held.TryGetValue(id,out var entry)?entry.Quantity:0;

    internal string Describe(BankEntity bank)
    {
        var protectedItems=bank.Inventory.Stacks.Where(s=>!s.IsPlaceholder && (s.IsLocked || RuntimeState.Options.BlocksSale(s.Item.Id)))
            .GroupBy(s=>s.Item).Take(12).Select(g=>$"{g.Key.DisplayName.GetPluralText(1)} • {g.Sum(s=>(long)s.Quantity):N0} protected by you");
        var budget=held.Values.Take(15).Select(r=>{
            long stock=UnlockedStock(bank,r.Item.Id), reserved=Math.Min(stock,HeldForWork(r.Item.Id));
            string owners=string.Join(", ",allocations[r.Item.Id].Select(pair=>$"{pair.Key} ({pair.Value:N0})"));
            return $"{r.Item.DisplayName.GetPluralText(1)} • {reserved:N0} reserved, {UsableStock(bank,r.Item.Id):N0} usable • {r.Reason} ({owners})";
        });
        return string.Join("\t",budget.Concat(protectedItems));
    }

    public void Dispose()=>current=previous;
}
