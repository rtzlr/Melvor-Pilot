using System.Linq;
using System.Collections.Generic;
using System;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Shop;

internal static class ToolUpgrades
{
    internal const string PassiveSkillsOnly="Passive skills";
    internal static string SkillFor(ShopPurchase purchase)
    {
        var category=purchase.Category?.LocalId;
        if(category?.EndsWith("Upgrades",StringComparison.Ordinal)!=true) return null;
        var skill=category[..^8];
        return SkillAdvisor.SkillNames.Contains(skill)?skill:null;
    }

    static IEnumerable<ShopPurchase> Eligible(Game game,string focus,bool includeDisabled=false)
    {
        if(!includeDisabled && !RuntimeState.Options.Tools) yield break;
        if (!game.Entities.TryGetObjectById("MelvorBase:Shop", out var entity) || entity is not ShopEntity shop) yield break;
        foreach (var purchase in shop.Shop.ReadyToBuyPurchases.OrderByDescending(p=>SkillFor(p)==focus))
        {
            string skill=SkillFor(purchase);
            bool matches=focus switch {
                "All skills"=>true,
                PassiveSkillsOnly=>skill is "Farming" or "Ranching",
                _=>skill==focus
            };
            if (skill==null || !matches ||
                !includeDisabled && (skill=="Farming" && !RuntimeState.Options.FarmingUpgrades ||
                skill=="Ranching" && !RuntimeState.Options.RanchingUpgrades) ||
                !purchase.IsUpgrade || purchase.DefaultBuyLimit != 1 || shop.Shop.IsPurchased(purchase) ||
                purchase.DisplayRequirements?.AreMet == false || purchase.Requirements?.AreMet == false) continue;
            yield return purchase;
        }
    }

    internal static bool HaveItems(BankEntity bank, ShopPurchase purchase) => purchase.Costs.Items.GroupBy(cost => cost.Item).All(group =>
        !RuntimeState.Options.BlocksConsumption(group.Key.Id) &&
        !bank.Inventory.Stacks.Any(stack => stack.Item == group.Key && stack.IsLocked) &&
        bank.Inventory.GetQuantity(group.Key) >= InventoryReservations.ForConsumption(group.Key.Id,purchase.Id)+group.Sum(cost => (decimal)cost.Quantity));

    internal static IEnumerable<string> ReservedItems(Game game)=>Eligible(game,"All skills",includeDisabled:true)
        .Where(p=>p.Subcategory?.LocalId==SkillFor(p)+"Tools")
        .SelectMany(p=>p.Costs.Items).Select(cost=>cost.Item.Id);

    internal static string Shortfall(Game game,BankEntity bank,string focus,string preferred)
    {
        var target=Eligible(game,focus).OrderByDescending(p=>p.Id==preferred)
            .ThenByDescending(p=>Benefit(p)/(30+GoldTime(bank,p))).FirstOrDefault();
        if(target==null) return "";
        var items=target.Costs.Items.GroupBy(c=>c.Item).Select(g=>(g.Key,Quantity:g.Sum(c=>(long)c.Quantity)-bank.Inventory.GetQuantity(g.Key)))
            .Where(c=>c.Quantity>0).Select(c=>$"{c.Quantity:N0} {c.Key.DisplayName.GetPluralText((int)Math.Min(c.Quantity,int.MaxValue))}");
        var gold=target.Costs.Currencies.GroupBy(c=>c.Currency).Select(g=>(g.Key,Quantity:g.Sum(c=>(long)c.Quantity)-Spendable(bank,g.Key)))
            .Where(c=>c.Quantity>0).Select(c=>$"{c.Quantity:N0} {c.Key.DisplayName.Text}");
        var missing=items.Concat(gold).ToArray();
        return missing.Length==0 ? target.DisplayName.Text+" ready to buy" : target.DisplayName.Text+" needs "+string.Join(", ",missing);
    }

    static long Spendable(BankEntity bank,GamesByMalcs.Melvor2.Data.Currencies.Currency currency) =>
        BankSpace.MathMaxBudget(bank.Wallet.GetQuantity(currency),currency.LocalId=="GoldPieces" ? RuntimeState.GoldFloor : 0);

