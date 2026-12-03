using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Shop;
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class SupplyChain
{
    internal sealed record Phase(ActionStep Step,string Item,long Quantity,double Seconds,SupplyPhaseKind Kind)
    {
        internal string Label=>Step?.Name??(Kind==SupplyPhaseKind.Funding?"Fund ingredient purchase":"Wait for passive delivery");
    }
    sealed record Source(double Yield, Dictionary<string,long> Costs, ActionStep Action, double Seconds, LevelCondition[] Gates,
        Func<long,ActionStep> Transaction=null);
    internal sealed record Production(ActionStep Action, IReadOnlyDictionary<string,long> Costs,
        ItemQuantityChance[] Outputs, double Seconds,double DirectGold);

    // An unmet OR group or a non-level gate can't be projected from XP gains alone.
    internal static LevelCondition[] LevelGates(params ConditionGroup[] groups)
    {
        var unmet=groups.Where(g=>g?.AreMet==false).SelectMany(g=>g.Conditions).Where(c=>!c.IsMet).ToArray();
        if(unmet.Any(c=>c is not LevelCondition level || c.IsOr || level.Level>level.Component.LevelCap ||
            !SkillAdvisor.SkillNames.Contains(level.Component.Entity.LocalId))) return null;
        return unmet.Cast<LevelCondition>().ToArray();
    }
    internal sealed class Book
    {
        readonly Game game;
        readonly BankEntity bank;
        readonly Dictionary<string,List<Source>> sources = new();
        internal readonly List<Production> Productions = new();
        readonly Dictionary<string,List<Source>> shopSources=new();
        readonly Dictionary<string,string> alternateRewards=new();
        readonly bool allowTraining;
        readonly bool recipesOnly;
        readonly bool trace;
        readonly bool projectDeferredInputs,preferNoPurchases;
        readonly Func<string,bool> routeAvailable;
        readonly Lazy<ILookup<string,(Item Item,int Amount,double Seconds,string Skill)>> deliveries;
        bool Available(ActionStep step)=>routeAvailable?.Invoke(step.SupplyKey)!=false;
        readonly Dictionary<string,ActionStep[]> raw = new();
        readonly Lazy<BankSales.Activity[]> byproducts;
        readonly HashSet<string> currencies = new();
        readonly HashSet<string> locked;
        internal long Stock(string id)
        {
            if (currencies.Contains(id) && game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById(id,out var currency))
                return RuntimeState.Spendable(bank.Wallet.GetQuantity(currency),currency.LocalId);
            return InventoryReservations.UnlockedStock(bank,id);
        }

        internal Book(Game g,BankEntity b,bool allowTraining=false) : this(g,b,allowTraining,false) { }

        internal Book(Game g, BankEntity b, bool allowTraining,bool trace,bool recipesOnly=false,Func<string,bool> routeAvailable=null,bool projectDeferredInputs=false,bool preferNoPurchases=false)
        {
            game=g; bank=b;
            this.allowTraining=allowTraining;
            this.trace=trace;
            this.routeAvailable=routeAvailable;
            this.projectDeferredInputs=projectDeferredInputs;
            this.preferNoPurchases=preferNoPurchases;
            deliveries=new(()=>PassiveSkills.Forecast(game).ToLookup(delivery=>delivery.Item.Id));
            this.recipesOnly=recipesOnly;
            byproducts=new(()=>Gathering.SideIncome(game).ToArray());
            locked=bank.Inventory.Stacks.Where(s=>s.IsLocked || RuntimeState.Options.BlocksConsumption(s.Item.Id)).Select(s=>s.Item.Id).ToHashSet();
            var pages=game.Data.GetDataRegistryOutput<SkillNavigationOption>();
            foreach (var skill in game.LeveledEntities)
            {
                if (skill is not GameEntity entity || !entity.Components.TryGetValue("Action",out var component) ||
                    !pages.TryGetObjectById(entity.Id,out var page)) continue;
                if (component is ArtisanActionComponent artisan)
                    foreach(var recipe in artisan.ActiveRecipes.Values)
                    {
                        var gates=LevelGates(page.Requirements,page.DisplayRequirements,recipe.Requirements,recipe.DisplayRequirements,
                            recipe.Category?.Requirements,recipe.Category?.DisplayRequirements);
                        if(!Allowed(gates))continue;
                        if(!ActionStep.NormalRewardsAvailable(artisan,recipe))
                            foreach(var result in recipe.Stats.Products.Values)
                                alternateRewards.TryAdd(result.Value.Item.Id,recipe.DisplayName.Text);
                        var s=recipe.Stats;
                        foreach(var mode in BeastcraftingRewards.Modes(artisan,recipe))
                            Add(BeastcraftingRewards.Products(artisan,recipe,mode),s.ItemCost.Values.Select(n=>n.Value),
                                s.CurrencyCost.Values.Select(n=>n.Value),ActionStep.For(artisan,recipe,mode),
                                s.Interval.Value*Math.Max(1,s.Steps.Value)/1000d,gates,allowUncertain:mode!=null,
                                directGold:BeastcraftingRewards.GoldPerCycle(recipe,mode));
                    }
                if (component is FiremakingActionComponent fire)
                    foreach(var recipe in fire.ActiveRecipes.Values)
                    {
                        var gates=LevelGates(page.Requirements,page.DisplayRequirements,recipe.Requirements,recipe.DisplayRequirements,
                            recipe.Category?.Requirements,recipe.Category?.DisplayRequirements);
                        if(!Allowed(gates)) continue;
                        var s=recipe.Stats;
                        Add(s.ProductChances.Values.Select(n=>n.Value),s.ItemCost.Values.Select(n=>n.Value),s.CurrencyCost.Values.Select(n=>n.Value),
                            ActionStep.For(fire,recipe),s.Interval.Value/1000d,gates);
                    }
            }
            foreach(var option in FoodSkills.Actions(game,bank,includeLocked:true).Where(o=>o.Skill is "Cooking" or "Herblore")) {
                if(!pages.TryGetObjectById("MelvorBase:"+option.Skill,out var page))continue;
                var gates=LevelGates(option.Gates.Append(page.Requirements).Append(page.DisplayRequirements).ToArray());
                if(!Allowed(gates))continue;
                var currency=game.Data.GetDataRegistryOutput<Currency>();
                var items=game.Data.GetDataRegistryOutput<Item>();
                var inputs=new List<ItemQuantity>();
                var prices=new List<CurrencyQuantity>();
                foreach(var cost in option.Costs) {
                    if(items.TryGetObjectById(cost.Key,out var item))inputs.Add(new(item,(int)cost.Value));
                    else if(currency.TryGetObjectById(cost.Key,out var money))prices.Add(new(money,cost.Value));
                }
                IEnumerable<ItemQuantityChance> products=Array.Empty<ItemQuantityChance>();
                double success=1;
                if(option.Skill=="Cooking" && game.Entities.TryGetObjectById("MelvorBase:Cooking",out var cook) && cook is CookingEntity cooking)
                {
                    var recipe=cooking.Action.ActiveRecipes.Values.First(r=>r.Recipe==option.Recipe);
                    success=Math.Clamp(recipe.Stats.SuccessChance.Value,0,1);
                    products=recipe.Stats.Products.Values.Select(n=>n.Value);
                }
                if(option.Skill=="Herblore" && game.Entities.TryGetObjectById("MelvorBase:Herblore",out var brew) && brew is HerbloreEntity herbs)
                    products=herbs.Action.ActiveRecipes.Values.First(r=>r.Recipe==option.Recipe).Stats.Products.Values.Select(n=>n.Value);
                Add(products,inputs,prices,option.Step,option.Seconds,gates,success,allowUncertain:option.Skill=="Cooking");
            }
            if(!recipesOnly) AddShopSources();
        }

        void AddShopSources()
        {
            if(!game.Entities.TryGetObjectById("MelvorBase:Shop",out var entity) || entity is not ShopEntity shop)return;
            foreach(var purchase in shop.Shop.ReadyToBuyPurchases.Where(p=>!p.IsUpgrade && p.Provides?.Items.Any()==true)) {
                var gates=LevelGates(purchase.Requirements,purchase.DisplayRequirements);
                if(gates==null || gates.Length>0)continue;
                var costs=purchase.Costs.Items.GroupBy(c=>c.Item.Id).ToDictionary(g=>g.Key,g=>g.Sum(c=>(long)c.Quantity));
                foreach(var cost in purchase.Costs.Currencies) {
                    currencies.Add(cost.Currency.Id);
                    costs[cost.Currency.Id]=checked(costs.GetValueOrDefault(cost.Currency.Id)+cost.Quantity);
                }
                foreach(var product in purchase.Provides.Items.Where(i=>i.Quantity>0 && !costs.ContainsKey(i.Item.Id))) {
                    ActionStep Buy(long runs) {
                        int Count() {
                            if(purchase.Requirements?.AreMet==false || purchase.DisplayRequirements?.AreMet==false ||
                                costs.Keys.Any(id=>RuntimeState.Options.BlocksConsumption(id) || bank.Inventory.Stacks.Any(s=>s.IsLocked && s.Item.Id==id)))return 0;
                            long count=Math.Min(int.MaxValue,runs);
                            foreach(var cost in costs.Where(c=>c.Value>0)) count=Math.Min(count,UsableStock(cost.Key)/cost.Value);
                            return count<=0?0:shop.Shop.CapPurchaseQuantity(purchase,(int)count);
                        }
                        return new ActionStep("Buy "+product.Item.DisplayName.GetPluralText(2),()=>Count()>0,()=>{
                            int count=Count();
                            if(count>0)shop.Shop.ProcessPurchase(purchase,count);
                        },()=>false,()=>{}) {Instant=true,SecondsPerItem=1d/product.Quantity,Outputs=new[]{product.Item},SourceId=purchase.Id};
                    }
                    if(!shopSources.TryGetValue(product.Item.Id,out var list))shopSources[product.Item.Id]=list=new();
                    list.Add(new(product.Quantity,costs,Buy(1),1,gates,Buy));
                }
            }
        }
        bool Allowed(LevelCondition[] gates) => gates!=null && (allowTraining || gates.Length==0);
        internal bool IsCraftable(string itemId)=>sources.ContainsKey(itemId) ||
            Productions.Any(recipe=>recipe.Outputs.Any(product=>product.Item.Id==itemId));
        internal bool IsCurrency(string id)=>currencies.Contains(id);
        internal IEnumerable<LevelCondition> RecipeGates(string id)=>sources.TryGetValue(id,out var options)
            ?options.OrderBy(source=>source.Gates.Length).ThenBy(source=>source.Seconds).First().Gates:Array.Empty<LevelCondition>();
        internal long UsableStock(string id)=>IsCurrency(id)?Stock(id):InventoryReservations.UsableStock(bank,id);

        void Add(IEnumerable<ItemQuantityChance> outputs, IEnumerable<ItemQuantity> items,
            IEnumerable<CurrencyQuantity> prices, ActionStep action, double seconds, LevelCondition[] gates,double success=1,bool allowUncertain=false,double directGold=0)
        {
            var costs=new Dictionary<string,long>();
            foreach(var c in items.Where(c=>c.Quantity>0)) costs[c.Item.Id]=costs.GetValueOrDefault(c.Item.Id)+c.Quantity;
            foreach(var c in prices.Where(c=>c.Quantity>0))
            {
                currencies.Add(c.Currency.Id);
                costs[c.Currency.Id]=checked(costs.GetValueOrDefault(c.Currency.Id)+c.Quantity);
            }
            if(!recipesOnly && costs.Keys.Any(id=>locked.Contains(id) || RuntimeState.Options.BlocksConsumption(id))) return;
            var original=action;
            bool Safe()=>costs.All(c=>!RuntimeState.Options.BlocksConsumption(c.Key) &&
                Stock(c.Key)>=c.Value+(IsCurrency(c.Key)?0:InventoryReservations.ForConsumption(c.Key))) &&
                !bank.Inventory.Stacks.Any(stack=>stack.IsLocked && costs.ContainsKey(stack.Item.Id));
            action=new ActionStep(original.Name,()=>Safe() && original.CanStart(),original.Start,original.IsRunning,original.Stop,
                ()=>Safe() && original.CanContinue()) {StopVersion=original.StopVersion,WatchDrops=original.WatchDrops,StoppedAndRestarted=original.StoppedAndRestarted,SourceId=original.SourceId,StableId=original.StableId,SourceSkill=original.SourceSkill,Outputs=original.Outputs};
            var products=outputs.Where(q=>q.Quantity>0 && q.Chance>0 && success>0 && !costs.ContainsKey(q.Item.Id))
                .Select(q=>success<1?new ItemQuantityChance(q.Chance*success,q.Item,q.Quantity):q).ToArray();
            if(gates.Length==0 && (products.Length>0 || directGold>0) && seconds>0 && double.IsFinite(seconds))
                Productions.Add(new(action,costs,products,seconds,directGold));
            foreach(var product in products.Where(q=>q.Chance>=1 || allowUncertain))
            {
                if (!sources.TryGetValue(product.Item.Id,out var alternatives)) sources[product.Item.Id]=alternatives=new();
                alternatives.Add(new(product.Quantity*Math.Min(1,product.Chance),costs,action,seconds,gates));
            }
        }
        sealed class Ledger
        {
            internal Dictionary<string,long> Delta=new();
            internal (ActionStep Step,string Item,long Target) First;
            internal List<LevelCondition> Gates=new();
            internal double Seconds;
            internal List<Phase> Phases;
            internal Dictionary<string,long> ForecastUsed=new();
            internal int Purchases;
            internal Ledger Copy()=>new() { Delta=new(Delta), First=First, Gates=new(Gates), Seconds=Seconds,Phases=Phases==null?null:new(Phases),ForecastUsed=new(ForecastUsed),Purchases=Purchases };
            internal void Use(Ledger chosen) { Delta=chosen.Delta; First=chosen.First; Gates=chosen.Gates; Seconds=chosen.Seconds;Phases=chosen.Phases;ForecastUsed=chosen.ForecastUsed;Purchases=chosen.Purchases; }
        }
        internal bool Project(IReadOnlyDictionary<string,long> costs,Func<string,long> stock,
            out IReadOnlyList<Phase> phases,out IReadOnlyList<LevelCondition> gates,out Dictionary<string,long> changes)
        {
            var plan=new Ledger {Phases=new()};
            int budget=1024;
            bool complete=true;
            foreach(var pair in costs) {
                if(!Ensure(pair.Key,pair.Value,stock,new HashSet<string>(),plan,ref budget,_=>true)) {
                    complete=false;
                    continue;
                }
                plan.Delta[pair.Key]=checked(plan.Delta.GetValueOrDefault(pair.Key)-pair.Value);
            }
            phases=plan.Phases;gates=plan.Gates;changes=plan.Delta;
            return complete;
        }

        internal (ActionStep Step,string Item,long Target) Next(string id,long desired, Func<string,long> stock)
        {
            if (desired<=0 || stock(id)>=desired) return default;
            var plan=new Ledger(); int budget=1024;
            return Ensure(id,desired,stock,new HashSet<string>(),plan,ref budget) ? plan.First : default;
        }

        // Reserve each final ingredient in the same ledger. A bar recipe cannot spend ore
        // already allocated to a sibling ingredient in the same final recipe.
        internal bool PlanBatch(IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock,
            out (ActionStep Step,string Item,long Target) first) => PlanBatch(costs,runs,stock,out first,out _);

        internal bool PlanBatch(IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock,
            out (ActionStep Step,string Item,long Target) first, out IReadOnlyList<LevelCondition> gates) =>
            PlanBatch(costs,runs,stock,out first,out gates,out _);

        internal bool PlanBatch(IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock,
            out (ActionStep Step,string Item,long Target) first, out IReadOnlyList<LevelCondition> gates, out double seconds)
            => PlanBatch(costs,runs,stock,null,out first,out gates,out seconds,out _);

        internal bool PlanUsableBatch(IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock,
            out (ActionStep Step,string Item,long Target) first) => PlanUsableBatch(costs,runs,stock,out first,out _,out _);

        internal bool PlanUsableBatch(IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock,
            out (ActionStep Step,string Item,long Target) first,out IReadOnlyList<LevelCondition> gates,out double seconds)
            => PlanBatch(costs,runs,stock,_=>true,out first,out gates,out seconds,out _);

        internal bool PlanFunding(Production recipe,int runs,Func<string,long> stock,Predicate<string> allowed,
            out (ActionStep Step,string Item,long Target) first,out double seconds,out Dictionary<string,long> changes)
            => PlanBatch(recipe.Costs,runs,stock,allowed,out first,out _,out seconds,out changes);

        bool PlanBatch(IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock,Predicate<string> allowed,
            out (ActionStep Step,string Item,long Target) first,out IReadOnlyList<LevelCondition> gates,out double seconds,
            out Dictionary<string,long> changes)
        {
            first=default;
            gates=Array.Empty<LevelCondition>();
            seconds=double.PositiveInfinity;
            changes=null;
            if(runs<1) return false;
            var plan=new Ledger(); int budget=1024;
            foreach(var cost in costs)
            {
                if(locked.Contains(cost.Key) || RuntimeState.Options.BlocksConsumption(cost.Key) ||
                    cost.Value<0 || cost.Value>long.MaxValue/runs) return false;
                long count=cost.Value*runs;
                if(!Ensure(cost.Key,count,stock,new HashSet<string>(),plan,ref budget,allowed)) return false;
                plan.Delta[cost.Key]=checked(plan.Delta.GetValueOrDefault(cost.Key)-count);
            }
            first=plan.First;
            gates=plan.Gates;
            seconds=plan.Seconds;
            changes=plan.Delta;
            return true;
        }

        internal (string Reason,string Action) DescribeMissing(string id,long desired,Func<string,long> stock)
        {
            long bankTotal=bank.Inventory.Stacks.Where(s=>s.Item.Id==id && !s.IsPlaceholder).Sum(s=>(long)s.Quantity);
            long unlocked=Stock(id);
            string summary=$"Bank: {bankTotal:N0} total, {Math.Max(0,bankTotal-unlocked):N0} locked, " +
                $"{Math.Min(unlocked,InventoryReservations.ForConsumption(id)):N0} reserved, {stock(id):N0} usable for this plan.";
            if(locked.Contains(id) || RuntimeState.Options.BlocksConsumption(id))
                return ("Protected stock: "+id.Split(':').Last()+". "+summary,"Review the bank lock and item protection in Preferences.");
            if(currencies.Contains(id)) return ("Insufficient spendable "+id.Split(':').Last()+".","Add currency or review spending limits in Preferences.");
            string Name(string key)=>System.Text.RegularExpressions.Regex.Replace(key.Split(':').Last(),"(?<=[a-z])(?=[A-Z])"," ");
            var immediate=Sources(id).SelectMany(source=>source.Costs)
                .Where(cost=>stock(cost.Key)<cost.Value).ToArray();
            var leaves=immediate.SelectMany(cost=>Sources(cost.Key).SelectMany(source=>source.Costs))
                .Where(cost=>stock(cost.Key)<cost.Value).Select(cost=>Name(cost.Key)).Distinct().Take(4).ToArray();
            var shortages=Sources(id)
                .SelectMany(source=>source.Costs.Where(cost=>stock(cost.Key)<cost.Value))
                .Select(cost=>Name(cost.Key)).Distinct().Take(4).ToArray();
            string missing=$"{Math.Max(0,desired-stock(id)):N0} {Name(id)}";
            string action=leaves.Length>0?"Check these upstream inputs: "+string.Join(", ",leaves)+"."
                :shortages.Length>0?"Check these recipe inputs: "+string.Join(", ",shortages)+"."
                :alternateRewards.TryGetValue(id,out string recipe)?"Switch "+recipe+" back to its normal rewards in Melvor to make this item."
                :"Unlock an eligible source in Melvor or add the missing items to the bank.";
            return ($"Need {missing}. {summary}",action);
        }

        IEnumerable<Source> Sources(string id)=>(sources.GetValueOrDefault(id)??Enumerable.Empty<Source>())
            .Concat(shopSources.GetValueOrDefault(id)??Enumerable.Empty<Source>());

        bool Ensure(string id,long desired,Func<string,long> stock,HashSet<string> path,Ledger plan,ref int budget,Predicate<string> allowed=null)
        {
            if(allowed?.Invoke(id)==false) return false;
            long have=checked(stock(id)+plan.Delta.GetValueOrDefault(id));
            if(have>=desired) return true;
            if(locked.Contains(id) || RuntimeState.Options.BlocksConsumption(id)) return false;
            if(currencies.Contains(id)) {
                if(!projectDeferredInputs || id!="MelvorBase:GoldPieces") return false;
                long shortage=desired-have;
                plan.Delta[id]=checked(plan.Delta.GetValueOrDefault(id)+shortage);
                plan.Phases?.Add(new(null,id,shortage,0,SupplyPhaseKind.Funding));
                return true;
            }
            if(path.Count>=12 || --budget<0 || !path.Add(id)) return false;
            try
            {
                long missing=desired-have;
                if (!raw.TryGetValue(id,out var directOptions))
                {
                    directOptions=Gathering.DirectSources(game,id).Concat(FoodSkills.FishSources(game,id))
                        .OrderBy(step=>step.SecondsPerItem).ToArray();
                    raw[id]=directOptions;
                }
                var direct=directOptions.FirstOrDefault(Available);
                if(direct==null && byproducts!=null)
                    direct=Gathering.FindByproduct(bank,id,byproducts.Value,Available);
                Ledger chosen=null;
                if(direct!=null)
                {
                    chosen=plan.Copy();
                    if(chosen.First.Step==null) chosen.First=(direct,id,checked(stock(id)+missing));
                    chosen.Delta[id]=checked(chosen.Delta.GetValueOrDefault(id)+missing);
                    double seconds=missing*(direct.SecondsPerItem>0 ? direct.SecondsPerItem : 10);
                    chosen.Seconds+=seconds;
                    chosen.Phases?.Add(new(direct,id,missing,seconds,SupplyPhaseKind.Gather));
                }
                if(projectDeferredInputs && plan.Phases!=null)
                {
                    long needed=checked(missing+plan.ForecastUsed.GetValueOrDefault(id));
                    long delivered=0;
                    foreach(var delivery in deliveries.Value[id].OrderBy(d=>d.Seconds))
                    {
                        delivered+=delivery.Amount;
                        if(delivered<needed) continue;
                        if(chosen==null || plan.Seconds+delivery.Seconds<chosen.Seconds) {
                            chosen=plan.Copy();
                            chosen.ForecastUsed[id]=needed;
                            chosen.Delta[id]=checked(chosen.Delta.GetValueOrDefault(id)+missing);
                            chosen.Seconds=Math.Max(chosen.Seconds,delivery.Seconds);
                            chosen.Phases.Add(new(null,id,missing,delivery.Seconds,SupplyPhaseKind.PassiveDelivery));
                        }
                        break;
                    }
                }
                foreach(var source in Sources(id).Where(source=>Available(source.Action))
                    .OrderBy(s=>s.Gates.Length>0).ThenBy(s=>s.Seconds/s.Yield))
                {
                    double required=Math.Ceiling(missing/source.Yield);
                    if(!double.IsFinite(required) || required>=long.MaxValue)continue;
                    long cycles=(long)required;
                    double duration=source.Transaction==null?cycles*source.Seconds:source.Seconds;
                    if(chosen!=null && (!preferNoPurchases || chosen.Purchases<=plan.Purchases) && chosen.Gates.Count==plan.Gates.Count &&
                        (source.Gates.Length>0 || plan.Seconds+duration>=chosen.Seconds)) continue;
                    var attempt=plan.Copy();
                    if(source.Transaction!=null) attempt.Purchases++;
                    attempt.Gates.AddRange(source.Gates);
                    bool available=true;
                    foreach(var cost in source.Costs)
                    {
                        if(cost.Value>long.MaxValue/cycles) { available=false; break; }
                        long count=cost.Value*cycles;
                        long retained=allowed==null?InventoryReservations.ForConsumption(cost.Key):0;
                        if(!Ensure(cost.Key,checked(count+retained),stock,path,attempt,ref budget,allowed)) { available=false; break; }
                        attempt.Delta[cost.Key]=checked(attempt.Delta.GetValueOrDefault(cost.Key)-count);
                    }
                    if(!available) continue;
                    var action=source.Transaction?.Invoke(cycles)??source.Action;
                    if(attempt.First.Step==null && attempt.Gates.Count==0)
                    {
                        if(!trace && !action.CanStart()) continue;
                        attempt.First=(action.Instant?action:action with {SecondsPerItem=source.Seconds/source.Yield},id,checked(stock(id)+missing));
                    }
                    long produced=Math.Max(missing,checked((long)Math.Floor(cycles*source.Yield)));
                    attempt.Delta[id]=checked(attempt.Delta.GetValueOrDefault(id)+produced);
                    attempt.Seconds+=duration;
                    attempt.Phases?.Add(new(action,id,produced,duration,
                        source.Transaction==null?SupplyPhaseKind.Craft:SupplyPhaseKind.Purchase));
                    if(chosen==null || (preferNoPurchases?attempt.Purchases:0,attempt.Gates.Count,attempt.Seconds)
                        .CompareTo((preferNoPurchases?chosen.Purchases:0,chosen.Gates.Count,chosen.Seconds))<0) chosen=attempt;
                }
                if(chosen!=null) { plan.Use(chosen); return true; }
                if(allowTraining && Gathering.LevelGates(game,id) is { Length: > 0 } gates)
                {
                    plan.Gates.AddRange(gates);
                    plan.Delta[id]=checked(plan.Delta.GetValueOrDefault(id)+missing);
                    return true;
                }
                return false;
            }
            finally {path.Remove(id);}
        }
    }

    internal static (ActionStep Step,string Item,long Target) Plan(Game game,IReadOnlyDictionary<string,long> costs,int runs,Func<string,long> stock)
    {
        var book=Open(game);
        return book!=null && book.PlanUsableBatch(costs,runs,stock,out var first) ? first : default;
    }
    internal static Book Open(Game game,Func<string,bool> routeAvailable=null) =>
        game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity) && entity is BankEntity bank ? new(game,bank,false,false,routeAvailable:routeAvailable) : null;
    internal static (ActionStep Step,string Item,long Target) Next(Game game,string itemId,long desiredQuantity,Func<string,long> stock) =>
        Open(game)?.Next(itemId,desiredQuantity,stock) ?? default;
    internal static ActionStep Find(Game game,string itemId)
    {
        var book=Open(game);
        return book==null ? null : book.Next(itemId,checked(book.Stock(itemId)+1),book.Stock).Step;
    }
}
