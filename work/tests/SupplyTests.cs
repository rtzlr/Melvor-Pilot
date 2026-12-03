using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data.Items;

// Use the actual dependency ledger with known supplies, without starting Godot or loading a save.
internal static class SupplyTests
{
    static readonly Type sourceType=typeof(SupplyChain).GetNestedType("Source",BindingFlags.NonPublic);
    static readonly Type sourceList=typeof(List<>).MakeGenericType(sourceType);
    static readonly Type sourceIndex=typeof(Dictionary<,>).MakeGenericType(typeof(string),sourceList);

    sealed class Fixture
    {
        readonly IDictionary recipes=(IDictionary)Activator.CreateInstance(sourceIndex);
        readonly IDictionary shop=(IDictionary)Activator.CreateInstance(sourceIndex);
        internal readonly Dictionary<string,ActionStep[]> Direct=new();
        internal readonly Dictionary<string,long> Stock=new();
        internal readonly HashSet<string> Deferred=new();
        internal readonly HashSet<string> Locked=new();
        internal readonly HashSet<string> Currencies=new(){"MelvorBase:GoldPieces"};
        internal readonly List<(string Key,int Quantity,double Seconds)> Deliveries=new();

        internal void Recipe(string item,string label,Dictionary<string,long> costs,double seconds=1,bool purchase=false)
        {
            var step=Step(label,seconds);
            var index=purchase?shop:recipes;
            if(index[item]==null) index[item]=Activator.CreateInstance(sourceList);
            var source=Activator.CreateInstance(sourceType,new object[]{1d,costs,step,seconds,
                Array.Empty<LevelCondition>(),purchase?new Func<long,ActionStep>(_=>step):null});
            ((IList)index[item]).Add(source);
            Direct.TryAdd(item,Array.Empty<ActionStep>());
            foreach(string id in costs.Keys) Direct.TryAdd(id,Array.Empty<ActionStep>());
        }

        internal SupplyChain.Book Book(bool project=false,bool preferNoPurchases=false)
        {
            var book=(SupplyChain.Book)RuntimeHelpers.GetUninitializedObject(typeof(SupplyChain.Book));
            void Set(string key,object value)=>typeof(SupplyChain.Book).GetField(key,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(book,value);
            Set("sources",recipes);
            Set("shopSources",shop);
            Set("raw",Direct);
            Set("locked",Locked);
            Set("currencies",Currencies);
            Set("trace",project);
            Set("projectDeferredInputs",project);
            Set("preferNoPurchases",preferNoPurchases);
            Set("routeAvailable",new Func<string,bool>(key=>!Deferred.Contains(key)));
            Set("deliveries",new Lazy<ILookup<string,(Item,int,double,string)>>(()=>
                Deliveries.ToLookup(d=>d.Key,d=>((Item)null,d.Quantity,d.Seconds,"Farming"))));
            return book;
        }

        internal long Have(string id)=>Stock.GetValueOrDefault(id);
    }

    static ActionStep Step(string id,double seconds)=>new(id,()=>true,()=>{},()=>false,()=>{}) {
        StableId=id,SecondsPerItem=seconds
    };
    static void Check(bool success,string message)
    {
        if(!success) throw new InvalidOperationException(message);
    }

    static void FourRuneGoalsUseSharedEssence()
    {
        var fixture=new Fixture();
        var runes=new[]{"air","water","earth","fire"};
        foreach(string rune in runes) fixture.Recipe(rune,rune,new(){{"essence",1}});
        fixture.Direct["essence"]=new[]{Step("Mine Rune Essence",10)};
        // The bank adapter supplies a single total for unlocked stacks, whatever their tab.
        fixture.Stock["essence"]=9+11;
        var goals=runes.ToDictionary(rune=>rune,_=>5L);
        var book=fixture.Book();
        Check(book.Project(goals,fixture.Have,out var phases,out _,out _)
            && phases.All(phase=>phase.Kind==SupplyPhaseKind.Craft),"The four rows use existing stock.");
        fixture.Stock["essence"]-=3;
        Check(book.Project(goals,fixture.Have,out phases,out _,out _)
            && phases.Where(phase=>phase.Kind==SupplyPhaseKind.Gather).Sum(phase=>phase.Quantity)==3,
            "Only the shortfall is gathered after other work reserves three Essence.");
        fixture.Locked.Add("essence");
        fixture.Stock["essence"]=0;
        Check(!book.Project(goals,fixture.Have,out _,out _,out _),"Native mixed or locked Essence stays protected.");
    }