    static double Benefit(ShopPurchase purchase)
    {
        var bonuses=purchase.Provides?.Bonuses?.Component;
        if(bonuses==null) return 0.01;
        double benefit=0;
        foreach(var bonus in bonuses)
        {
            string stat=bonus.Stat.Name;
            if(bonus.Condition?.IsMet==false) continue;
            if(stat.Contains("Interval") || stat.Contains("XPGained") || stat.Contains("Chance") || stat.Contains("Quantity"))
                benefit+=Math.Min(0.8,Math.Abs(bonus.Value)*(bonus.Stat.IsPercent ? 1 : 0.05));
        }
        return Math.Max(0.01,benefit);
    }

    static double GoldTime(BankEntity bank,ShopPurchase purchase)
    {
        double seconds=0;
        foreach(var group in purchase.Costs.Currencies.GroupBy(c=>c.Currency))
        {
            double amount=group.Sum(c=>(double)c.Quantity);
            seconds+=Math.Max(0,amount-Spendable(bank,group.Key))/BankSales.GoldPerSecond + amount/20;
        }
        return seconds;
    }

    static double UpcomingSeconds(Game game,ShopPurchase purchase,string focus,IReadOnlyList<SkillCandidate> candidates=null)
    {
        string skill=SkillFor(purchase);
        var xp=game.LeveledEntities.FirstOrDefault(s=>s.Id=="MelvorBase:"+skill)?.Experience;
        if(xp==null || xp.IsAtLevelCap) return 0;
        bool prioritized=focus==skill || focus=="All skills";
        int level=Math.Min(xp.LevelCap,xp.Level+3);
        var next=candidates?.FirstOrDefault(c=>c.Skill==skill && !c.OpensSkill && c.ExactCycles>0);
        double forecast=prioritized?900:450;
        if(next!=null)
        {
            double currentGap=xp.Table.GetXpForLevel(next.Level)-xp.Xp;
            double futureGap=xp.Table.GetXpForLevel(level)-xp.Xp;
            if(currentGap>0 && double.IsFinite(next.EstimatedSeconds))
                forecast=Math.Clamp(next.EstimatedSeconds*futureGap/currentGap,30,7200)*(prioritized?1:0.5);
        }
        return forecast;
    }

    static double Payback(Game game,BankEntity bank,ShopPurchase purchase,string focus,double work=0,
        IReadOnlyList<SkillCandidate> candidates=null) =>
        UpcomingSeconds(game,purchase,focus,candidates)*Math.Min(0.8,Benefit(purchase))-GoldTime(bank,purchase)-work;

    internal static GoalRunner.Goal MaterialGoal(Game game,SupplyChain.Book book,ShopPurchase purchase,
        (ActionStep Step,string Item,long Target) phase)
    {
        var item=game.Data.GetDataRegistryOutput<GamesByMalcs.Melvor2.Data.Items.Item>().GetObjectById(phase.Item);
        string name=$"{phase.Target:N0} {item.DisplayName.GetPluralText((int)Math.Min(int.MaxValue,phase.Target))} for {purchase.DisplayName.Text}";
        return new GoalRunner.Goal(name,()=>book.Stock(phase.Item)>=phase.Target,
            ()=>(int)Math.Clamp(phase.Target-book.Stock(phase.Item),0,int.MaxValue),new Dictionary<string,long>(),
            book.Stock,id=>false,_=>null,phase.Step,()=>!game.ActionManager.ActiveActions.Any()) {
                ToolPurchaseId=purchase.Id,
                Observe=()=>book.Stock(phase.Item),
                SecondsPerRun=phase.Step.SecondsPerItem,
                NextAction="Recheck the material route for "+purchase.DisplayName.Text
            };
    }

    internal static string AvailableKey(Game game,string focus) =>
        string.Join("|",Eligible(game,focus).Select(p=>p.Id).OrderBy(id=>id,StringComparer.Ordinal));

    internal static bool CanBuy(Game game,BankEntity bank,string focus) =>
        Eligible(game,focus).Any(p=>HaveItems(bank,p) && p.Costs.Currencies.GroupBy(c=>c.Currency)
            .All(group=>Spendable(bank,group.Key)>=group.Sum(cost=>(decimal)cost.Quantity)));

