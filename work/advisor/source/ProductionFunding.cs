using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;

internal static class ProductionFunding
{
    sealed record Batch(SupplyChain.Production Recipe,(Item Item,double Yield,long Price)[] Outputs,int Runs);
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Game,Dictionary<(string Route,double Interval),double>> observed=new();

    internal static GoalRunner.Goal Find(Game game,BankEntity bank,Currency gold,long shortage,string purpose,
        HashSet<string> protectedIds,IReadOnlyDictionary<string,long> salePrices,
        Func<Item,bool> sellable,Func<string,bool> routeAvailable,double alternativePerHour,
        IReadOnlyDictionary<string,long> openingStock,string focus,bool salesOnly)
    {
        var book=new SupplyChain.Book(game,bank,false,false,routeAvailable:routeAvailable);
        var rates=observed.GetOrCreateValue(game);
        double Seconds(SupplyChain.Production recipe)=>rates.GetValueOrDefault((recipe.Action.SourceId,recipe.Seconds),recipe.Seconds);
        int Reserve(string id)=>(int)Math.Min(int.MaxValue,InventoryReservations.Floor(id));
        long SaleFloor(string id)=>BankSales.SaleFloor(id,openingStock);
        double Cash(SupplyChain.Production recipe)=>salesOnly?0:recipe.DirectGold;
        double CashProgress(SupplyChain.Production recipe)=>Cash(recipe)>0?bank.Wallet.GetQuantity(gold):0;
        double CashCost(SupplyChain.Production recipe)=>Cash(recipe)>0?recipe.Costs.GetValueOrDefault(gold.Id):0;
        var initial=new Dictionary<string,long>();
        long Available(string id)=>book.IsCurrency(id) ? book.Stock(id) : book.Stock(id)-Reserve(id);
        long Initial(string id)
        {
            if(!initial.TryGetValue(id,out var stock)) initial[id]=stock=Available(id);
            return stock;
        }
        bool Allowed(string id)=>!protectedIds.Contains(id) && (!book.IsCurrency(id) || id==gold.Id);
        Batch best=null;
        var checkpoint=FundingBatch.For(purpose);
        double bestSeconds=alternativePerHour>0 ? shortage*3600/alternativePerHour : double.PositiveInfinity;
        var resumed=false;
        foreach(var recipe in book.Productions.OrderByDescending(r=>checkpoint?.Route=="gold:produce:"+r.Action.SourceId))
        {
            if(!RoutePlanner.MatchesIncomeFocus(focus,recipe.Action.SourceSkill)) continue;
            string key="gold:produce:"+recipe.Action.SourceId;
            if((checkpoint?.Route!=key && Seconds(recipe)>=bestSeconds) || recipe.Costs.Keys.Any(id=>!Allowed(id)) ||
                routeAvailable?.Invoke(key)==false) continue;
            var outputs=recipe.Outputs.Where(p=>RuntimeState.Options.Sales && sellable(p.Item))
                .GroupBy(p=>p.Item).Select(group=>(Item:group.Key,Yield:group.Sum(p=>p.Quantity*Math.Clamp(p.Chance,0,1)),
                    Price:(long)bank.ItemSales.GetItemStats(group.Key).PricePerItem.Value))
                .Where(p=>p.Price>0 && (BankSpace.Free(bank)>0 || book.Stock(p.Item.Id)>0)).ToArray();
            double unitsValue=outputs.Sum(p=>p.Price*p.Yield)+Cash(recipe)-CashCost(recipe);
            if(unitsValue<=0 || !double.IsFinite(unitsValue)) continue;
            if(checkpoint?.Route==key && checkpoint.Baseline>=0) {
                double value=CashProgress(recipe)+outputs.Sum(p=>(double)p.Price*book.Stock(p.Item.Id));
                int left=(int)Math.Clamp(Math.Ceiling((checkpoint.Target-value)/unitsValue),0,RuntimeState.Options.CraftBatch);
                if(left>0 && book.PlanFunding(recipe,left,Initial,Allowed,out var resumePhase,out var resumeSeconds,out _) &&
                    (resumePhase.Step??recipe.Action).CanStart()) {
                    best=new(recipe,outputs,left);
                    bestSeconds=resumeSeconds+left*Seconds(recipe);
                    resumed=true;
                    break;
                }
            }
            double Evaluate(int runs,out bool feasible)
            {
                feasible=book.PlanFunding(recipe,runs,Initial,Allowed,out var phase,out double supplySeconds,out var changes);
                if(!feasible) return 0;
                var step=phase.Step??recipe.Action;
                if(!step.CanStart()) { feasible=false; return 0; }
                double gross=runs*Cash(recipe)+outputs.Sum(p=>p.Price*RoutePlanner.SaleGrowth(book.Stock(p.Item.Id),SaleFloor(p.Item.Id),runs*p.Yield));
                double debit=-changes.GetValueOrDefault(gold.Id);
                double foregone=changes.Where(c=>c.Key!=gold.Id && c.Value<0).Sum(c=>
                    (double)Math.Min(-c.Value,Math.Max(0,Initial(c.Key)))*salePrices.GetValueOrDefault(c.Key));
                double net=gross-debit-foregone;
                if(net<=0) return net;
                double seconds=runs*Seconds(recipe)+supplySeconds;
                double projected=net>=shortage ? seconds : alternativePerHour>0
                    ? seconds+(shortage-net)*3600/alternativePerHour : seconds*shortage/net;
                if(projected<bestSeconds) {
                    bestSeconds=projected;
                    best=new(recipe,outputs,runs);
                }
                return net;
            }
            // Probe batches at increasing sizes, then refine the first full or affordable boundary.
            int previous=0;
            for(int runs=1;runs<=65536;runs*=2) {
                double net=Evaluate(runs,out bool feasible);
                if(feasible && net<shortage) { previous=runs; continue; }
                int low=previous+1,high=runs-1;
                while(low<=high) {
                    int middle=low+(high-low)/2;
                    double candidate=Evaluate(middle,out bool canMake);
                    if(!canMake || candidate>=shortage) high=middle-1; else low=middle+1;
                }
                break;
            }
        }
        if(best==null) return null;

        double valuePerRun=best.Outputs.Sum(p=>p.Price*p.Yield)+Cash(best.Recipe)-CashCost(best.Recipe);
        int batchLimit=RuntimeState.Options.CraftBatch;
        double reserveValue=best.Outputs.Sum(p=>p.Price*Math.Min(0,book.Stock(p.Item.Id)-SaleFloor(p.Item.Id)));
        int desiredRuns=(int)Math.Clamp(Math.Ceiling((shortage-reserveValue)/valuePerRun),1,batchLimit);
        int batchRuns=Math.Min(best.Runs,batchLimit);
        for(int runs=desiredRuns;!resumed && runs>batchRuns;runs--) {
            if(!book.PlanFunding(best.Recipe,runs,Initial,Allowed,out var phase,out _,out _) ||
                !(phase.Step??best.Recipe.Action).CanStart()) continue;
            batchRuns=runs;
            break;
        }
        double Output()=>CashProgress(best.Recipe)+best.Outputs.Sum(p=>(double)p.Price*book.Stock(p.Item.Id));
        double baseline=resumed?checkpoint.Baseline:Output();
        double target=resumed?checkpoint.Target:baseline+batchRuns*valuePerRun;
        string route="gold:produce:"+best.Recipe.Action.SourceId;
        var action=best.Recipe.Action;
        var sampleKey=(action.SourceId,best.Recipe.Seconds);
        long sampledAt=0;
        double sampledValue=0;
        double Progress()
        {
            double value=Output();
            if(!action.IsRunning()) sampledAt=0;
            else {
                long now=Environment.TickCount64;
                double elapsed=(now-sampledAt)/1000d;
                double runs=(value-sampledValue)/valuePerRun;
                if(sampledAt==0 || elapsed>300 || runs<0) {
                    sampledAt=now;
                    sampledValue=value;
                } else if(elapsed>=30 && runs>=3) {
                    double modeled=best.Recipe.Seconds;
                    rates[sampleKey]=0.5*Seconds(best.Recipe)+0.5*Math.Clamp(elapsed/runs,modeled/4,modeled*4);
                    sampledAt=now;
                    sampledValue=value;
                }
            }
            return Math.Max(0,value-baseline);
        }
        int Remaining()=>(int)Math.Clamp(Math.Ceiling((target-Output())/valuePerRun-1e-8),0,batchRuns);
        string name=$"{shortage:N0} GP for {purpose} via {action.Name}";
        return new GoalRunner.Goal(name,()=>Remaining()==0,Remaining,best.Recipe.Costs,Available,
            id=>!Allowed(id) || RuntimeState.Options.BlocksConsumption(id) ||
                bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked),_=>null,
            action,()=>!game.ActionManager.ActiveActions.Any()) {
                PlanSupply=runs=>book.PlanFunding(best.Recipe,runs,Available,Allowed,out var phase,out _,out _)?phase:default,
                Observe=Progress,FundingPurpose=purpose,FundingSeconds=bestSeconds,RetryKey=route,SecondsPerRun=Seconds(best.Recipe),
                FinishBatch=true,
                Batch=new FundingBatch(purpose,route,baseline,target),
                FundingValue=()=> (long)Math.Min(long.MaxValue,best.Outputs.Sum(p=>(double)p.Price*Math.Max(0,book.Stock(p.Item.Id)-SaleFloor(p.Item.Id)))),
                NextAction=$"Estimated {GoalRunner.Duration(bestSeconds)} to fund {purpose}, including supplies."
            };
    }
}