    static void DeferredSourceUsesDifferentStableId()
    {
        var fixture=new Fixture();
        var faster=Step("Windswept Shores",1);
        var slower=new ActionStep(faster.Name,()=>true,()=>{},()=>false,()=>{}) {StableId="second-spot",SecondsPerItem=2};
        fixture.Direct["brass"]=new[]{faster,slower};
        var book=fixture.Book();
        Check(book.Next("brass",5,fixture.Have).Step==faster,"Prefer the faster source first.");
        fixture.Deferred.Add(faster.SupplyKey);
        Check(book.Next("brass",5,fixture.Have).Step==slower,"A failed source cannot hide another spot with the same label.");
    }

    static void SandToGlassRequiresAnExplicitPurchase()
    {
        const string gold="MelvorBase:GoldPieces";
        var fixture=new Fixture();
        fixture.Recipe("sand","Buy sand",new(){{gold,2}},purchase:true);
        fixture.Recipe("glass","Make molten glass",new(){{"sand",1}});
        var costs=new Dictionary<string,long>{{"glass",5}};
        Check(!fixture.Book().PlanUsableBatch(costs,1,fixture.Have,out _),"The wallet cannot pay for sand.");
        var projection=fixture.Book(project:true,preferNoPurchases:true);
        Check(projection.Project(costs,fixture.Have,out var phases,out _,out _)
            && phases.Select(phase=>phase.Kind).SequenceEqual(new[]{SupplyPhaseKind.Funding,SupplyPhaseKind.Purchase,SupplyPhaseKind.Craft}),
            "Show the complete route and the shop funding dependency.");
        Check(!RoutePlanner.MaterialsReady(true,phases.Select(phase=>phase.Kind),false),"Materials-only cannot mark unpurchased sand ready.");
        fixture.Stock[gold]=10;
        Check(fixture.Book().PlanUsableBatch(costs,1,fixture.Have,out var first) && first.Step.Name=="Buy sand",
            "Processing starts with the shop item when it can be paid for.");
        fixture.Stock["sand"]=5;
        Check(projection.Project(costs,fixture.Have,out phases,out _,out _)
            && RoutePlanner.MaterialsReady(true,phases.Select(phase=>phase.Kind),false),"Stocked sand leaves just crafting for later.");
    }

    static void PotionUsesExpectedHerbs()
    {
        var fixture=new Fixture();
        fixture.Recipe("potion","Make potion",new(){{"herb",1}});
        fixture.Recipe("strong-potion","Make stronger potion",new(){{"herb",1}});
        fixture.Deliveries.Add(("herb",5,18));
        var book=fixture.Book(project:true);
        Check(book.Project(new Dictionary<string,long>{{"potion",5}},fixture.Have,out var phases,out _,out _)
            && phases[0].Kind==SupplyPhaseKind.PassiveDelivery && phases[0].Item=="herb" && phases[0].Seconds==18,
            "Plan the delivery inside the potion dependency.");
        Check(!book.Project(new Dictionary<string,long>{{"potion",4},{"strong-potion",3}},fixture.Have,out _,out _,out _),
            "One expected harvest cannot supply more herbs than it produces.");
    }

    internal static void Run()
    {
        Action[] tests={FourRuneGoalsUseSharedEssence,DeferredSourceUsesDifferentStableId,
            SandToGlassRequiresAnExplicitPurchase,PotionUsesExpectedHerbs};
        foreach(var test in tests) { test(); Console.WriteLine("PASS "+test.Method.Name); }
    }
}