    internal static string Buy(Game game, BankEntity bank, string focus,bool commit=true,string activeFunding=null,string preferred=null)
        =>BuyWithRoutes(game,bank,focus,commit,activeFunding,preferred,null);

    internal static string BuyWithRoutes(Game game,BankEntity bank,string focus,bool commit,string activeFunding,string preferred,
        Func<string,bool> routeAvailable)
    {
        if (!game.Entities.TryGetObjectById("MelvorBase:Shop", out var entity) || entity is not ShopEntity shop) return null;
        var funding = new List<ShopPurchase>();
        var eligible=Eligible(game,focus).OrderByDescending(p=>p.Id==preferred)
            .ThenByDescending(p=>SkillFor(p)==focus).ThenByDescending(p=>Payback(game,bank,p,focus)).ToArray();
        foreach (var purchase in eligible)
        {
            if (!HaveItems(bank,purchase)) continue;
            var shortfalls = purchase.Costs.Currencies.GroupBy(cost => cost.Currency)
                .Where(group => Spendable(bank,group.Key) < group.Sum(cost => (decimal)cost.Quantity)).ToArray();
            if (shortfalls.Length != 0)
            {
                if (shortfalls.Length == 1 && shortfalls[0].Key.LocalId == "GoldPieces") funding.Add(purchase);
                continue;
            }
            var result=PlannedTransaction.Propose("Buy "+purchase.DisplayName.Text,()=>{
                if(shop.Shop.IsPurchased(purchase) || !HaveItems(bank,purchase) ||
                    purchase.Costs.Currencies.GroupBy(c=>c.Currency).Any(g=>Spendable(bank,g.Key)<g.Sum(c=>(long)c.Quantity)))
                    return null;
                shop.Shop.ProcessPurchase(purchase,1);
                return shop.Shop.IsPurchased(purchase)?"Bought "+purchase.DisplayName.Text:null;
            },commit);
            if(result!=null) return result;
        }
        if (funding.OrderByDescending(p=>p.Id==preferred).FirstOrDefault() is { } target)
        {
            var gold = target.Costs.Currencies.Where(cost => cost.Currency.LocalId=="GoldPieces").ToArray();
            long shortage = BankSpace.Shortage(gold.Sum(cost => (long)cost.Quantity),bank.Wallet.GetQuantity(gold[0].Currency));
            var reserved=target.Costs.Items.Select(cost=>cost.Item.Id);
            return BankSales.FundUpgrade(game,bank,gold[0].Currency,shortage,target.DisplayName.Text,reserved,commit,activeFunding,routeAvailable);
        }
        return null;
    }

    internal static GoalRunner.Goal EarnMissingGold(Game game,BankEntity bank,string focus,string preferred,Func<string,bool> routeAvailable=null)
    {
        foreach(var target in Eligible(game,focus).OrderByDescending(p=>p.Id==preferred)
            .ThenByDescending(p=>Payback(game,bank,p,focus)))
        {
            if(!HaveItems(bank,target)) continue;
            var shortfall=target.Costs.Currencies.GroupBy(c=>c.Currency)
                .Where(group=>Spendable(bank,group.Key)<group.Sum(c=>(decimal)c.Quantity)).ToArray();
            if(shortfall.Length!=1 || shortfall[0].Key.LocalId!="GoldPieces") continue;
            var gold=shortfall[0].Key;
            long missing=BankSpace.Shortage(shortfall[0].Sum(c=>(long)c.Quantity),bank.Wallet.GetQuantity(gold));
            var reserved=target.Costs.Items.Select(cost=>cost.Item.Id);
            var earn=BankSales.EarnUpgrade(game,bank,gold,missing,target.DisplayName.Text,reserved,routeAvailable);
            if(earn!=null) return earn with { ToolPurchaseId=target.Id };
        }
        return null;
    }

