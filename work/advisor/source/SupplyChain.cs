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
using GamesByMalcs.Melvor2.GameMenus.Pages;

internal static class SupplyChain
{
    internal sealed record Phase(ActionStep Step,string Item,long Quantity,double Seconds,bool Gathering);
    sealed record Source(int Yield, Dictionary<string,long> Costs, ActionStep Action, double Seconds, LevelCondition[] Gates);
    internal sealed record Production(ActionStep Action, IReadOnlyDictionary<string,long> Costs,
        ItemQuantityChance[] Outputs, double Seconds);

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
        readonly bool allowTraining;
        readonly bool trace;
        readonly Dictionary<string,ActionStep> raw = new();
        readonly Lazy<BankSales.Activity[]> byproducts;
        readonly HashSet<string> currencies = new();
        readonly HashSet<string> locked;
        internal long Stock(string id)
        {
            if (currencies.Contains(id) && game.Data.GetDataRegistryOutput<Currency>().TryGetObjectById(id,out var currency))
                return RuntimeState.Spendable(bank.Wallet.GetQuantity(currency),currency.LocalId);
            return bank.Inventory.Stacks.Where(s=>s.Item.Id==id && !s.IsLocked && !s.IsPlaceholder).Sum(s=>(long)s.Quantity);
        }

        internal Book(Game g,BankEntity b,bool allowTraining=false) : this(g,b,allowTraining,false) { }

        internal Book(Game g, BankEntity b, bool allowTraining,bool trace)
        {
            game=g; bank=b;
            this.allowTraining=allowTraining;
            this.trace=trace;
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
                        if(recipe.CurrentRewardMode!=null || !Allowed(gates)) continue;
                        var s=recipe.Stats;
                        Add(s.Products.Values.Select(n=>n.Value),s.ItemCost.Values.Select(n=>n.Value),s.CurrencyCost.Values.Select(n=>n.Value),
                            ActionStep.For(artisan,recipe),s.Interval.Value * Math.Max(1,s.Steps.Value)/1000d,gates);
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
        }
        bool Allowed(LevelCondition[] gates) => gates!=null && (allowTraining || gates.Length==0);
        internal bool IsCraftable(string itemId)=>sources.ContainsKey(itemId) ||
            Productions.Any(recipe=>recipe.Outputs.Any(product=>product.Item.Id==itemId));
        internal bool IsCurrency(string id)=>currencies.Contains(id);

        void Add(IEnumerable<ItemQuantityChance> outputs, IEnumerable<ItemQuantity> items,
            IEnumerable<CurrencyQuantity> prices, ActionStep action, double seconds, LevelCondition[] gates)
        {
            var costs=new Dictionary<string,long>();
            foreach(var c in items.Where(c=>c.Quantity>0)) costs[c.Item.Id]=costs.GetValueOrDefault(c.Item.Id)+c.Quantity;
            foreach(var c in prices.Where(c=>c.Quantity>0))
            {
                currencies.Add(c.Currency.Id);
                costs[c.Currency.Id]=checked(costs.GetValueOrDefault(c.Currency.Id)+c.Quantity);
            }
            if(costs.Keys.Any(id=>locked.Contains(id) || RuntimeState.Options.BlocksConsumption(id))) return;
            var original=action;
            bool Safe()=>costs.All(c=>!RuntimeState.Options.BlocksConsumption(c.Key) &&
                (IsCurrency(c.Key) || Stock(c.Key)>=c.Value+InventoryReservations.HeldForWork(c.Key))) &&
                !bank.Inventory.Stacks.Any(stack=>stack.IsLocked && costs.ContainsKey(stack.Item.Id));
            action=new ActionStep(original.Name,()=>Safe() && original.CanStart(),original.Start,original.IsRunning,original.Stop,
                ()=>Safe() && original.CanContinue()) {SourceId=original.SourceId,SourceSkill=original.SourceSkill,Outputs=original.Outputs};
            var products=outputs.Where(q=>q.Quantity>0 && q.Chance>0 && !costs.ContainsKey(q.Item.Id)).ToArray();
            if(gates.Length==0 && products.Length>0 && seconds>0 && double.IsFinite(seconds))
                Productions.Add(new(action,costs,products,seconds));
            foreach(var product in products.Where(q=>q.Chance>=1))
            {
                if (!sources.TryGetValue(product.Item.Id,out var alternatives)) sources[product.Item.Id]=alternatives=new();
                alternatives.Add(new(product.Quantity,costs,action,seconds,gates));
            }
        }
        sealed class Ledger
        {
            internal Dictionary<string,long> Delta=new();
            internal (ActionStep Step,string Item,long Target) First;
            internal List<LevelCondition> Gates=new();
            internal double Seconds;
            internal List<Phase> Phases;
            internal Ledger Copy()=>new() { Delta=new(Delta), First=First, Gates=new(Gates), Seconds=Seconds,Phases=Phases==null?null:new(Phases) };
            internal void Use(Ledger chosen) { Delta=chosen.Delta; First=chosen.First; Gates=chosen.Gates; Seconds=chosen.Seconds;Phases=chosen.Phases; }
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
            if(locked.Contains(id) || RuntimeState.Options.BlocksConsumption(id))
                return ("Protected stock: "+id.Split(':').Last()+".","Review the bank lock and item protection in Preferences.");
            if(currencies.Contains(id)) return ("Insufficient spendable "+id.Split(':').Last()+".","Add currency or review spending limits in Preferences.");
            string Name(string key)=>System.Text.RegularExpressions.Regex.Replace(key.Split(':').Last(),"(?<=[a-z])(?=[A-Z])"," ");
            var shortages=(sources.GetValueOrDefault(id)??Enumerable.Empty<Source>())
                .SelectMany(source=>source.Costs.Where(cost=>stock(cost.Key)<cost.Value+InventoryReservations.HeldForWork(cost.Key)))
                .Select(cost=>Name(cost.Key)).Distinct().Take(4).ToArray();
            string missing=$"{Math.Max(0,desired-stock(id)):N0} {Name(id)}";
            string action=shortages.Length==0?"Unlock a source in Melvor or add the missing items to the bank."
                :"Check these recipe inputs: "+string.Join(", ",shortages)+".";
            return ("Need "+missing+"; no reachable supply route is available.",action);
        }

