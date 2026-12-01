using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions.Conditions;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.MasteryGuild;
using GamesByMalcs.Melvor2.Components.Statistics;
using GamesByMalcs.Melvor2.Components.Toolbelt.Conditions;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Quests;
using GamesByMalcs.Melvor2.Entities.Shop;

internal static class WorkspacePlanner
{
    internal static string Catalog(Game game)
    {
        string Row(string kind,string id,string label,string details="") => string.Join("\t",new[]{kind,id,label,details}
            .Select(s=>(s??"").Replace('\t',' ').Replace('\r',' ').Replace('\n',' ')));
        string Conditions(params ConditionGroup[] groups)=>string.Join(" / ",groups.Where(g=>g!=null)
            .SelectMany(g=>g.Conditions).Select(c=>System.Text.RegularExpressions.Regex.Replace(
                c.GetTaskDescription(false,false),@"\[img[^\]]*\].*?\[/img\]|\[[^\]]*\]","").Trim()));
        var rows=new List<string>();
        var skills=game.Data.GetDataRegistryOutput<GamesByMalcs.Melvor2.GameMenus.Pages.SkillNavigationOption>();
        foreach(var skill in game.LeveledEntities.Where(s=>SkillAdvisor.SkillNames.Contains(s.LocalId))) {
            skills.TryGetObjectById(skill.Id,out var page);
            string unlock=Conditions(page?.Requirements,page?.DisplayRequirements);
            string label=$"Level {skill.Experience.Level}"+(page?.Requirements?.AreMet==false || page?.DisplayRequirements?.AreMet==false?" | Locked":"");
            rows.Add(Row("Skill",skill.Id,skill.LocalId,label+(unlock.Length==0?"":" | "+unlock)));
            if(skill is GameEntity entity && entity.Components.Values.OfType<MasteryGuildComponent>().FirstOrDefault() is { } guild)
                rows.Add(Row("Guild skill",skill.Id,skill.LocalId,
                    $"{guild.CurrentPoints:N0} of {guild.TotalTaskPoints:N0} Guild points | {label}"));
        }
        foreach(var item in game.Data.GetDataRegistryOutput<Item>().GetAllObjects())
            rows.Add(Row("Item",item.Id,item.DisplayName.GetPluralText(1)));
        foreach(var p in game.Data.GetDataRegistryOutput<ShopPurchase>().GetAllObjects().Where(p=>p.IsUpgrade&&p.DefaultBuyLimit==1))
            rows.Add(Row("Purchase",p.Id,p.DisplayName.Text, string.Join(" / ",new[]{
                Conditions(p.Requirements,p.DisplayRequirements),
                string.Join(", ",p.Costs.Items.Select(i=>$"{i.Quantity:N0} {i.Item.DisplayName.GetPluralText(i.Quantity)}")
                    .Concat(p.Costs.Currencies.Select(c=>$"{c.Quantity:N0} {c.Currency.DisplayName.Text}")))
            }.Where(s=>s.Length>0))));
        rows.Add(Row("Upgrade group",QueuePlans.TelescopeGroup,QueuePlans.TelescopeGroup,"Gather materials for the telescope upgrade line."));
        if(game.Entities.TryGetObjectById("MelvorBase:Bank",out var storage) && storage is BankEntity bank) {
            var planner=new MasteryPlanner(game,bank,null,null,null,null,null);
            foreach(var owner in game.LeveledEntities.Where(s=>SkillAdvisor.SkillNames.Contains(s.LocalId)).OfType<GameEntity>())
                foreach(var route in planner.Routes(owner)) {
                    string requirements=Conditions(route.Gates);
                    rows.Add(Row("Action",QueuePlans.ActivityKey(owner,route),route.Step.Name,
                        owner.LocalId+(route.Gates.Any(g=>g?.AreMet==false)?" | Locked":"")+
                        (requirements.Length>0?" | "+requirements:"")));
                }
        }
        foreach(var quest in game.Entities.GetAllObjects().OfType<QuestsEntity>().SelectMany(q=>q.Quests.ActiveQuests.Values))
            rows.Add(Row("Quest",quest.Data.Id,quest.DisplayName.Text,Conditions(quest.Requirements,quest.DisplayRequirements)));
        return string.Join("\n",rows);
    }

