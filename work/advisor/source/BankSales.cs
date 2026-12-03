using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class BankSales
{
    static int Reserve(Item item)=>(int)Math.Min(int.MaxValue,InventoryReservations.Floor(item.Id));
    internal static string PendingSale { get; private set; }="";
    internal static string SaleToken { get; private set; }="";
    static string approvedSale="";
    internal static bool ApproveSale(string expected)
    {
        if(PendingSale.Length==0 || expected!=SaleToken) return false;
        approvedSale=expected;
        PendingSale="";
        return true;
    }
    internal static void ResetApproval() { PendingSale=SaleToken=approvedSale=""; }
    internal static void BeginQuoteCycle() { PendingSale=SaleToken=""; }
    internal static void EndQuoteCycle() { approvedSale=""; }
    static readonly Dictionary<(string Item,string Action,double Estimate),double> ObservedSecondsPerItem = new();
    static readonly Dictionary<(string Key,double Estimate),double> ObservedActivityRates = new();
    internal sealed record Activity(string Key,ActionStep Step,IReadOnlyDictionary<Item,double> Drops,double Direct,double Expense,
        double CashExpense=0);
    internal static double GoldPerSecond { get; private set; }=2;

    static HashSet<string> ReserveItems(IEnumerable<string> reservedItems)
    {
        return new HashSet<string>(reservedItems ?? Array.Empty<string>());
    }

    static bool Eligible(Item item,Currency currency, HashSet<string> protectedIds) =>
        item.SellsFor?.Currency==currency && !protectedIds.Contains(item.Id) && !RuntimeState.Options.BlocksSale(item.Id) && !ThievingTools.Protected(item)
        && !item.Capabilities.TryGet<FoodCapability>(out _);

    static ActionStep Source(Game game,string id,Func<string,bool> available=null) =>
        new[]{Gathering.Find(game,id),FoodSkills.FindFish(game,id)}
            .Where(step=>step!=null && step.SecondsPerItem>0 && double.IsFinite(step.SecondsPerItem) &&
                available?.Invoke("gold:"+step.SourceId)!=false)
            .OrderBy(step=>step.SecondsPerItem).FirstOrDefault();
    static (string Item,string Action,double Estimate) RateKey(Item item,ActionStep step) =>
        (item.Id,step.Name,step.SecondsPerItem);
    static double Seconds(Item item,ActionStep step) =>
        ObservedSecondsPerItem.GetValueOrDefault(RateKey(item,step),step.SecondsPerItem);
    sealed record Sale(Item Item,long Surplus,double ReplacementSeconds,int Tier,
        GamesByMalcs.Melvor2.Components.ItemSales.ItemSaleComponentStats Stats);

    sealed class SaleInventory(Game game,BankEntity bank,Currency currency,HashSet<string> protectedIds,bool processedOnly=false,IReadOnlyDictionary<string,long> openingStock=null)
    {
        readonly Dictionary<string,(int Tier,double Seconds)> classification=new(StringComparer.Ordinal);
        Dictionary<string,double> catchRates;
        HashSet<Item> passiveProducts;
        SupplyChain.Book crafting;

        (int Tier,double Seconds) Classify(Item item)
        {
            if(classification.TryGetValue(item.Id,out var known)) return known;
            var source=Source(game,item.Id);
            if(source!=null) return classification[item.Id]=(0,Seconds(item,source));
            catchRates??=IncomeRoutes(game,bank,currency)
                .SelectMany(a=>a.Drops).Where(drop=>drop.Value>0 && double.IsFinite(drop.Value))
                .GroupBy(drop=>drop.Key.Id).ToDictionary(group=>group.Key,group=>group.Max(drop=>drop.Value));
            if(catchRates.TryGetValue(item.Id,out double rate)) return classification[item.Id]=(0,1/rate);
            passiveProducts??=PassiveSkills.FundingProducts(game).ToHashSet();
            if(passiveProducts.Contains(item)) return classification[item.Id]=(0,60);
            crafting??=new SupplyChain.Book(game,bank);
            if(crafting.IsCraftable(item.Id)) return classification[item.Id]=(1,60);
            return (2,0);
        }

        internal IEnumerable<Sale> Candidates()
        {
            foreach(var group in bank.Inventory.Stacks.GroupBy(stack=>stack.Item))
            {
                if(!Eligible(group.Key,currency,protectedIds) || group.Any(s=>s.IsLocked || s.IsPlaceholder)) continue;
                if(processedOnly && !ProcessedGoods.Contains(game,group.Key)) continue;
                long surplus=group.Sum(s=>(long)s.Quantity)-SaleFloor(group.Key,openingStock);
                if(surplus<=0) continue;
                var stats=bank.ItemSales.GetItemStats(group.Key);
                if(stats.PricePerItem.Value<=0)continue;
                var (tier,seconds)=Classify(group.Key);
                if(processedOnly || tier<2 || RuntimeState.Options.SellOtherSurplus) yield return new(group.Key,surplus,seconds,tier,stats);
            }
        }
    }

    internal static string Fund(Game game, BankEntity bank, Currency currency, long shortage,
        string purpose, IEnumerable<string> reservedItems = null,bool commit=true,string activeFunding=null,
        bool waitForFull=false,IReadOnlyDictionary<string,long> openingStock=null)
        =>FundCore(game,bank,currency,shortage,purpose,reservedItems,commit,activeFunding,waitForFull,false,openingStock);

    internal static string FundUpgrade(Game game,BankEntity bank,Currency currency,long shortage,string purpose,
        IEnumerable<string> reservedItems,bool commit,string activeFunding,Func<string,bool> routeAvailable=null)
    {
        var sale=FundCore(game,bank,currency,shortage,purpose,reservedItems,commit,activeFunding,true,true);
        if(sale!=null) return sale;
        if(EarnCore(game,bank,currency,shortage,purpose,reservedItems,routeAvailable,false,true)!=null) return null;
        // If there is no viable way to make more, use any eligible processed surplus before falling back.
        sale=FundCore(game,bank,currency,shortage,purpose,reservedItems,commit,null,false,true);
        return sale??FundCore(game,bank,currency,shortage,purpose,reservedItems,commit,activeFunding,true,false);
    }

    static int SaleFloor(Item item,IReadOnlyDictionary<string,long> openingStock)=>
        (int)Math.Min(int.MaxValue,SaleFloor(item.Id,openingStock));

    internal static long SaleFloor(string itemId,IReadOnlyDictionary<string,long> openingStock)=>
        RoutePlanner.SaleFloor(InventoryReservations.Floor(itemId),openingStock?.GetValueOrDefault(itemId)??0);

    static string FundCore(Game game,BankEntity bank,Currency currency,long shortage,string purpose,
        IEnumerable<string> reservedItems,bool commit,string activeFunding,bool waitForFull,bool processedOnly,IReadOnlyDictionary<string,long> openingStock=null)
    {
        if (!RuntimeState.Options.Sales || shortage <= 0 || currency.LocalId != "GoldPieces" || SaleDeferred(purpose)) return null;
        var inventory=new SaleInventory(game,bank,currency,ReserveItems(reservedItems),processedOnly,openingStock);
        var candidates=inventory.Candidates().OrderBy(c=>c.Tier).ThenBy(c=>c.ReplacementSeconds/c.Stats.PricePerItem.Value)
            .ThenByDescending(c=>(decimal)c.Surplus*c.Stats.PricePerItem.Value)
            .ThenBy(c=>c.Item.Id,StringComparer.Ordinal).ToArray();
        decimal proceedsAvailable=Proceeds(candidates);
        if(candidates.Length==0) return null;
        if(proceedsAvailable<shortage &&
            ((!commit && activeFunding!=null) || (waitForFull && RuntimeState.Options.EarnGold)))
            return null;
        long previewLeft=shortage;
        var previewItems=new List<string>();
        var itinerary=new List<(Sale Candidate,int Quantity)>();
        foreach(var candidate in candidates) {
            long price=candidate.Stats.PricePerItem.Value;
            int amount=(int)Math.Min(int.MaxValue,Math.Min(candidate.Surplus,1+(previewLeft-1)/price));
            itinerary.Add((candidate,amount));
            previewItems.Add($"{amount:N0} {candidate.Item.DisplayName.GetPluralText(amount)} ({bank.Inventory.GetQuantity(candidate.Item)-amount:N0} left)");
            previewLeft=(long)Math.Max(0,previewLeft-(decimal)amount*price);
            if(previewLeft==0) break;
        }
        decimal estimatedGP=itinerary.Sum(i=>(decimal)i.Quantity*i.Candidate.Stats.PricePerItem.Value);
        string salePlan=$"Sell for {purpose} ({estimatedGP:N0} GP): "+string.Join(", ",previewItems);
        if(!commit) return PlannedTransaction.Propose(salePlan,()=>
            FundCore(game,bank,currency,shortage,purpose,reservedItems,false,activeFunding,waitForFull,processedOnly,openingStock)==salePlan?
                FundCore(game,bank,currency,shortage,purpose,reservedItems,true,activeFunding,waitForFull,processedOnly,openingStock):null,false);
        string identity=purpose+"\n"+shortage+"\n"+string.Join("\n",itinerary.Select(i=>
            i.Candidate.Item.Id+"\t"+i.Quantity+"\t"+i.Candidate.Stats.PricePerItem.Value+"\t"+bank.Inventory.GetQuantity(i.Candidate.Item)));
        var token=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
        if(RuntimeState.Options.ApproveSales && token!=approvedSale) {
            PendingSale=salePlan;
            SaleToken=token;
            quotePurpose=purpose;
            return "Review sale on the dashboard. "+salePlan;
        }
        ResetApproval();
        decimal proceeds=0;
        var sold=new List<string>();
        foreach (var (candidate,count) in itinerary)
        {
            long before = bank.Wallet.GetQuantity(currency);
            bank.ItemSales.SellItem(candidate.Item,candidate.Stats,count);
            long earned = bank.Wallet.GetQuantity(currency)-before;
            if(earned<=0) continue;
            proceeds+=earned;
            sold.Add($"{count:N0} {candidate.Item.DisplayName.GetPluralText(count)}");
        }
        if(sold.Count==0) return null;
        string items=string.Join(", ",sold.Take(4));
        if(sold.Count>4) items+=$" and {sold.Count-4} more stacks";
        return $"Sold {items} for {proceeds:N0} GP toward {purpose}";
    }

    static string pausedPurpose;
    static string quotePurpose;
    static long pausedUntil;
    static bool SaleDeferred(string purpose)=>purpose==pausedPurpose && Environment.TickCount64<pausedUntil;
    internal static void ResetSession() { pausedPurpose=quotePurpose=null;pausedUntil=0;ResetApproval(); }
    internal static bool DeferSale(string token)
    {
        if(PendingSale.Length==0 || token!=SaleToken) return false;
        pausedPurpose=quotePurpose;
        pausedUntil=Environment.TickCount64+120000;
        ResetApproval();
        return true;
    }

    static decimal Proceeds(IEnumerable<Sale> candidates) =>
        candidates.Sum(sale=>(decimal)sale.Surplus*sale.Stats.PricePerItem.Value);

    internal static string FundStartup(Game game,BankEntity bank,Currency gold,long shortage,string purpose,
        IEnumerable<string> reserved,bool commit,Func<string,bool> available)
    {
        if(!RuntimeState.Options.Sales || !RuntimeState.Options.EarnGold) return null;
        var protectedIds=ReserveItems(reserved);
        var excess=new SaleInventory(game,bank,gold,protectedIds).Candidates().ToArray();
        long credit=(long)Math.Min(long.MaxValue,Proceeds(excess));
        if(credit<=0 || credit>=shortage) return null;
        long budget=RuntimeState.Spendable(bank.Wallet.GetQuantity(gold),gold.LocalId);
        var book=new SupplyChain.Book(game,bank);
        var viable=book.Productions.Where(p=>p.Costs.TryGetValue(gold.Id,out var cost) && cost>budget && cost-budget<=credit)
            .Where(p=>available?.Invoke("gold:produce:"+p.Action.SourceId+":"+p.Action.SourceId)!=false)
            .Where(p=>p.Costs.Where(c=>c.Key!=gold.Id).All(c=>!protectedIds.Contains(c.Key) &&
                !RuntimeState.Options.BlocksConsumption(c.Key) && !book.IsCurrency(c.Key) &&
                book.Stock(c.Key)-RuntimeState.Options.ReserveFor(c.Key)>=c.Value))
            .Where(p=>p.Outputs.Where(o=>Eligible(o.Item,gold,protectedIds) && o.Chance>=1 &&
                book.Stock(o.Item.Id)>=Reserve(o.Item))
                .Sum(o=>(decimal)o.Quantity*bank.ItemSales.GetItemStats(o.Item).PricePerItem.Value)>
                p.Costs[gold.Id]+p.Costs.Where(c=>c.Key!=gold.Id).Sum(c=>(decimal)c.Value*
                    (excess.FirstOrDefault(s=>s.Item.Id==c.Key)?.Stats.PricePerItem.Value??0)))
            .OrderBy(p=>p.Costs[gold.Id]).ThenBy(p=>p.Seconds).FirstOrDefault();
        if(viable==null) return null;
        // Preserve the exact recipe inputs required to make the first profitable batch.
        var retained=protectedIds.Concat(viable.Costs.Keys).ToArray();
        long needed=viable.Costs[gold.Id]-budget;
        var remaining=new SaleInventory(game,bank,gold,retained.ToHashSet(StringComparer.Ordinal));
        if(Proceeds(remaining.Candidates())<needed) return null;
        return Fund(game,bank,gold,needed,"starting "+viable.Action.Name+" for "+purpose,retained,commit);
    }

    internal static double EstimateGoldPerHour(long shortage,long price,int stock,int reserve,double secondsPerItem)
    {
        if(shortage<=0 || price<=0 || !(secondsPerItem>0) || !double.IsFinite(secondsPerItem)) return 0;
        long units=1+(shortage-1)/price;
        int buffer=Math.Max(0,reserve-stock);
        long surplus=Math.Max(0,stock-reserve);
        return shortage*3600d/(Math.Max(1,units-surplus+buffer)*secondsPerItem);
    }

    internal static GoalRunner.Goal Earn(Game game,BankEntity bank,Currency gold,long shortage,string purpose,
        IEnumerable<string> reservedItems=null,Func<string,bool> routeAvailable=null,bool salesOnly=false,
        IReadOnlyDictionary<string,long> openingStock=null,string focus="All skills")
        =>EarnCore(game,bank,gold,shortage,purpose,reservedItems,routeAvailable,salesOnly,false,openingStock,focus);

    internal static GoalRunner.Goal EarnUpgrade(Game game,BankEntity bank,Currency gold,long shortage,string purpose,
        IEnumerable<string> reservedItems,Func<string,bool> routeAvailable)
    {
        var processed=EarnCore(game,bank,gold,shortage,purpose,reservedItems,routeAvailable,false,true);
        if(processed!=null) return processed;
        var fallback=EarnCore(game,bank,gold,shortage,purpose,reservedItems,routeAvailable,false,false);
        return fallback==null?null:fallback with {Decision="No eligible processed route is available.\n"+fallback.Decision};
    }

    static GoalRunner.Goal EarnCore(Game game,BankEntity bank,Currency gold,long shortage,string purpose,
        IEnumerable<string> reservedItems,Func<string,bool> routeAvailable,bool salesOnly,bool processedOnly,IReadOnlyDictionary<string,long> openingStock=null,string focus="All skills")
    {
        if(!RuntimeState.Options.EarnGold || shortage<=0 || gold.LocalId!="GoldPieces" || SaleDeferred(purpose)) return null;
        long requested=shortage, sellableStock=0;
        var protectedIds=ReserveItems(reservedItems);
        var salePrices=new Dictionary<string,long>();
        bool CanSell(Item item)=>Eligible(item,gold,protectedIds) && (!processedOnly || ProcessedGoods.Contains(game,item));
        // Value existing sellable stock once, identically for every route.
        if(RuntimeState.Options.Sales) {
            var stock=new SaleInventory(game,bank,gold,protectedIds,processedOnly,openingStock).Candidates().ToArray();
            decimal credit=Proceeds(stock);
            shortage-=(long)Math.Min(shortage,credit);
            sellableStock=(long)Math.Min(long.MaxValue,credit);
            if(shortage==0) return null;
            salePrices=stock.ToDictionary(sale=>sale.Item.Id,sale=>(long)sale.Stats.PricePerItem.Value);
        }
        var locked=bank.Inventory.Stacks.Where(s=>s.IsLocked || s.IsPlaceholder).Select(s=>s.Item.Id).ToHashSet();
        protectedIds.UnionWith(locked);
        var checkpoint=FundingBatch.For(purpose);
        var candidates=(RuntimeState.Options.Sales?Gathering.DirectIncome(game):Enumerable.Empty<Activity>())
            .Select(route=>(Item:route.Drops.Keys.Single(),route.Step))
            .Where(c=>RoutePlanner.MatchesIncomeFocus(focus,c.Step.SourceSkill) && CanSell(c.Item) && c.Step.CanStart())
            .Select(c=>(c.Item,c.Step, Price:bank.ItemSales.GetItemStats(c.Item).PricePerItem.Value, Seconds:Seconds(c.Item,c.Step)))
            .Where(c=>c.Price>0 && double.IsFinite(c.Seconds) && c.Seconds>0)
            .Select(c=>{
                int stock=bank.Inventory.GetQuantity(c.Item);
                int reserve=SaleFloor(c.Item,openingStock);
                long units=1+(shortage-1)/c.Price;
                double rate=EstimateGoldPerHour(shortage,c.Price,Math.Min(stock,reserve),reserve,c.Seconds);
                int startingTarget=Math.Max(stock,reserve);
                int target=startingTarget+(int)Math.Min(units,int.MaxValue-startingTarget);
                bool resume=checkpoint?.Route=="gold:"+c.Step.SourceId && checkpoint.Baseline<0 && checkpoint.Target>stock;
                if(resume) target=(int)Math.Clamp(checkpoint.Target,stock,int.MaxValue);
                return (c.Item,c.Step,c.Price,c.Seconds,Stock:stock,Target:target,Rate:rate,Resume:resume);
            }).Where(c=>c.Target>c.Stock && routeAvailable?.Invoke("gold:"+c.Step.SourceId)!=false)
            .OrderByDescending(c=>c.Resume).ThenByDescending(c=>c.Rate).ThenBy(c=>c.Item.Id,StringComparer.Ordinal);
        var direct=candidates.Take(3).ToArray();
        var best=direct.FirstOrDefault();
        var whole=BestActivity(game,bank,gold,shortage,purpose,CanSell,routeAvailable,salesOnly,openingStock,focus);
        var production=ProductionFunding.Find(game,bank,gold,shortage,purpose,protectedIds,salePrices,
            CanSell,routeAvailable,Math.Max(best.Rate,whole.Rate),openingStock,focus,salesOnly);
        var alternatives=direct.Select(c=>(c.Step.Name,Seconds:shortage*3600/c.Rate)).ToList();
        if(whole.Goal!=null) alternatives.Add((whole.Goal.Train.Name,whole.Goal.FundingSeconds));
        if(production!=null) alternatives.Add((production.Train.Name,production.FundingSeconds));
        string decision=(processedOnly?"Upgrade funding prefers processed goods.\n":"")+
            $"Wallet {bank.Wallet.GetQuantity(gold):N0} GP\nProtected floor {RuntimeState.GoldFloor:N0}\nShortfall {requested:N0}\nEligible bank stock {sellableStock:N0} GP\nStill to earn {shortage:N0} GP."+
            string.Concat(alternatives.GroupBy(a=>a.Name).Select(g=>g.OrderBy(a=>a.Seconds).First()).OrderBy(a=>a.Seconds).Take(3)
                .Select(a=>$"\n{a.Name}: {GoalRunner.Duration(a.Seconds)} estimated"));
        if(checkpoint!=null && whole.Goal?.Batch==checkpoint) return whole.Goal with {Decision=decision};
        if(production!=null && !best.Resume) return production with {Decision=decision};
        if(!best.Resume && whole.Goal!=null && (best.Step==null || whole.Rate>best.Rate)) return whole.Goal with {Decision=decision};
        if(best.Step==null) return null;
        long started=0;
        double startingCount=best.Stock, expected=best.Seconds;
        double Count()=>bank.Inventory.GetQuantity(best.Item);
        void Sample()
        {
            if(!best.Step.IsRunning()) return;
            double count=Count();
            long now=Environment.TickCount64;
            if(started==0) { started=now; startingCount=count; return; }
            double elapsed=(now-started)/1000d;
            double gained=count-startingCount;
            if(elapsed<30 || gained<3) return;
            double measured=elapsed/gained;
            expected=0.35*expected+0.65*measured;
            ObservedSecondsPerItem[RateKey(best.Item,best.Step)]=expected;
            GoldPerSecond=Math.Clamp(0.65*GoldPerSecond+0.35*best.Price/measured,0.01,10000);
            started=now;
            startingCount=count;
        }
        bool Done()
        {
            Sample();
            return Count()>=best.Target;
        }
        string name=$"{shortage:N0} GP for {purpose} by gathering {best.Item.DisplayName.GetPluralText(2)}";
        return new GoalRunner.Goal(name,Done,()=>(int)Math.Max(0,best.Target-Count()),new Dictionary<string,long>(),
            _=>0,_=>false,_=>null,best.Step,()=>!game.ActionManager.ActiveActions.Any()) {
                Observe=Count, SecondsPerRun=best.Seconds,
                RetryKey="gold:"+best.Step.SourceId,
                FundingPurpose=purpose,
                Batch=new FundingBatch(purpose,"gold:"+best.Step.SourceId,-1,best.Target),
                FundingValue=()=> (long)Math.Min(long.MaxValue,sellableStock+(decimal)RoutePlanner.SaleGrowth(best.Stock,SaleFloor(best.Item,openingStock),Count()-best.Stock)*best.Price),
                FundingSeconds=shortage*3600/best.Rate,
                Decision=decision,
                NextAction=$"Sell surplus for {purpose}, then compare routes again. Estimated {best.Rate:N0} GP/h including reserve."
            };
    }

    static IEnumerable<Activity> IncomeRoutes(Game game,BankEntity bank,Currency gold) =>
        (RuntimeState.Options.Sales ? FoodSkills.FishingIncome(game,bank).Concat(Gathering.SideIncome(game)) : Enumerable.Empty<Activity>())
        .Concat(RuntimeState.Options.Thieving ? SpecialSkills.ThievingIncome(game,bank,gold) : Enumerable.Empty<Activity>())
        .Concat(SpecialSkills.OtherIncome(game,bank,gold));

    static (GoalRunner.Goal Goal,double Rate) BestActivity(Game game,BankEntity bank,Currency gold,long shortage,string purpose,
        Func<Item,bool> canSell,Func<string,bool> available,bool salesOnly,IReadOnlyDictionary<string,long> openingStock,string focus)
    {
        var routes=IncomeRoutes(game,bank,gold);
        var checkpoint=FundingBatch.For(purpose);
        var locked=bank.Inventory.Stacks.Where(s=>s.IsLocked||s.IsPlaceholder).Select(s=>s.Item.Id).ToHashSet();
        GoalRunner.Goal best=null;
        double bestRate=0;
        foreach(var route in routes)
        {
            if(!RoutePlanner.MatchesIncomeFocus(focus,route.Step.SourceSkill)) continue;
            string key="gold:"+route.Key;
            if(available?.Invoke(key)==false) continue;
            double direct=salesOnly?0:route.Direct;
            var outputs=route.Drops.Where(drop=>RuntimeState.Options.Sales && drop.Value>0 && canSell(drop.Key) && !locked.Contains(drop.Key.Id) &&
                    (BankSpace.Free(bank)>0 || bank.Inventory.GetQuantity(drop.Key)>0))
                .Select(drop=>(Item:drop.Key,Rate:drop.Value, Price:bank.ItemSales.GetItemStats(drop.Key).PricePerItem.Value,
                    Reserve:SaleFloor(drop.Key,openingStock))).Where(drop=>drop.Price>0).ToArray();
            double gross=direct+outputs.Sum(drop=>drop.Rate*drop.Price);
            double net=gross-route.Expense;
            if(!(net>0) || !double.IsFinite(net)) continue;
            double ProceedsAt(double seconds)=> direct*seconds+outputs.Sum(drop=>drop.Price*
                Math.Max(0,seconds*drop.Rate-Math.Max(0,drop.Reserve-bank.Inventory.GetQuantity(drop.Item))))-route.Expense*seconds;
            double upper=1;
            while(upper<31536000 && ProceedsAt(upper)<shortage) upper*=2;
            if(upper>=31536000) continue;
            double lower=0;
            for(int i=0;i<30;i++) {
                double middle=(upper+lower)/2;
                if(ProceedsAt(middle)>=shortage) upper=middle; else lower=middle;
            }
            var observedKey=(key,net);
            double adjusted=ObservedActivityRates.GetValueOrDefault(observedKey,net)/net;
            double rate=shortage*3600d*adjusted/Math.Max(1,upper);
            bool resume=checkpoint?.Route==key && checkpoint.Baseline>=0;
            if(!resume && rate<=bestRate) continue;
            long started=0;
            double baseline=0;
            double Value()=> (salesOnly?0:bank.Wallet.GetQuantity(gold))+outputs.Sum(drop=>
                (double)drop.Price*Math.Max(0,bank.Inventory.GetQuantity(drop.Item)-drop.Reserve));
            double initial=Value();
            double target=resume?checkpoint.Target:initial+shortage;
            if(target<=initial) continue;
            double expected=net*adjusted;
            bool Done()
            {
                if(!route.Step.IsRunning())return Value()>=target;
                long now=Environment.TickCount64;
                if(started==0) { started=now;baseline=Value(); }
                double elapsed=(now-started)/1000d;
                if(elapsed>=30 && Value()>baseline)
                {
                    double expense=route.Expense-(salesOnly?0:route.CashExpense);
                    expected=0.4*expected+0.6*Math.Max(0.01,(Value()-baseline)/elapsed-expense);
                    ObservedActivityRates[observedKey]=expected;
                    started=now;
                    baseline=Value();
                }
                return Value()>=target;
            }
            best=new GoalRunner.Goal($"{shortage:N0} GP for {purpose} via {route.Step.Name}",Done,
                ()=>(int)Math.Clamp(Math.Ceiling((target-Value())/net),0,int.MaxValue),
                new Dictionary<string,long>(),_=>0,_=>false,_=>null,route.Step,()=>!game.ActionManager.ActiveActions.Any()) {
                    RetryKey=key,FundingPurpose=purpose,
                    FindFood=route.Step.FoodTarget!=null && RuntimeState.Options.Restock?()=>FoodSkills.FindRestock(game,bank,route.Step.FoodTarget()):null,
                    Batch=resume?checkpoint:new FundingBatch(purpose,key,initial,target),
                    FundingValue=()=> (long)Math.Min(long.MaxValue,outputs.Sum(drop=>(double)drop.Price*
                        Math.Max(0,bank.Inventory.GetQuantity(drop.Item)-drop.Reserve))),
                    FundingSeconds=shortage*3600/rate,
                    Observe=()=>Value()+outputs.Sum(drop=>(double)drop.Price*Math.Min(drop.Reserve,bank.Inventory.GetQuantity(drop.Item))),
                    SecondsPerRun=1,NextAction=$"Recheck funding after this activity. Estimated {rate:N0} net GP/h."
                };
            bestRate=rate;
            if(resume) break;
        }
        return (best,bestRate);
    }

    internal static (Currency Currency,long Shortage) RanchingNeed(Game game)
    {
        var pages = game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        if (!pages.TryGetObjectById("MelvorBase:Ranching",out var ranch)) return default;
        var unmet = new[]{ranch.Requirements,ranch.DisplayRequirements}.Where(g=>g?.AreMet==false)
            .SelectMany(g=>g.Conditions).Where(c=>!c.IsMet).Distinct().ToArray();
        if (unmet.Length!=1 || unmet[0] is not CurrencyStatisticCondition sale || sale.IsOr) return default;
        double remaining = sale.Value-sale.Statistic.GetValue(sale.Currency);
        if (!(remaining>0 && remaining<long.MaxValue)) return default;
        return (sale.Currency,(long)Math.Ceiling(remaining));
    }
}