        bool Ensure(string id,long desired,Func<string,long> stock,HashSet<string> path,Ledger plan,ref int budget,Predicate<string> allowed=null)
        {
            if(allowed?.Invoke(id)==false) return false;
            long have=checked(stock(id)+plan.Delta.GetValueOrDefault(id));
            if(have>=desired) return true;
            if(locked.Contains(id) || currencies.Contains(id) || path.Count>=12 || --budget<0 || !path.Add(id)) return false;
            try
            {
                long missing=desired-have;
                if (!raw.TryGetValue(id,out var direct)) raw[id]=direct=
                    new[]{Gathering.Find(game,id),FoodSkills.FindFish(game,id)}
                        .Where(step=>step!=null).OrderBy(step=>step.SecondsPerItem).FirstOrDefault() ??
                    Gathering.FindByproduct(bank,id,byproducts.Value);
                Ledger chosen=null;
                if(direct!=null)
                {
                    chosen=plan.Copy();
                    if(chosen.First.Step==null) chosen.First=(direct,id,checked(stock(id)+missing));
                    chosen.Delta[id]=checked(chosen.Delta.GetValueOrDefault(id)+missing);
                    double seconds=missing*(direct.SecondsPerItem>0 ? direct.SecondsPerItem : 10);
                    chosen.Seconds+=seconds;
                    if(trace)chosen.Phases?.Add(new(direct,id,missing,seconds,true));
                }
                sources.TryGetValue(id,out var choices);
                foreach(var source in (choices ?? Enumerable.Empty<Source>()).OrderBy(s=>s.Gates.Length>0).ThenBy(s=>s.Seconds/s.Yield))
                {
                    long cycles=1+(missing-1)/source.Yield;
                    if(chosen!=null && chosen.Gates.Count==plan.Gates.Count &&
                        (source.Gates.Length>0 || plan.Seconds+cycles*source.Seconds>=chosen.Seconds)) continue;
                    var attempt=plan.Copy();
                    attempt.Gates.AddRange(source.Gates);
                    bool available=true;
                    foreach(var cost in source.Costs)
                    {
                        if(cost.Value>long.MaxValue/cycles) { available=false; break; }
                        long count=cost.Value*cycles;
                        long retained=allowed==null?InventoryReservations.HeldForWork(cost.Key):0;
                        if(!Ensure(cost.Key,checked(count+retained),stock,path,attempt,ref budget,allowed)) { available=false; break; }
                        attempt.Delta[cost.Key]=checked(attempt.Delta.GetValueOrDefault(cost.Key)-count);
                    }
                    if(!available) continue;
                    if(attempt.First.Step==null && attempt.Gates.Count==0)
                    {
                        if(!trace && !source.Action.CanStart()) continue;
                        attempt.First=(source.Action,id,checked(stock(id)+missing));
                    }
                    attempt.Delta[id]=checked(attempt.Delta.GetValueOrDefault(id)+checked(cycles*source.Yield));
                    attempt.Seconds+=cycles*source.Seconds;
                    if(trace)attempt.Phases?.Add(new(source.Action,id,checked(cycles*source.Yield),cycles*source.Seconds,false));
                    if(chosen==null || attempt.Gates.Count<chosen.Gates.Count ||
                        (attempt.Gates.Count==chosen.Gates.Count && attempt.Seconds<chosen.Seconds)) chosen=attempt;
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
        return book!=null && book.PlanBatch(costs,runs,stock,out var first) ? first : default;
    }
    internal static Book Open(Game game) =>
        game.Entities.TryGetObjectById("MelvorBase:Bank",out var entity) && entity is BankEntity bank ? new(game,bank) : null;
    internal static (ActionStep Step,string Item,long Target) Next(Game game,string itemId,long desiredQuantity,Func<string,long> stock) =>
        Open(game)?.Next(itemId,desiredQuantity,stock) ?? default;
    internal static ActionStep Find(Game game,string itemId)
    {
        var book=Open(game);
        return book==null ? null : book.Next(itemId,checked(book.Stock(itemId)+1),book.Stock).Step;
    }
}