    internal enum Decision { Wait, Transaction, NeedsPlayer }
    internal sealed record Result(string Message, GoalRunner.Goal Goal=null, string Skill=null, bool Complete=false,
        bool Background=false,int Level=0,double Seconds=double.PositiveInfinity,Decision Kind=Decision.Wait,Item PassiveProduct=null,
        string NextStep=null,FarmingRecipe PassiveCrop=null,string MasteryTaskId=null);
    static readonly IReadOnlyDictionary<string,long> noCosts=new Dictionary<string,long>();
    internal static bool Matches(string target,string id,string name)=>string.Equals(target,id,StringComparison.OrdinalIgnoreCase) ||
        string.Equals(target,id.Split(':').Last(),StringComparison.OrdinalIgnoreCase) ||
        string.Equals(target,name,StringComparison.OrdinalIgnoreCase);

    internal static Result Plan(Game game,BankEntity bank,GoalWorkspace.Entry entry,bool commit,Func<string,bool> available,bool queueOnly=false,string preferredMasteryTask=null,long? gatherBaseline=null,Func<string,long> actionCount=null,bool protectQueueMaterials=false)
    {
        var draft=new PlannedTransaction();
        Result result;
        using(draft) result=Evaluate(game,bank,entry,false,available,queueOnly,preferredMasteryTask,gatherBaseline,actionCount,protectQueueMaterials);
        if(!draft.HasAction) return result;
        return result with {Kind=Decision.Transaction, Message=draft.Select(result.Message,commit)};
    }

