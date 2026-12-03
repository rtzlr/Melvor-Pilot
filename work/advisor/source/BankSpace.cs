using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Shop;

internal static class BankSpace
{
    static int BuyAt => RuntimeState.Options.BankBuyAt;
    static int PrepareAt => RuntimeState.Options.BankPrepareAt;

    internal static int Free(BankEntity bank)=>bank.Inventory.MaxStacks-bank.Inventory.StackCount;
    internal static int Pressure(BankEntity bank)=> !RuntimeState.Options.BankSpace ? 0 : Free(bank)<=BuyAt ? 2 : Free(bank)<=PrepareAt ? 1 : 0;
    internal static int OutputSlotsNeeded(BankEntity bank,ActionStep step) => step==null?0:Math.Max(0,
        step.Outputs.Count(item=>!bank.Inventory.Stacks.Any(stack=>stack.Item==item))-Free(bank));
    internal static bool OutputsFit(BankEntity bank,ActionStep step) => OutputSlotsNeeded(bank,step)==0;

    static double Slots(ShopPurchase purchase)
    {
        double increase=purchase.Provides?.Bonuses?.Component
            .Where(b=>b.Value>0 && (b.Stat.Name.Contains("Stack") || b.Stat.Name.Contains("Capacity") || b.Stat.Name.Contains("Slots")) &&
                b.Condition?.IsMet!=false).Sum(b=>b.Value) ?? 0;
        return Math.Max(1,increase);
    }

    internal static (string Transaction,GoalRunner.Goal Funding) Prepare(Game game,BankEntity bank,bool canAct,Func<string,bool> routeAvailable=null,bool commit=true,string activeFunding=null)
        => PrepareCore(game,bank,canAct,routeAvailable,commit,activeFunding,false);

    internal static (string Transaction,GoalRunner.Goal Funding) Recover(Game game,BankEntity bank,Func<string,bool> routeAvailable,bool commit,string activeFunding)
        => PrepareCore(game,bank,true,routeAvailable,commit,activeFunding,true);

    static (string Transaction,GoalRunner.Goal Funding) PrepareCore(Game game,BankEntity bank,bool canAct,Func<string,bool> routeAvailable,bool commit,string activeFunding,bool emergency)
    {
        int free=Free(bank);
        if(!RuntimeState.Options.BankSpace || !emergency && free>PrepareAt || !game.Entities.TryGetObjectById("MelvorBase:Shop",out var entity) || entity is not ShopEntity shop)
            return default;
        var purchases=shop.Shop.ReadyToBuyPurchases.Where(p=>p.IsUpgrade && p.Subcategory?.LocalId=="BankCapacity" &&
            !shop.Shop.IsPurchased(p) && p.Requirements?.AreMet!=false && p.DisplayRequirements?.AreMet!=false &&
            p.Costs.Currencies.All(c=>c.Currency.LocalId=="GoldPieces"))
            .OrderByDescending(p=>free<=BuyAt && ToolUpgrades.HaveItems(bank,p) &&
                p.Costs.Currencies.GroupBy(c=>c.Currency).All(g=>Shortage(g.Sum(c=>(long)c.Quantity),bank.Wallet.GetQuantity(g.Key))<=0))
            .ThenBy(p=>(p.Costs.Currencies.Sum(c=>(double)c.Quantity)
                +p.Costs.Items.Sum(c=>c.Quantity*(double)bank.ItemSales.GetItemStats(c.Item).PricePerItem.Value))/Slots(p)).ToArray();
        SupplyChain.Book book=null;
        foreach(var purchase in purchases)
        {
            if(!ToolUpgrades.HaveItems(bank,purchase))
            {
                if(!canAct) continue;
                book??=new SupplyChain.Book(game,bank);
                var costs=purchase.Costs.Items.GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity)+InventoryReservations.ForConsumption(g.Key,purchase.Id));
                if(book.PlanBatch(costs,1,book.Stock,out var phase) && phase.Step?.CanStart()==true)
                    return (null,ToolUpgrades.MaterialGoal(game,book,purchase,phase));
                continue;
            }
            var gold=purchase.Costs.Currencies.FirstOrDefault();
            long cost=purchase.Costs.Currencies.Sum(c=>(long)c.Quantity);
            long shortage=cost==0 ? 0 : Shortage(cost,bank.Wallet.GetQuantity(gold.Currency));
            if(!canAct) {
                if(shortage<=0 && free<=BuyAt) return ("Bank space available",null);
                continue;
            }
            if(shortage<=0)
            {
                if(!emergency && free>BuyAt) continue;
                var result=PlannedTransaction.Propose($"Buy {purchase.DisplayName.Text}",()=>{
                    if(shop.Shop.IsPurchased(purchase) || !ToolUpgrades.HaveItems(bank,purchase) ||
                        cost>0 && Shortage(cost,bank.Wallet.GetQuantity(gold.Currency))>0) return null;
                    int before=bank.Inventory.MaxStacks;
                    shop.Shop.ProcessPurchase(purchase,1);
                    return bank.Inventory.MaxStacks>before?
                        $"Bought {purchase.DisplayName.Text} ({bank.Inventory.MaxStacks:N0} total slots)":null;
                },commit);
                if(result!=null) return (result,null);
                continue;
            }
            var reserved=purchase.Costs.Items.Select(c=>c.Item.Id);
            var sale=BankSales.FundUpgrade(game,bank,gold.Currency,shortage,"bank space",reserved,commit,activeFunding,routeAvailable);
            if(sale!=null) return (sale,null);
            var earn=BankSales.EarnUpgrade(game,bank,gold.Currency,shortage,"bank space",reserved,routeAvailable);
            if(earn!=null) return (null,earn);
        }
        return default;
    }

    internal static long MathMaxBudget(long balance,long floor)=>System.Math.Max(0,balance-floor);
    internal static long Shortage(long cost,long balance)=>(long)System.Math.Clamp((decimal)cost+RuntimeState.GoldFloor-balance,0,long.MaxValue);
}