    internal static GoalRunner.Goal Prepare(Game game, BankEntity bank, string focus, string onlyPurchase = null)
    {
        SupplyChain.Book book=null;
        GoalRunner.Goal best=null;
        double bestScore=double.NegativeInfinity;
        foreach (var purchase in Eligible(game,focus))
        {
            if (onlyPurchase!=null && purchase.Id!=onlyPurchase) continue;
            if (HaveItems(bank,purchase) || purchase.Costs.Currencies.GroupBy(c=>c.Currency).Any(group=>
                    group.Key.LocalId!="GoldPieces" && bank.Wallet.GetQuantity(group.Key)<group.Sum(cost=>(decimal)cost.Quantity))) continue;
            book ??=new SupplyChain.Book(game,bank);
            var costs=purchase.Costs.Items.GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity)+InventoryReservations.ForConsumption(g.Key,purchase.Id));
            if (!book.PlanBatch(costs,1,book.Stock,out var phase,out _,out var seconds) || phase.Step?.CanStart()!=true) continue;
            double score=Payback(game,bank,purchase,focus,seconds);
            if(score>bestScore) {
                bestScore=score;
                best=MaterialGoal(game,book,purchase,phase) with {
                    NextAction=$"Recheck {purchase.DisplayName.Text}. Estimated acquisition {GoalRunner.Duration(seconds+GoldTime(bank,purchase))}, " +
                        $"time saved {GoalRunner.Duration(UpcomingSeconds(game,purchase,focus)*Math.Min(.8,Benefit(purchase)))}."
                };
            }
        }
        return best;
    }

    internal static GoalRunner.Goal PrepareTraining(Game game, BankEntity bank, string focus,
        IReadOnlyList<SkillCandidate> candidates, string onlyPurchase = null)
    {
        SupplyChain.Book book=null;
        GoalRunner.Goal best=null;
        double bestScore=double.NegativeInfinity;
        foreach (var purchase in Eligible(game,focus))
        {
            if (onlyPurchase!=null && purchase.Id!=onlyPurchase) continue;
            if (HaveItems(bank,purchase) || purchase.Costs.Currencies.GroupBy(c=>c.Currency).Any(group=>
                    group.Key.LocalId!="GoldPieces" && bank.Wallet.GetQuantity(group.Key)<group.Sum(cost=>(decimal)cost.Quantity))) continue;
            book ??= new SupplyChain.Book(game,bank,allowTraining:true);
            var costs=purchase.Costs.Items.GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity)+InventoryReservations.ForConsumption(g.Key,purchase.Id));
            if (!book.PlanBatch(costs,1,book.Stock,out _,out var gates,out var supplyTime) || gates.Count==0) continue;
            foreach(var gate in gates.GroupBy(g=>g.Component).Select(g=>g.MaxBy(level=>level.Level)))
            {
                var xp=gate.Component;
                var candidate=candidates.Where(c=>!c.OpensSkill && c.Skill==xp.Entity.LocalId &&
                    c.Level>xp.Level && c.ExactCycles>0 && double.IsFinite(c.EstimatedSeconds))
                    .OrderBy(c=>c.EstimatedSeconds).FirstOrDefault();
                if(candidate==null) continue;

                int milestone=Math.Min(candidate.Level,gate.Level);
                double fullXp=xp.Table.GetXpForLevel(candidate.Level)-xp.Xp;
                if(fullXp<=0) continue;
                double xpPerRun=fullXp/candidate.ExactCycles;
                if(!double.IsFinite(xpPerRun) || xpPerRun<=0) continue;
                int Remaining()=> (int)Math.Clamp(Math.Ceiling((xp.Table.GetXpForLevel(milestone)-xp.Xp)/xpPerRun),0,int.MaxValue);
                double gateTime=candidate.EstimatedSeconds*(xp.Table.GetXpForLevel(gate.Level)-xp.Xp)/fullXp;
                double score=Payback(game,bank,purchase,focus,supplyTime+gateTime,candidates);
                if(score<=bestScore) continue;
                bestScore=score;
                best=candidate.Goal with {
                    Name=$"{candidate.Skill} {milestone} for {purchase.DisplayName.Text} (requires {candidate.Skill} {gate.Level})",
                    Complete=()=>xp.Level>=milestone,
                    Remaining=Remaining,
                    SecondsPerRun=candidate.EstimatedSeconds/Math.Ceiling(candidate.ExactCycles),
                    NextAction="Recheck the material route for "+purchase.DisplayName.Text,
                    ToolPurchaseId=purchase.Id
                };
            }
        }
        return best;
    }
}