    static Result Evaluate(Game game,BankEntity bank,GoalWorkspace.Entry entry,bool commit,Func<string,bool> available,bool queueOnly,string preferredMasteryTask,long? gatherBaseline,Func<string,long> actionCount,bool protectQueueMaterials)
    {
        var supply=new Lazy<SupplyChain.Book>(()=>new SupplyChain.Book(game,bank));
        var currency=game.Data.GetDataRegistryOutput<Currency>();
        currency.TryGetObjectById("MelvorBase:GoldPieces",out var gp);
        var skill=game.LeveledEntities.FirstOrDefault(s=>Matches(entry.Target,s.Id,s.Id.Split(':').Last()));
        Item FindItem()=>game.Data.GetDataRegistryOutput<Item>().GetAllObjects()
            .FirstOrDefault(i=>Matches(entry.Target,i.Id,i.DisplayName.GetPluralText(1)) ||
                Matches(entry.Target,i.Id,i.DisplayName.GetPluralText(2)));

        Result Stock(Item product,long count)
        {
            if(bank.Inventory.GetQuantity(product)>=count) return new("Stock target reached.",Complete:true);
            var book=supply.Value;
            var requirement=new Dictionary<string,long>{{product.Id,count}};
            book.PlanBatch(requirement,1,book.Stock,out var phase,out _,out double activeEstimate);
            var deliveries=PassiveSkills.Forecast(game).Where(c=>c.Item==product).OrderBy(c=>c.Seconds).ToArray();
            double wait=double.PositiveInfinity;
            long projected=bank.Inventory.GetQuantity(product);
            foreach(var delivery in deliveries) {
                projected+=delivery.Amount;
                if(projected>=count) { wait=delivery.Seconds; break; }
            }
            if(double.IsFinite(wait) && wait<=activeEstimate)
                return new($"Expected passive delivery of {product.DisplayName.GetPluralText(2)} in {GoalRunner.Duration(wait)}.",Background:true,Seconds:wait,PassiveProduct:product,
                    NextStep:"Pilot will check again as the delivery becomes available.");
            if(phase.Step!=null)
                return Phase(phase,$"Stock {count:N0} {product.DisplayName.GetPluralText((int)Math.Min(count,int.MaxValue))}") with {Seconds=activeEstimate};
            if(!protectQueueMaterials && RuntimeState.Options.Farming && (entry.Kind is "Item stock" or "Mastery" or "Guild points" or "Guild rank" || queueOnly) &&
                game.Entities.TryGetObjectById("MelvorBase:Farming",out var grower) && grower is FarmingEntity farm &&
                farm.Passive.ActiveCategories.Values.Any(c=>c.Recipes.Any(r=>r.Product.Item==product))) {
                bool Available(GoalRunner.Goal g)=>g!=null && available?.Invoke(g.RetryKey??g.Name)!=false;
                var crop=farm.Passive.ActiveCategories.Values.SelectMany(c=>c.Recipes).First(r=>r.Product.Item==product);
                var work=queueOnly || entry.Kind is "Mastery" or "Guild points" or "Guild rank"
                    ? PassiveSkills.PrepareFocused(game,bank,Available,available,commit,null,"Farming",requiredCrop:crop)
                    : PassiveSkills.PrepareFarm(game,bank,farm,book,Available,available,commit,null);
                if(work.Transaction!=null) return new(work.Transaction,PassiveProduct:product,PassiveCrop:crop);
                if(work.Goal!=null) return new(work.Goal.Name,work.Goal,PassiveProduct:product,PassiveCrop:crop);
                return new("Waiting for an available plot, seed source, or harvest for "+product.DisplayName.GetPluralText(2)+".",Background:true,PassiveProduct:product,
                    NextStep:"Check Farming for a usable plot or add the required seeds to the bank.",PassiveCrop:crop);
            }
            var projectedBook=new SupplyChain.Book(game,bank,allowTraining:true);
            if(projectedBook.PlanBatch(requirement,1,projectedBook.Stock,
                out _,out var gates) && gates.FirstOrDefault() is { } level)
                return Train(level.Component.Entity.Id,level.Level);
            var missing=book.DescribeMissing(product.Id,count,book.Stock);
            return new(missing.Reason,NextStep:missing.Action);
        }

        Result Phase((ActionStep Step,string Item,long Target) phase,string name)
        {
            string key="workspace:"+entry.Id+":"+phase.Step.Name;
            var book=supply.Value;
            if(available?.Invoke(key)==false) return new("Supply route temporarily deferred: "+phase.Step.Name,NextStep:"Pilot will retry when the route cooldown ends.");
            int Left()=>(int)Math.Clamp(phase.Target-book.Stock(phase.Item),0,int.MaxValue);
            var goal=new GoalRunner.Goal(name,()=>Left()==0,Left,noCosts,book.Stock,_=>false,_=>null,phase.Step,
                ()=>!game.ActionManager.ActiveActions.Any()) {Observe=()=>book.Stock(phase.Item),RetryKey=key,
                SecondsPerRun=phase.Step.SecondsPerItem,IsIntermediate=true};
            return new(name,goal,Seconds:phase.Step.SecondsPerItem>0?Left()*phase.Step.SecondsPerItem:double.PositiveInfinity);
        }

        Result Train(string id,int target)
        {
            var needed=game.LeveledEntities.FirstOrDefault(s=>s.Id==id);
            if(needed==null || !SkillAdvisor.SkillNames.Contains(id.Split(':').Last())) return new("This prerequisite needs manual play.",Kind:Decision.NeedsPlayer,
                NextStep:"Complete the "+id.Split(':').Last()+" prerequisite in Melvor.");
            if(needed.Experience.Level>=target) return new("Level target reached.",Complete:true);
            if(target>needed.Experience.LevelCap) return new($"Target exceeds the current level cap ({needed.Experience.LevelCap}).",Kind:Decision.NeedsPlayer,
                NextStep:"Raise the level cap in Melvor or replace this goal with a lower target.");
            double seconds=double.PositiveInfinity;
            if(entry.Kind is "Mastery" or "Guild points" or "Guild rank") {
                double xp=needed.Experience.Table.GetXpForLevel(target)-needed.Experience.Xp;
                seconds=Math.Max(30,xp/Math.Max(1,needed.Experience.Level*.20));
            }
            return new($"Train {id.Split(':').Last()} to level {target}.",Skill:id.Split(':').Last(),Level:target,Seconds:seconds);
        }

        Result Condition(ICondition condition)
        {
            if(condition.IsMet) return new("Requirement met.",Complete:true);
            if(condition is LevelCondition level) return Train(level.Component.Entity.Id,level.Level);
            if(condition is ToolbeltItemEquippedCondition tool && entry.Kind is "Mastery" or "Guild points" or "Guild rank")
                return MasteryPlanner.PlanTool(bank,tool.Component,tool.Item,tool.Quantity,Stock,groups=>Gate(groups));
            if(condition is ItemOwnedCondition own) return Stock(own.Item,own.Quantity);
            if(condition is ItemStatisticCondition stat && stat.Statistic.LocalId.EndsWith("ItemGained",StringComparison.Ordinal)) {
                var book=supply.Value;
                long missing=(long)Math.Ceiling(stat.Value-stat.Statistic.GetValue(stat.Item));
                var phase=book.Next(stat.Item.Id,book.Stock(stat.Item.Id)+missing,book.Stock);
                if(phase.Step!=null) return Phase(phase,"Work toward "+stat.Item.DisplayName.GetPluralText(1)+" requirement");
            }
            return new("Manual requirement: "+condition.GetTaskDescription(false,false),Kind:Decision.NeedsPlayer,
                NextStep:"Complete this requirement in Melvor. Pilot will recheck it.");
        }

        Result Gate(params ConditionGroup[] groups)
        {
            foreach(var group in groups.Where(g=>g?.AreMet==false)) {
                var segment=new List<Condition>();
                foreach(var condition in group.Conditions) {
                    if(!condition.IsOr && segment.Count>0) {
                        if(!segment.Any(c=>c.IsMet)) return Choose(segment);
                        segment.Clear();
                    }
                    segment.Add(condition);
                }
                if(segment.Count>0 && !segment.Any(c=>c.IsMet)) return Choose(segment);
            }
            return null;

            Result Choose(IEnumerable<Condition> alternatives)
            {
                var best=alternatives.Select(condition=>{
                    var draft=new PlannedTransaction();
                    Result result;
                    using(draft) result=Condition(condition);
                    return (Result:result,Draft:draft);
                }).OrderByDescending(r=>r.Draft.HasAction || r.Result.Goal!=null || r.Result.Skill!=null || r.Result.Background)
                    .ThenBy(r=>r.Result.Seconds).First();
                return best.Result with {Message=best.Draft.Select(best.Result.Message,commit)};
            }
        }

        Result Funding(long missing,string purpose,IEnumerable<string> reserved)
        {
            if(gp==null) return new("Gold wallet unavailable.");
            bool upgrade=entry.Kind=="Purchase";
            var sale=upgrade?BankSales.FundUpgrade(game,bank,gp,missing,purpose,reserved,commit,null,available)
                :BankSales.Fund(game,bank,gp,missing,purpose,reserved,commit,waitForFull:true);
            if(sale!=null) return new(sale);
            var earning=upgrade?BankSales.EarnUpgrade(game,bank,gp,missing,purpose,reserved,available)
                :BankSales.Earn(game,bank,gp,missing,purpose,reserved,available);
            if(earning!=null) return new(earning.Name,earning with {IsIntermediate=true});
            var startup=upgrade?null:BankSales.FundStartup(game,bank,gp,missing,purpose,reserved,commit,available);
            if(startup!=null) return new(startup);
            string nextStep=!RuntimeState.Options.EarnGold
                ? "Enable gold earning in Preferences or add GP to the bank."
                : "Free bank space, review protected stock, or add GP to the bank.";
            return new($"Need {missing:N0} more GP before Pilot can continue.",NextStep:nextStep);
        }
        Result ExactActivity(bool counting)
        {
            var planner=new MasteryPlanner(game,bank,available,groups=>Gate(groups),Train,Stock,Funding);
            string key=counting?entry.Target:entry.Activity;
            var owner=game.LeveledEntities.OfType<GameEntity>().FirstOrDefault(e=>key.StartsWith(e.Id+"|",StringComparison.Ordinal)
                && (counting || skill?.Id==e.Id));
            if(owner==null)return new("This activity does not belong to the selected skill.",Kind:Decision.NeedsPlayer);
            var route=planner.Routes(owner).FirstOrDefault(r=>QueuePlans.ActivityKey(owner,r)==key);
            if(route==null)return new("Selected activity is unavailable.",Kind:Decision.NeedsPlayer);
            if(Gate(route.Gates) is { } unlock)return unlock;
            var training=Train(owner.Id,entry.Quantity);
            if(!counting && (training.Complete || training.Kind==Decision.NeedsPlayer))return training;
            if(!owner.Components.TryGetValue("Action",out var component))return new("Activity has no usable action component.");
            var counter=counting?QueueActionCounter.For(component):null;
            if(counting && counter==null)return new("Pilot cannot count completions for this activity.");
            long Count()=>actionCount?.Invoke(key)??0;
            var experience=game.LeveledEntities.First(s=>s.Id==owner.Id).Experience;
            double targetXp=counting?0:experience.Table.GetXpForLevel(entry.Quantity);
            int Left()=>counting?(int)Math.Clamp(entry.Quantity-Count(),0,int.MaxValue):
                (int)Math.Clamp(Math.Ceiling((targetXp-experience.Xp)/Math.Max(1,route.XpPerRun)),0,int.MaxValue);
            if(Left()==0)return new("Activity target reached.",Complete:true);
            var costs=route.Costs??noCosts;
            long WorkStock(string id)=>currency.TryGetObjectById(id,out var c)
                ?RuntimeState.Spendable(bank.Wallet.GetQuantity(c),c.LocalId)
                :Math.Max(0,supply.Value.Stock(id)-(protectQueueMaterials?InventoryReservations.HeldForWork(id):InventoryReservations.StockTarget(id)));
            bool Locked(string id)=>RuntimeState.Options.BlocksConsumption(id) || bank.Inventory.Stacks.Any(s=>s.Item.Id==id && s.IsLocked);
            if(protectQueueMaterials && costs.Count>0)return new("Fallback waiting: this activity uses consumable inputs.");
            if(costs.Keys.Any(Locked))return new("A required ingredient is protected.",Kind:Decision.NeedsPlayer);
            int batch=Math.Min(Left(),RuntimeState.Options.CraftBatch);
            if(costs.Count>0 && !supply.Value.PlanBatch(costs,batch,WorkStock,out var phase) && costs.Any(pair=>WorkStock(pair.Key)<pair.Value)) {
                foreach(var cost in costs.Where(p=>WorkStock(p.Key)<p.Value)) {
                    if(currency.TryGetObjectById(cost.Key,out var needed) && needed==gp)
                        return Funding(cost.Value-WorkStock(cost.Key),route.Step.Name,costs.Keys);
                    if(game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(cost.Key,out var item))
                        return Stock(item,cost.Value+InventoryReservations.StockTarget(cost.Key));
                }
            }
            if(costs.All(pair=>WorkStock(pair.Key)>=pair.Value) && !route.Step.CanStart())
                return new(route.Step.Name+" cannot start with the current unlocks, health, or loadout.",NextStep:"Check the activity in Melvor.");
            if(counting && actionCount==null)return new("Run "+route.Step.Name,Seconds:Left()*route.Seconds);
            var step=counting?counter.Track(route.Step,key):route.Step;
            var goal=new GoalRunner.Goal("Run "+route.Step.Name,()=>Left()==0,Left,costs,WorkStock,Locked,_=>null,step,
                ()=>!game.ActionManager.ActiveActions.Any()) {
                PlanSupply=runs=>supply.Value.PlanBatch(costs,runs,WorkStock,out var work)?work:default,
                RetryKey="queue-action:"+entry.Id,Observe=counting?()=>Count():()=>experience.Xp,SecondsPerRun=route.Seconds,
                FindFood=step.NeedsFood==null || !RuntimeState.Options.Restock?null:()=>FoodSkills.FindRestock(game,bank,step.FoodTarget()),
                NeedsResupply=route.NeedsResupply,FinishBatch=true
            };
            return new(goal.Name,goal,Seconds:Left()*route.Seconds);
        }

        Result Materials()
        {
            var purchases=QueuePlans.Purchases(game,entry.Target);
            if(purchases.Length==0)return new("No matching unowned upgrade remains.",Complete:true);
            var costs=QueuePlans.ItemCosts(purchases);
            var book=new SupplyChain.Book(game,bank,allowTraining:true,trace:true);
            long StockForMaterials(string id)=>Math.Max(0,book.Stock(id)-InventoryReservations.StockTarget(id));
            bool complete=book.Project(costs,StockForMaterials,out var phases,out var gates,out _);
            var first=phases.FirstOrDefault(p=>p.Gathering);
            if(first!=null)
                return Phase((first.Step,first.Item,checked(book.Stock(first.Item)+first.Quantity)),
                    "Gather raw materials for "+entry.Target);
            if(gates.FirstOrDefault() is { } level)
                return new($"Gathering needs {level.Component.Entity.LocalId} level {level.Level}.",
                    NextStep:"Unlock the source in Melvor or queue the needed skill level first.");
            if(!complete)return new("No complete raw material route for these upgrades.",NextStep:"Preview the plan and check the locked or unavailable materials.");
            return new("Raw materials are ready. Crafting, GP, and purchases were left for later.",Complete:true);
        }

        switch(entry.Kind) {
            case "Action count":
                return ExactActivity(true);
            case "Upgrade materials":
                return Materials();
            case "Gather more":
                var gathered=FindItem();
                if(gathered==null)return new("Item not found: "+entry.Target,Kind:Decision.NeedsPlayer);
                long baseline=gatherBaseline??QueuePlans.Acquired(game,entry.Target);
                long Remaining()=>entry.Quantity-Math.Max(0,QueuePlans.Acquired(game,entry.Target)-baseline);
                long remaining=Remaining();
                if(remaining<=0)return new("Acquisition target reached.",Complete:true);
                var gathering=Stock(gathered,checked(bank.Inventory.GetQuantity(gathered)+remaining));
                if(gathering.Goal is { } gatheringGoal)
                    return gathering with {Goal=gatheringGoal with {Complete=()=>Remaining()<=0 || gatheringGoal.Complete()}};
                return gathering;
            case "Skill level":
                if(entry.Activity.Length>0)return ExactActivity(false);
                return skill!=null ? Train(skill.Id,entry.Quantity):new("Skill not found: "+entry.Target,Kind:Decision.NeedsPlayer);
            case "Item stock":
                var item=FindItem();
                return item!=null?Stock(item,entry.Quantity):new("Item not found: "+entry.Target,Kind:Decision.NeedsPlayer);
            case "Recipe unlock":
                var output=FindItem();
                if(output==null) return new("Recipe output item not found: "+entry.Target,Kind:Decision.NeedsPlayer);
                if(supply.Value.IsCraftable(output.Id)) return new("A production recipe for this item is unlocked.",Complete:true);
                var projectedBook=new SupplyChain.Book(game,bank,allowTraining:true);
                if(projectedBook.PlanBatch(new Dictionary<string,long>{{output.Id,1}},1,id=>id==output.Id?0:projectedBook.Stock(id),
                    out _,out var recipeGates) && recipeGates.FirstOrDefault() is { } recipeLevel)
                    return Train(recipeLevel.Component.Entity.Id,recipeLevel.Level);
                return new("No supported recipe unlock path was found for this item.",NextStep:"Open the recipe in Melvor to check its unlock requirements.");
            case "Thieving loot":
                item=FindItem();
                if(item==null) return new("Loot item not found: "+entry.Target,Kind:Decision.NeedsPlayer);
                if(bank.Inventory.GetQuantity(item)>=entry.Quantity) return new("Loot target reached.",Complete:true);
                var loot=SpecialSkills.LootGoal(game,bank,item,entry.Quantity,available);
                return loot==null?new("No safe Thieving route is currently available for this item.",
                    NextStep:RuntimeState.Options.Thieving
                        ? "Check unlocked Thieving targets, food, and tool requirements."
                        : "Enable Thieving in Preferences → Safety to let Pilot attempt this goal."):new(loot.Name,loot);
            case "Mastery":
            case "Guild points":
            case "Guild rank":
                return new MasteryPlanner(game,bank,available,groups=>Gate(groups),Train,Stock,Funding)
                    .Plan(entry.Target,entry.Kind=="Mastery"?0:entry.Quantity,entry.Kind=="Guild rank",preferredMasteryTask);
            case "Quest preparation":
                var quest=game.Entities.GetAllObjects().OfType<QuestsEntity>().SelectMany(q=>q.Quests.ActiveQuests.Values)
                    .FirstOrDefault(q=>Matches(entry.Target,q.Data.Id,q.DisplayName.Text));
                if(quest==null) return new("Quest not found: "+entry.Target,Kind:Decision.NeedsPlayer);
                if(quest.CompletedSteps>=quest.ActiveSteps.Count) return new("Quest complete.",Complete:true);
                if(Gate(quest.Requirements,quest.DisplayRequirements) is { } questGate) return questGate;
                var task=quest.ActiveSteps.Where(s=>s.StepVisible).SelectMany(s=>s.ActiveTasks)
                    .FirstOrDefault(t=>t.TaskVisible && (!t.CostsMet || !t.ConditionGoalsConfirmed || t.CompletedGoals<t.ActiveGoals.Count));
                if(task==null) return new("Waiting for quest dialogue.",Kind:Decision.NeedsPlayer,NextStep:"Advance the quest dialogue in Melvor.");
                if(Gate(task.ConditionGoals) is { } taskGate) return taskGate;
                foreach(var cost in task.Costs?.Items??Enumerable.Empty<ItemQuantity>())
                    if(bank.Inventory.GetQuantity(cost.Item)<cost.Quantity) return Stock(cost.Item,cost.Quantity);
                foreach(var cost in task.Costs?.Currencies??Enumerable.Empty<CurrencyQuantity>())
                    if(BankSpace.Shortage(cost.Quantity,bank.Wallet.GetQuantity(cost.Currency))>0 && cost.Currency==gp)
                        return Funding(BankSpace.Shortage(cost.Quantity,bank.Wallet.GetQuantity(gp)),entry.Target,task.Costs.Items.Select(i=>i.Item.Id));
                return new("Quest supplies ready or remaining task needs manual play. Check the in-game journal.",Kind:Decision.NeedsPlayer);
            case "Purchase":
                if(!game.Entities.TryGetObjectById("MelvorBase:Shop",out var shopEntry) || shopEntry is not ShopEntity shop)
                    return new("Shop unavailable.");
                var purchase=game.Data.GetDataRegistryOutput<ShopPurchase>().GetAllObjects()
                    .FirstOrDefault(p=>Matches(entry.Target,p.Id,p.DisplayName.Text));
                if(purchase==null) return new("Shop purchase not found: "+entry.Target,Kind:Decision.NeedsPlayer);
                if(!purchase.IsUpgrade || purchase.DefaultBuyLimit!=1) return new("Use single-purchase upgrades in the goal queue.");
                if(shop.Shop.IsPurchased(purchase)) return new("Purchase complete.",Complete:true);
                if(Gate(purchase.Requirements,purchase.DisplayRequirements) is { } purchaseGate) return purchaseGate;
                var needs=purchase.Costs.Items.GroupBy(c=>c.Item).Select(g=>(Item:g.Key,Count:g.Sum(c=>(long)c.Quantity))).ToArray();
                foreach(var need in needs) {
                    if(RuntimeState.Options.BlocksConsumption(need.Item.Id) || bank.Inventory.Stacks.Any(s=>s.Item==need.Item && s.IsLocked))
                        return new($"Protected ingredient: {need.Item.DisplayName.GetPluralText(1)}. This purchase needs {need.Count:N0}.",Kind:Decision.NeedsPlayer,
                            NextStep:"If you want this purchase to use that item, unlock it in the bank or adjust its protection in Preferences.");
                    long target=need.Count+InventoryReservations.StockTarget(need.Item.Id);
                    if(supply.Value.Stock(need.Item.Id)<target) return Stock(need.Item,target);
                }
                foreach(var cost in purchase.Costs.Currencies.GroupBy(c=>c.Currency)) {
                    long missing=cost.Sum(c=>(long)c.Quantity)-RuntimeState.Spendable(bank.Wallet.GetQuantity(cost.Key),cost.Key.LocalId);
                    if(missing<=0) continue;
                    if(cost.Key!=gp) return new($"Purchase needs {missing:N0} more {cost.Key.DisplayName.Text}.",
                        NextStep:"Earn the missing currency in Melvor. Pilot will recheck the purchase.");
                    return Funding(missing,purchase.DisplayName.Text,needs.Select(n=>n.Item.Id));
                }
                var purchaseResult=PlannedTransaction.Propose("Buy "+purchase.DisplayName.Text,()=>{
                    if(shop.Shop.IsPurchased(purchase) || purchase.Requirements?.AreMet==false ||
                        purchase.DisplayRequirements?.AreMet==false || !ToolUpgrades.HaveItems(bank,purchase) || purchase.Costs.Currencies.GroupBy(c=>c.Currency)
                        .Any(g=>RuntimeState.Spendable(bank.Wallet.GetQuantity(g.Key),g.Key.LocalId)<g.Sum(c=>(long)c.Quantity))) return null;
                    shop.Shop.ProcessPurchase(purchase,1);
                    return shop.Shop.IsPurchased(purchase)?"Bought "+purchase.DisplayName.Text+" for queued goal.":null;
                },commit);
                return new(purchaseResult??"The game did not accept this purchase. Check shop requirements.",
                    Complete:commit && purchaseResult!=null);
            default: return new("Unknown goal.");
        }
    }
}
