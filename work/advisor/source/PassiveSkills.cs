using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Core.InventoryWalletTransactions;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Farming.Statistics;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Entities.Ranching;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static partial class PassiveSkills
{
    internal static string RequestedCrop { get; set; }
    static bool MatchesCrop(Item item) => !string.IsNullOrWhiteSpace(RequestedCrop) &&
        new[]{item.Id,item.LocalId,item.DisplayName.GetPluralText(1),item.DisplayName.GetPluralText(2)}
            .Contains(RequestedCrop,StringComparer.OrdinalIgnoreCase);
    internal const int Priority=1;
    internal static (double Value,double Delay) ProjectProjection(Game game,BankEntity bank,string skill)
    {
        double Price(Item item)=>item.SellsFor?.Currency?.LocalId=="GoldPieces"?bank.ItemSales.GetItemStats(item).PricePerItem.Value:0;
        if(skill=="Farming" && game.Entities.TryGetObjectById("MelvorBase:Farming",out var farm) && farm is FarmingEntity farming) {
            var plots=farming.Passive.ActivePlots.Values.Where(p=>p.IsPurchased).ToArray();
            var crop=farming.Passive.ActiveCategories.Values.Where(c=>Met(c.Data.Requirements)&&Met(c.Data.DisplayRequirements))
                .SelectMany(c=>c.Recipes).Where(r=>Met(r.Requirements)&&Met(r.DisplayRequirements))
                .Select(r=>(Delay:Math.Max(1,r.BaseInterval/1000d),Value:r.BaseExperience+
                    .12*Math.Max(0,r.Product.Quantity*Price(r.Product.Item)-r.Ingredients.Items.Sum(i=>i.Quantity*Price(i.Item)))))
                .OrderByDescending(r=>r.Value/r.Delay).FirstOrDefault();
            double yieldFactor=crop.Delay>0?Math.Clamp(crop.Value/crop.Delay,.25,2):.5;
            return ((plots.Length==0?2.0:plots.All(p=>p.PlantedRecipe==null)?1.4:1)*yieldFactor,
                crop.Delay>0?crop.Delay:60);
        }
        if(skill=="Ranching" && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var ranch) && ranch is RanchingEntity ranching) {
            var herd=Herd(ranching.Passive).ToArray();
            var candidates=herd.Length>0?herd.Select(a=>a.Recipe):ranching.Passive.ActiveLand.Values
                .SelectMany(l=>l.DummyActiveEnclosures.Keys).SelectMany(p=>p.Animals).Where(AnimalOpen).Distinct();
            var output=candidates.Select(a=>(Delay:Math.Max(1,a.ProductInterval/1000d),Value:a.BaseExperience+
                .12*Math.Max(0,a.Products.Sum(p=>p.Quantity*Price(p.Item))-a.Eats.Sum(p=>p.Quantity*Price(p.Item)))))
                .OrderByDescending(a=>a.Value/a.Delay).FirstOrDefault();
            double yieldFactor=output.Delay>0?Math.Clamp(output.Value/output.Delay,.25,2):.5;
            return ((herd.Length==0?2.1:1.2)*yieldFactor,output.Delay>0?output.Delay:60);
        }
        return (1,60);
    }
    internal static IEnumerable<(Item Item,int Amount,double Seconds,string Skill)> Forecast(Game game)
    {
        if(RuntimeState.Options.Farming && game.Entities.TryGetObjectById("MelvorBase:Farming",out var e) && e is FarmingEntity farming)
            foreach(var plot in farming.Passive.ActiveCategories.Values.SelectMany(c=>c.Plots)) {
                var product=plot.ReadyToHarvestProduct ?? plot.PlantedRecipe?.Product;
                if(!plot.IsPurchased || product?.Item==null || product.Quantity<=0) continue;
                var timer=plot.State.Timer;
                if(plot.CanHarvest) yield return (product.Item,product.Quantity,0,"Farming");
                else if(timer?.IsRunning==true && timer.WaitTicks>0)
                    yield return (product.Item,product.Quantity,Math.Max(0,timer.WaitTime*timer.TicksLeft/timer.WaitTicks/1000),"Farming");
            }
        if(RuntimeState.Options.Ranching && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var ranch) &&
            ranch is RanchingEntity ranching && ranching.Passive.ProductTimer is { IsRunning:true, WaitTicks:>0 } payment) {
            double seconds=Math.Max(0,payment.WaitTime*payment.TicksLeft/payment.WaitTicks/1000);
            foreach(var product in ranching.Passive.GetTotalItemsProduced(false))
                if(product.Value>=1 && double.IsFinite(product.Value))
                    yield return (product.Key,(int)Math.Min(int.MaxValue,Math.Floor(product.Value)),seconds,"Ranching");
        }
    }
    internal static IEnumerable<Item> FundingProducts(Game game)
    {
        if(RuntimeState.Options.Farming && game.Entities.TryGetObjectById("MelvorBase:Farming",out var farm)
            && farm is FarmingEntity farming)
            foreach(var plot in farming.Passive.ActiveCategories.Values.SelectMany(category=>category.Plots))
                if(plot.IsPurchased && plot.SelectedRecipe is { } crop) yield return crop.Product.Item;
        if(RuntimeState.Options.Ranching && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var ranch)
            && ranch is RanchingEntity ranching)
            foreach(var land in ranching.Passive.ActiveLand.Values)
                if(land.ActiveEnclosure is { } enclosure)
                    foreach(var node in enclosure.ActiveAnimals.SelectMany(animal=>animal.Stats.Products.Values))
                        yield return node.Value.Item;
    }

    internal static IEnumerable<string> ProtectedInputs(Game game)
    {
        if(RuntimeState.Options.Farming && game.Entities.TryGetObjectById("MelvorBase:Farming",out var farm) && farm is FarmingEntity farming)
            foreach(var plot in farming.Passive.ActivePlots.Values.Where(p=>p.IsPurchased)) {
                if(plot.SelectedRecipe is { } crop)
                    foreach(var input in crop.Stats.ItemCost.Values) yield return input.Value.Item.Id;
            }
        if(RuntimeState.Options.Ranching && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var ranch) && ranch is RanchingEntity ranching)
            foreach(var input in Herd(ranching.Passive).SelectMany(a=>a.Stats.Eats.Values))
                yield return input.Value.Item.Id;
    }

    internal static IEnumerable<ItemQuantity> UpkeepInputs(Game game)
    {
        var inputs=new List<ItemQuantity>();
        if(RuntimeState.Options.Farming && game.Entities.TryGetObjectById("MelvorBase:Farming",out var grower) && grower is FarmingEntity farm)
            inputs.AddRange(farm.Passive.ActivePlots.Values.Where(p=>p.IsPurchased && p.SelectedRecipe!=null)
                .SelectMany(p=>p.SelectedRecipe.Stats.ItemCost.Values).Select(n=>n.Value));
        if(RuntimeState.Options.Ranching && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var rancher) && rancher is RanchingEntity ranch)
            inputs.AddRange(Herd(ranch.Passive).SelectMany(a=>a.Stats.Eats.Values).Select(n=>n.Value));
        return inputs.GroupBy(i=>i.Item).Select(g=>new ItemQuantity(g.Key,(int)Math.Clamp(g.Sum(q=>(long)q.Quantity),0,int.MaxValue)));
    }

    public static string Poll(Game game, string focus = "All skills")
        => PollUpkeep(game,allowProjects:true,focus:focus);

    internal static string PollUpkeep(Game game,bool allowProjects=false,string focus="All skills",Item requiredProduct=null,bool mastery=false)
    {
        using var supplies=InventoryReservations.Use(InventoryReservations.PassiveOwner);
        if (!game.Entities.TryGetObjectById("MelvorBase:Bank", out var entity) || entity is not BankEntity bank)
            return "Waiting for the bank.";
        var results = new List<string>();
        var pages = game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        bool allSkills=focus=="All skills";
        bool herbsOnly=focus=="Herblore";
        var targets=allSkills?null:UnlockSkills.Targets(game,focus);
        bool Available(string id) => pages.TryGetObjectById(id, out var page) &&
            Met(page.Requirements) && Met(page.DisplayRequirements);
        if (RuntimeState.Options.Farming && (allSkills || herbsOnly || targets.Contains("Farming")) &&
            Available("MelvorBase:Farming") && game.Entities.TryGetObjectById("MelvorBase:Farming",out var farm) && farm is FarmingEntity farming)
        {
            var herbs = new HashSet<FarmingRecipe>();
            if ((allSkills || herbsOnly) && pages.TryGetObjectById("MelvorBase:Herblore",out var herblore))
            {
                foreach (var group in new[]{herblore.Requirements,herblore.DisplayRequirements}.Where(g=>!Met(g)))
                    foreach (var gate in group.Conditions.OfType<FarmingRecipeHarvestedStatisticCondition>().Where(c=>!c.IsMet))
                        herbs.Add(gate.Recipe);
            }
            results.Add(Farm(farming, bank, herbs,FarmDemand(game,bank,farming),allowProjects && RuntimeState.Options.FarmingUpgrades,herbsOnly,requiredProduct,mastery));
        }
        if ((requiredProduct==null || mastery || focus=="Ranching") && RuntimeState.Options.Ranching && (allSkills || targets.Contains("Ranching")) &&
            Available("MelvorBase:Ranching") && game.Entities.TryGetObjectById("MelvorBase:Ranching",out var ranch) && ranch is RanchingEntity ranching)
            results.Add(Ranch(ranching.Passive,bank,allowProjects));
        return string.Join("  |  ", results);
    }

    static bool Met(ConditionGroup group) => group == null || group.AreMet;
    static bool Locked(BankEntity bank, Item item) => RuntimeState.Options.BlocksConsumption(item.Id) ||
        bank.Inventory.Stacks.Any(s => s.Item == item && s.IsLocked);
    static bool Payable(BankEntity bank, InventoryWalletTransaction transaction) =>
        transaction.Items.Removals.GroupBy(cost=>cost.Item).All(group=>!Locked(bank,group.Key) &&
            bank.Inventory.GetQuantity(group.Key)-InventoryReservations.ForConsumption(group.Key.Id)>=group.Sum(c=>(long)c.Quantity)) &&
        transaction.Currencies.TotalCurrency.All(c=>c.Value>=0 || c.Key.LocalId!="GoldPieces" ||
            BankSpace.Shortage(-c.Value,bank.Wallet.GetQuantity(c.Key))==0) &&
        transaction.Validate() == InventoryWalletTransactionResult.Success;

    internal static (GoalRunner.Goal Goal,string Transaction) Prepare(Game game,BankEntity bank,Func<GoalRunner.Goal,bool> available,
        Func<string,bool> routeAvailable,bool commit=true,string activeFunding=null)
        => PrepareFocused(game,bank,available,routeAvailable,commit,activeFunding,null);

    internal static (GoalRunner.Goal Goal,string Transaction) PrepareFocused(Game game,BankEntity bank,Func<GoalRunner.Goal,bool> available,
        Func<string,bool> routeAvailable,bool commit,string activeFunding,string focus,bool projectsOnly=false,FarmingRecipe requiredCrop=null,
        RanchingAnimal requiredAnimal=null,Item requiredAnimalProduct=null,int requiredAnimalCount=1,bool requireSameEnclosure=true,bool upkeepOnly=false)
    {
        using var supplies=InventoryReservations.Use(InventoryReservations.PassiveOwner);
        bool allSkills=focus==null || focus=="All skills";
        bool herbsOnly=focus=="Herblore";
        if(!allSkills && !herbsOnly && focus!="Farming" && focus!="Ranching") return default;
        var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
        bool Open(string id)=>pages.TryGetObjectById(id,out var page) && Met(page.Requirements) && Met(page.DisplayRequirements);
        var supply=new Lazy<SupplyChain.Book>(()=>new SupplyChain.Book(game,bank));
        string sale=null;
        GoalRunner.Goal For(string purpose,IEnumerable<InventoryWalletTransaction> transactions,IEnumerable<ItemQuantity> food,
            Func<string> purchase=null)
        {
            var book=supply.Value;
            var parts=transactions.Where(x=>x!=null).ToArray();
            var stock=food?.ToArray()??Array.Empty<ItemQuantity>();
            var costs=parts.SelectMany(x=>x.Items.Removals).Concat(stock)
                .GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity));
            var reserved=costs.Keys;
            if(costs.Any(c=>RuntimeState.Options.BlocksConsumption(c.Key) ||
                bank.Inventory.Stacks.Any(s=>s.Item.Id==c.Key && s.IsLocked))) return null;
            var currencies=parts.SelectMany(x=>x.Currencies.TotalCurrency).GroupBy(c=>c.Key)
                .Select(g=>(Currency:g.Key,Missing:g.Key.LocalId=="GoldPieces" ? BankSpace.Shortage(-g.Sum(c=>c.Value),bank.Wallet.GetQuantity(g.Key)) : -g.Sum(c=>c.Value)-bank.Wallet.GetQuantity(g.Key))).Where(c=>c.Missing>0).ToArray();
            if(currencies.Any(c=>c.Currency.LocalId!="GoldPieces")) return null;
            if(book.PlanUsableBatch(costs,1,book.UsableStock,out var phase) && phase.Step?.CanStart()==true)
            {
                long Usable(string id)=>Math.Max(0,book.Stock(id)-InventoryReservations.ForConsumption(id,InventoryReservations.PassiveOwner));
                double Count()=>Usable(phase.Item);
                string item=phase.Item.Split(':').Last();
                var goal=new GoalRunner.Goal($"{purpose}: gather {phase.Target:N0} {item}",()=>Count()>=phase.Target,
                    ()=>(int)Math.Clamp(phase.Target-Count(),0,int.MaxValue),new Dictionary<string,long>(),book.Stock,_=>false,_=>null,
                    phase.Step,()=>!game.ActionManager.ActiveActions.Any()) { Observe=Count,SecondsPerRun=phase.Step.SecondsPerItem,
                    RetryKey="passive:"+phase.Item+":"+phase.Step.Name,ReservationOwner=InventoryReservations.PassiveOwner };
                return available(goal)?goal:null;
            }
            if(currencies.Length==1 && costs.All(c=>book.UsableStock(c.Key)>=c.Value))
            {
                var need=currencies[0];
                sale=BankSales.FundUpgrade(game,bank,need.Currency,need.Missing,purpose,reserved,commit,activeFunding,routeAvailable);
                if(sale!=null) return null;
                var earn=BankSales.EarnUpgrade(game,bank,need.Currency,need.Missing,purpose,reserved,routeAvailable);
                if(available(earn))return earn;
            }
            if(purchase!=null && currencies.Length==0 && costs.All(c=>book.UsableStock(c.Key)>=c.Value) && parts.All(t=>Payable(bank,t)))
                sale=PlannedTransaction.Propose("Prepare "+purpose,()=>{
                    using var inputs=InventoryReservations.Use(InventoryReservations.PassiveOwner);
                    return parts.All(t=>Payable(bank,t)) && costs.All(c=>book.UsableStock(c.Key)>=c.Value)?purchase():null;
                },commit);
            return null;
        }
        (GoalRunner.Goal Goal,string Transaction) PrepareRanch()
        {
            if((projectsOnly && !RuntimeState.Options.RanchingUpgrades || !RuntimeState.Options.Ranching && !RuntimeState.Options.RanchingUpgrades && !RuntimeState.Options.BuyRanchAnimals) || !Open("MelvorBase:Ranching") ||
                !game.Entities.TryGetObjectById("MelvorBase:Ranching",out var ranch) || ranch is not RanchingEntity ranching)
                return default;
            foreach(var job in RanchJobs(ranching.Passive,bank,expand:true, projectsOnly:projectsOnly,upkeepOnly:upkeepOnly,requiredAnimal:requiredAnimal,requiredProduct:requiredAnimalProduct,requiredCount:requiredAnimalCount,sameEnclosure:requireSameEnclosure)) {
                var goal=For(job.Name,job.Costs,job.Feed,job.Execute);
                if(goal!=null || sale!=null)return (goal,sale);
            }
            return default;
        }
        if(focus=="Ranching") return PrepareRanch();
        if((RuntimeState.Options.Farming || RuntimeState.Options.FarmingUpgrades) && Open("MelvorBase:Farming") &&
            game.Entities.TryGetObjectById("MelvorBase:Farming",out var farm) && farm is FarmingEntity farming)
        {
            if(!upkeepOnly && RuntimeState.Options.FarmingUpgrades)
            foreach(var category in farming.Passive.ActiveCategories.Values.Where(c=>Met(c.Data.Requirements)&&Met(c.Data.DisplayRequirements) &&
                (!herbsOnly || IsHerbloreCategory(c)) &&
                (requiredCrop==null || c.Recipes.Contains(requiredCrop))))
            foreach(var plot in category.Plots.Where(p=>(category.PurchasedPlotCount==0 ||
                projectsOnly && category.Plots.Any(x=>x.IsPurchased) && !category.Plots.Any(x=>x.IsPurchased && x.State.CanPlant)) &&
                !p.IsPurchased && p.State.CanPurchase &&
                Met(p.Plot.Requirements)&&Met(p.Plot.DisplayRequirements)).Take(1))
            {
                var goal=For("Build "+plot.Plot.DisplayName.Text,new[]{farming.Passive.GetCostsTransaction(plot.Plot.Costs)},null,()=>{
                    plot.Purchase();
                    return plot.IsPurchased?"Built "+plot.Plot.DisplayName.Text:null;
                });
                if(goal!=null || sale!=null) return (goal,sale);
            }
            if(!projectsOnly && RuntimeState.Options.Farming) {
                var restock=PrepareFarm(game,bank,farming,supply.Value,available,routeAvailable,commit,activeFunding,requiredCrop,herbsOnly);
                if(restock.Goal!=null || restock.Transaction!=null) return restock;
            }
        }
        return allSkills?PrepareRanch():default;
    }

    static bool IsHerbloreCategory(ActiveFarmingCategory category)=>category.Data.LocalId is "Herbs" or "CompostBins";

    static string Farm(FarmingEntity farming, BankEntity bank, HashSet<FarmingRecipe> priority,HashSet<Item> demand,bool allowProjects,bool herbsOnly,Item requiredProduct,bool mastery)
    {
        var passive = farming.Passive;
        int growing = 0;
        int empty = 0;
        string plantingHelp="";
        bool compostAvailable=StockCompost(bank)>0;
        foreach (var category in passive.ActiveCategories.Values.OrderByDescending(c=>compostAvailable && c.Data.LocalId=="Herbs"))
        {
            if (herbsOnly && !IsHerbloreCategory(category) || !Met(category.Data.Requirements) || !Met(category.Data.DisplayRequirements) ||
                requiredProduct!=null && !category.Recipes.Any(r=>r.Product.Item==requiredProduct)) continue;
            foreach (var plot in category.Plots)
            {
                if (!plot.IsPurchased)
                {
                    // Open the first affordable slot for a crop category before expanding it.
                    var costs=plot.Plot.Costs;
                    if(!allowProjects && (costs.Items.Any(c=>c.Quantity>0) || costs.Currencies.Any(c=>c.Quantity>0))) continue;
                    if ((category.PurchasedPlotCount>0 && (costs.Items.Any(c=>c.Quantity>0) || costs.Currencies.Any(c=>c.Quantity>0))) ||
                        !plot.State.CanPurchase || !Met(plot.Plot.Requirements) ||
                        !Met(plot.Plot.DisplayRequirements) || !Payable(bank,passive.GetCostsTransaction(plot.Plot.Costs))) continue;
                    plot.Purchase();
                }
                if(requiredProduct!=null && (plot.ReadyToHarvestProduct ?? plot.PlantedRecipe?.Product) is { } product &&
                    product.Item!=requiredProduct) continue;
                if (plot.CanHarvest) plot.Harvest();
                if (plot.State.CanPlant)
                {
                    var choices=CropChoices(category,bank,priority.Contains,demand)
                        .Where(r=>requiredProduct==null || r.Product.Item==requiredProduct);
                    var recipe=choices.FirstOrDefault(r=>Payable(bank,passive.GetCostsTransaction(r.Ingredients)));
                    if (recipe != null)
                    {
                        if (plot.SelectedRecipe?.Recipe != recipe) plot.SelectRecipe(recipe);
                        ApplyCompost(passive,plot,bank);
                        if (plot.SelectedRecipe?.Recipe == recipe && plot.CanPlantSelectedRecipe() &&
                            Payable(bank,passive.GetRecipeCostsTransaction(plot.SelectedRecipe.Stats))) plot.Plant();
                    }
                    else if(plantingHelp.Length==0 && choices.FirstOrDefault() is { } candidate) {
                        string missing=MissingUpkeepItems(bank,candidate.Ingredients.Items);
                        if(missing.Length>0) plantingHelp=", planting needs "+missing;
                    }
                }
                if(!plot.State.CanPlant) ApplyCompost(passive,plot,bank);
                if (plot.CanWater && !plot.IsWatered) plot.Water();
                if (plot.State.CanPlant) empty++; else if (plot.IsPurchased) growing++;
            }
        }
        var mill = farming.GrainMill;
        if (requiredProduct==null && !herbsOnly && mill?.Data != null && Met(mill.Data.Requirements))
        {
            if (mill.ReadyToCollect?.Quantity > 0) mill.CollectReadyItems();
            if (!mill.IsActive)
            {
                foreach (var r in mill.ActiveRecipes.Values.OrderByDescending(r => r.Recipe.BaseExperience))
                {
                    if (!Met(r.Requirements) || !Met(r.DisplayRequirements) ||
                        !Met(r.Recipe.Category.Requirements) || !Met(r.Recipe.Category.DisplayRequirements)) continue;
                    var needs = r.Stats.ItemCost.Values.Select(n=>n.Value).GroupBy(c=>c.Item)
                        .Select(g => (item:g.Key, need:Math.Max(0,g.Sum(c=>c.Quantity) - mill.GrainMillInventory.GetQuantity(g.Key)))).ToList();
                    if (r.Stats.ItemCost.Values.Any(n=>Locked(bank,n.Value.Item)) ||
                        needs.Any(n=>n.need>0 && (bank.Inventory.GetQuantity(n.item)<n.need ||
                        mill.GrainMillInventory.GetMaxStackQuantityAvailable(n.item)<n.need))) continue;
                    foreach (var n in needs.Where(n=>n.need>0)) mill.DepositItemToGrainMill(n.item,n.need);
                    if (!mill.CanCreateRecipe(r)) continue;
                    mill.SelectRecipe(r);
                    if (mill.SelectedRecipe==r) mill.ToggleGrainMillTimer(true);
                    break;
                }
            }
        }
        string prerequisite = priority.Count > 0 ? " (Herblore needs " + string.Join(", ",priority.Select(r=>r.DisplayName.Text)) + ")" : "";
        var herbs=passive.ActiveCategories.Values.FirstOrDefault(c=>c.Data.LocalId=="Herbs");
        var compost=passive.ActiveCategories.Values.FirstOrDefault(c=>c.Data.LocalId=="CompostBins");
        string herbsStatus=herbs?.Plots.Any(p=>p.IsPurchased)==true
            ? $", herbs {herbs.Plots.Count(p=>p.IsPurchased&&!p.State.CanPlant)}/{herbs.Plots.Count(p=>p.IsPurchased)}" : "";
        string compostStatus=compost?.Plots.Any(p=>p.IsPurchased)==true
            ? $", compost {StockCompost(bank):N0} in bank"+(compost.Plots.Any(p=>p.PlantedRecipe!=null)?" + processing":"") : "";
        return $"Farming: {growing} planted, {empty} empty" + herbsStatus + compostStatus + prerequisite + plantingHelp;
    }

    static string MissingUpkeepItems(BankEntity bank,IEnumerable<ItemQuantity> costs)
    {
        return string.Join(", ",costs.GroupBy(cost=>cost.Item).Select(group=>{
            var item=group.Key;
            long needed=group.Sum(cost=>(long)cost.Quantity);
            if(Locked(bank,item)) return item.DisplayName.GetPluralText(2)+" (protected)";
            long missing=needed-Math.Max(0,bank.Inventory.GetQuantity(item)-InventoryReservations.ForConsumption(item.Id));
            return missing>0?$"{missing:N0} {item.DisplayName.GetPluralText((int)Math.Min(missing,int.MaxValue))}":null;
        }).Where(message=>message!=null).Take(3));
    }

    static string Ranch(RanchingPassiveComponent ranch, BankEntity bank,bool allowProjects)
    {
        if (ranch.GetAnimalsRequiringPets()>0) ranch.PetAllAnimals();
        foreach(var animal in Herd(ranch).Where(a=>a.IsSick)) animal.CureIllness();
        for(int change=0;change<3;change++) {
            var job=RanchJobs(ranch,bank,expand:false,upkeepOnly:!allowProjects).FirstOrDefault(j=>j.Execute!=null && CanPayRanch(j,bank));
            if(job?.Execute() is not { } completed) break;
            RuntimeState.Log(completed);
        }
        var pens=ranch.ActiveLand.Values.Select(l=>l.ActiveEnclosure).Where(p=>p?.CurrentEnclosure!=null).ToArray();
        string feed=MissingUpkeepItems(bank,Herd(ranch).SelectMany(animal=>animal.Stats.Eats.Values).Select(value=>value.Value));
        int repairs=pens.Count(pen=>pen.Maintenance<.75);
        string pendingFeed=feed.Length>0?", feed needed: "+feed:"";
        string pendingRepairs=repairs>0?$", {repairs} awaiting repair":"";
        return $"Ranching: {pens.Sum(p=>p.ActiveAnimals.Count)} animals, {pens.Length} enclosures, {pens.Sum(p=>p.ActiveUpgrades.Count)} upgrades"+pendingFeed+pendingRepairs;
    }
}


