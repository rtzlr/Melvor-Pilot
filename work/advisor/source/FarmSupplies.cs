using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Core.InventoryWalletTransactions;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Farming.Statistics;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Ranching;
using GamesByMalcs.Melvor2.Entities.Shop;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static partial class PassiveSkills
{
    static bool IsCompost(Item item)=>item.Capabilities.TryGet<CompostCapability>(out _);

    static IEnumerable<FarmingRecipe> CropChoices(ActiveFarmingCategory category,BankEntity bank,Func<FarmingRecipe,bool> priority,
        HashSet<Item> demand)
    {
        return category.Recipes.Where(r=>Met(r.Requirements)&&Met(r.DisplayRequirements))
            .Where(r=>!IsCompost(r.Product.Item) || StockCompost(bank)<CompostTarget(category))
            .OrderByDescending(priority).ThenByDescending(r=>MatchesCrop(r.Product.Item))
            .ThenByDescending(r=>demand.Contains(r.Product.Item))
            .ThenBy(r=>demand.Contains(r.Product.Item)?bank.Inventory.GetQuantity(r.Product.Item):0)
            .ThenBy(r=>IsCompost(r.Product.Item)?r.Ingredients.Items.Sum(i=>i.Quantity/(double)Math.Max(1,r.Product.Quantity)):0)
            .ThenByDescending(r=>(double)r.BaseExperience/Math.Max(1,r.BaseInterval));
    }

    static int CompostTarget(ActiveFarmingCategory category)=>Math.Max(8,category.Plots.Count(p=>p.IsPurchased)*8);
    static long StockCompost(BankEntity bank)=>bank.Inventory.Stacks.Where(s=>!s.IsPlaceholder && !Locked(bank,s.Item) &&
        IsCompost(s.Item)).Sum(s=>(long)s.Quantity);

    static void ApplyCompost(FarmingPassiveComponent farm,ActiveFarmingPlot plot,BankEntity bank)
    {
        if(!plot.Plot.Category.CanCompost || plot.CurrentCompost!=null || plot.SelectedRecipe==null) return;
        var compost=farm.CompostItems.Where(c=>!Locked(bank,c) && bank.Inventory.GetQuantity(c)>InventoryReservations.ForConsumption(c.Id))
            .OrderByDescending(c=>c==plot.SelectedCompost)
            .ThenByDescending(c=>bank.Inventory.GetQuantity(c)).FirstOrDefault();
        if(compost==null) return;
        if(plot.SelectedCompost!=compost) plot.SelectCompost(compost);
        if(plot.CanCompost) plot.Compost();
    }

    static HashSet<Item> HerbDemand(Game game,BankEntity bank)
    {
        if(!game.Entities.TryGetObjectById("MelvorBase:Herblore",out var entity) || entity is not HerbloreEntity herbs)
            return new();
        return herbs.Action.ActiveRecipes.Values.Where(r=>Met(r.Requirements)&&Met(r.DisplayRequirements)&&
            Met(r.Category.Requirements)&&Met(r.Category.DisplayRequirements)&&
            Met(r.Recipe.PotionGroup.Requirements)&&Met(r.Recipe.PotionGroup.DisplayRequirements))
            .OrderByDescending(r=>r.Stats.Experience.XpToAdd.Value/Math.Max(1,r.Stats.Interval.Value))
            .Take(4).SelectMany(r=>r.Stats.ItemCost.Values).Where(n=>!Locked(bank,n.Value.Item) &&
                bank.Inventory.GetQuantity(n.Value.Item)<n.Value.Quantity*8L).Select(n=>n.Value.Item).ToHashSet();
    }

    static HashSet<Item> FarmDemand(Game game,BankEntity bank,FarmingEntity farming)
    {
        var need=HerbDemand(game,bank);
        if(RuntimeState.Options.Ranching && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var entity) && entity is RanchingEntity ranch)
            foreach(var group in Herd(ranch.Passive).SelectMany(a=>a.Stats.Eats.Values.Select(n=>n.Value)).GroupBy(c=>c.Item)) {
                if(bank.Inventory.GetQuantity(group.Key)>=group.Sum(c=>(long)c.Quantity)*3) continue;
                need.Add(group.Key);
                foreach(var mill in farming.GrainMill.ActiveRecipes.Values.Where(r=>r.Recipe.Product.Item==group.Key &&
                    Met(r.Requirements)&&Met(r.DisplayRequirements)).OrderBy(r=>r.Recipe.Ingredients.Items.Sum(i=>i.Quantity)).Take(1))
                    foreach(var input in mill.Recipe.Ingredients.Items) need.Add(input.Item);
            }
        var bins=farming.Passive.ActiveCategories.Values.Where(c=>c.Plots.Any(p=>p.IsPurchased))
            .SelectMany(c=>CropChoices(c,bank,_=>false,new HashSet<Item>())).Where(r=>IsCompost(r.Product.Item));
        var preferred=bins.OrderBy(r=>r.Ingredients.Items.Sum(i=>i.Quantity/(double)Math.Max(1,r.Product.Quantity))).FirstOrDefault();
        if(preferred!=null && !farming.Passive.ActivePlots.Values.Any(p=>p.PlantedRecipe?.Recipe==preferred))
            foreach(var input in preferred.Ingredients.Items.Where(i=>bank.Inventory.GetQuantity(i.Item)<i.Quantity))
                need.Add(input.Item);
        return need;
    }

    internal static (GoalRunner.Goal Goal,string Transaction) PrepareFarm(Game game,BankEntity bank,FarmingEntity farming,SupplyChain.Book book,
        Func<GoalRunner.Goal,bool> available,Func<string,bool> routeAvailable,bool commit,string activeFunding,FarmingRecipe requiredCrop=null,bool herbsOnly=false)
    {
        var farm=farming.Passive;
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        var needsHarvest=pages.TryGetObjectById("MelvorBase:Herblore",out var herblore)
            ? new[]{herblore.Requirements,herblore.DisplayRequirements}.Where(g=>g!=null && !g.AreMet).SelectMany(g=>g.Conditions)
                .OfType<FarmingRecipeHarvestedStatisticCondition>().Where(c=>!c.IsMet).Select(c=>c.Recipe).ToHashSet()
            : new HashSet<FarmingRecipe>();
        var demand=FarmDemand(game,bank,farming);
        var all=farm.ActiveCategories.Values.Where(c=>Met(c.Data.Requirements)&&Met(c.Data.DisplayRequirements)).ToArray();
        var crops=all.SelectMany(category=>CropChoices(category,bank,needsHarvest.Contains,demand)
            .Select(recipe=>(Category:category,Recipe:recipe))).ToArray();
        var empty=crops.Where(c=>(!herbsOnly || IsHerbloreCategory(c.Category)) && (requiredCrop==null || c.Recipe==requiredCrop) &&
            c.Category.Plots.Any(p=>p.State.CanPlant && p.IsPurchased)).ToArray();
        var requests=empty.Where(c=>!c.Category.Plots.Any(p=>p.PlantedRecipe?.Recipe==c.Recipe))
            .Where(c=>needsHarvest.Contains(c.Recipe) || MatchesCrop(c.Recipe.Product.Item) ||
                demand.Contains(c.Recipe.Product.Item) ||
                c.Category.Data.LocalId=="Herbs" && !c.Category.Plots.Any(p=>p.IsPurchased&&!p.State.CanPlant) ||
                IsCompost(c.Recipe.Product.Item) ||
                c.Recipe.Product.Item.LocalId=="Potato" && !c.Category.Plots.Any(p=>p.IsPurchased&&!p.State.CanPlant))
            .OrderByDescending(c=>needsHarvest.Contains(c.Recipe)).ThenByDescending(c=>MatchesCrop(c.Recipe.Product.Item))
            .ThenBy(c=>IsCompost(c.Recipe.Product.Item)).ToArray();
        foreach(var request in requests) {
            var recipe=request.Recipe;
            foreach(var input in recipe.Ingredients.Items.Where(i=>!Locked(bank,i.Item) && book.UsableStock(i.Item.Id)<i.Quantity)) {
                if(Forecast(game).Any(p=>p.Item==input.Item)) continue;
                string purpose="Plant "+recipe.DisplayName.Text;
                var sources=crops.Where(c=>(!herbsOnly || IsHerbloreCategory(c.Category)) &&
                    c.Recipe.Product.Item==input.Item && c.Category.Plots.Any(p=>p.IsPurchased&&p.State.CanPlant));
                foreach(var source in sources) {
                    var need=source.Recipe.Ingredients.Items.FirstOrDefault(i=>!Locked(bank,i.Item) && book.UsableStock(i.Item.Id)<i.Quantity);
                    if(need==null) continue;
                    var seed=GetFarmInput(game,bank,farm,book,need.Item,need.Quantity,"Grow "+input.Item.DisplayName.GetPluralText(2),
                        available,routeAvailable,commit,activeFunding);
                    if(seed.Goal!=null || seed.Transaction!=null) return seed;
                }
                var missing=GetFarmInput(game,bank,farm,book,input.Item,input.Quantity,purpose,available,routeAvailable,commit,activeFunding);
                if(missing.Goal!=null || missing.Transaction!=null) return missing;
            }
        }
        return default;
    }

    static (GoalRunner.Goal Goal,string Transaction) GetFarmInput(Game game,BankEntity bank,FarmingPassiveComponent farm,SupplyChain.Book book,
        Item item,int amount,string purpose,Func<GoalRunner.Goal,bool> available,Func<string,bool> routeAvailable,bool commit,string activeFunding)
    {
        if(BankSpace.Free(bank)==0 && book.Stock(item.Id)==0) return default;
        GoalRunner.Goal Supply(Item target,long quantity,ActionStep action,double rate)
        {
            if(action?.CanStart()!=true) return null;
            int Left()=>(int)Math.Clamp(quantity-book.Stock(target.Id),0,int.MaxValue);
            var goal=new GoalRunner.Goal(purpose+": "+target.DisplayName.GetPluralText((int)Math.Min(int.MaxValue,quantity)),
                ()=>Left()==0,Left,new Dictionary<string,long>(),book.Stock,_=>false,_=>null,action,
                ()=>!game.ActionManager.ActiveActions.Any()) {
                RetryKey="farm-input:"+target.Id+":"+action.Name,Observe=()=>book.Stock(target.Id),
                SecondsPerRun=rate>0?1/rate:action.SecondsPerItem,IsIntermediate=true,ReservationOwner=InventoryReservations.PassiveOwner,
                FindFood=RuntimeState.Options.Restock && action.FoodTarget!=null
                    ?()=>FoodSkills.FindRestock(game,bank,action.FoodTarget()):null
            };
            return available(goal)?goal:null;
        }
        var direct=book.Next(item.Id,checked(amount+InventoryReservations.ForConsumption(item.Id)),book.Stock);
        var crafted=Supply(game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(direct.Item??item.Id,out var output)?output:item,
            direct.Target,direct.Step,0);
        if(crafted!=null) return (crafted,null);
        var packs=game.Data.GetDataRegistryOutput<Item>().GetAllObjects().Where(p=>!Locked(bank,p) &&
            p.Capabilities.TryGet<OpenableCapability>(out var open) && Met(open.Requirements) &&
            (open.AlwaysDrops.Any(d=>d.Item==item)||open.DropTable?.Items.Any(d=>d.Item==item)==true)).ToHashSet();
        foreach(var pack in packs.OrderByDescending(p=>book.Stock(p.Id))) {
            if(book.UsableStock(pack.Id)==0 || BankSpace.Free(bank)<2) continue;
            int before=bank.Inventory.GetQuantity(pack);
            var result=PlannedTransaction.Propose("Open "+pack.DisplayName.GetPluralText(1)+" for "+purpose,()=>{
                if(Locked(bank,pack)||BankSpace.Free(bank)<2 || bank.Inventory.GetQuantity(pack)!=before || before<=InventoryReservations.ForConsumption(pack.Id,InventoryReservations.PassiveOwner)) return null;
                bank.ItemOpening.OpenItem(pack,1);
                return bank.Inventory.GetQuantity(pack)<before?"Opened "+pack.DisplayName.GetPluralText(1)+" for "+purpose:null;
            },commit);
            if(result!=null) return (null,result);
        }
        if(game.Entities.TryGetObjectById("MelvorBase:Shop",out var shopEntry) && shopEntry is ShopEntity shop) {
            foreach(var purchase in shop.Shop.ReadyToBuyPurchases.Where(p=>Met(p.Requirements)&&Met(p.DisplayRequirements)&&
                p.Provides?.Items.Any(i=>i.Item==item || packs.Contains(i.Item))==true)
                .OrderByDescending(p=>p.Provides.Items.Any(i=>i.Item==item))
                .ThenBy(p=>p.Costs.Currencies.Sum(c=>(double)c.Quantity))) {
                int count=shop.Shop.CapPurchaseQuantity(purchase,1);
                if(count<1) continue;
                var cost=farm.GetCostsTransaction(purchase.Costs);
                if(Payable(bank,cost)) {
                    var result=PlannedTransaction.Propose("Buy "+purchase.DisplayName.Text+" for "+purpose,()=>
                        Payable(bank,cost) && shop.Shop.ProcessPurchase(purchase,count)==InventoryWalletTransactionResult.Success?
                            "Bought "+purchase.DisplayName.Text+" for "+purpose:null,commit);
                    if(result!=null) return (null,result);
                }
                if(cost.Items.Removals.Any(c=>Locked(bank,c.Item)||book.Stock(c.Item.Id)<c.Quantity)) continue;
                var gap=cost.Currencies.TotalCurrency.Where(c=>c.Value<0 &&
                    RuntimeState.Spendable(bank.Wallet.GetQuantity(c.Key),c.Key.LocalId)<-c.Value).ToArray();
                if(gap.Length!=1 || gap[0].Key.LocalId!="GoldPieces") continue;
                var gp=gap[0].Key;
                long missing=BankSpace.Shortage(-gap[0].Value,bank.Wallet.GetQuantity(gp));
                var reserved=ToolUpgrades.ReservedItems(game).Concat(cost.Items.Removals.Select(i=>i.Item.Id));
                var sale=BankSales.Fund(game,bank,gp,missing,purpose,reserved,commit,activeFunding,waitForFull:true);
                if(sale!=null) return (null,sale);
                var earn=BankSales.Earn(game,bank,gp,missing,purpose,reserved,routeAvailable);
                if(earn!=null && available(earn)) return (earn,null);
            }
        }
        var routes=Gathering.SideIncome(game);
        if(game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById("MelvorBase:GoldPieces",out var gold))
            routes=routes.Concat(SpecialSkills.OtherIncome(game,bank,gold)).Concat(SpecialSkills.ThievingIncome(game,bank,gold));
        foreach(var source in routes.SelectMany(r=>r.Drops.Where(d=>d.Key==item||packs.Contains(d.Key))
            .Select(d=>(r.Step,Item:d.Key,Rate:d.Value))).Where(c=>c.Rate>0 && !Locked(bank,c.Item) &&
                (book.Stock(c.Item.Id)>0 || BankSpace.Free(bank)>0)).OrderByDescending(c=>c.Rate)) {
            var goal=Supply(source.Item,source.Item==item?checked(amount+InventoryReservations.ForConsumption(item.Id)):book.Stock(source.Item.Id)+1,source.Step,source.Rate);
            if(goal!=null) return (goal,null);
        }
        foreach(var target in new[]{item}.Concat(packs)) {
            var loot=SpecialSkills.LootGoal(game,bank,target,target==item?amount:bank.Inventory.GetQuantity(target)+1,routeAvailable);
            if(loot!=null && available(loot)) return (loot,null);
        }
        return default;
    }
}
