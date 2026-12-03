using System;
using System.Collections.Generic;
using System.Linq;
using GamesByMalcs.Melvor2.Core.InventoryWalletTransactions;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Ranching;

internal static partial class PassiveSkills
{
    sealed record RanchJob(string Name,InventoryWalletTransaction[] Costs,ItemQuantity[] Feed,Func<string> Execute=null);

    static IEnumerable<ActiveRanchingAnimal> Herd(RanchingPassiveComponent ranch) =>
        ranch.ActiveLand.Values.Where(l=>l.IsPurchased && l.ActiveEnclosure!=null).SelectMany(l=>l.ActiveEnclosure.ActiveAnimals);

    static bool CanPayRanch(RanchJob job,BankEntity bank) =>
        job.Costs.All(t=>Payable(bank,t)) &&
        job.Costs.SelectMany(t=>t.Items.Removals).Concat(job.Feed).GroupBy(c=>c.Item)
            .All(g=>!Locked(bank,g.Key) && bank.Inventory.GetQuantity(g.Key)-InventoryReservations.ForConsumption(g.Key.Id)>=g.Sum(c=>(long)c.Quantity)) &&
        job.Costs.SelectMany(t=>t.Currencies.TotalCurrency).GroupBy(c=>c.Key).All(g=>
            RuntimeState.Spendable(bank.Wallet.GetQuantity(g.Key),g.Key.LocalId)>=-g.Sum(c=>c.Value));

    static IEnumerable<RanchJob> RanchJobs(RanchingPassiveComponent ranch,BankEntity bank,bool expand,bool projectsOnly=false,bool upkeepOnly=false,
        RanchingAnimal requiredAnimal=null,Item requiredProduct=null,int requiredCount=1,bool sameEnclosure=true)
    {
        bool buyAnimals=RuntimeState.Options.BuyRanchAnimals;
        bool targeted=requiredAnimal!=null || requiredProduct!=null;
        bool Wanted(RanchingAnimal animal)=> (requiredAnimal==null || animal==requiredAnimal) &&
            (requiredProduct==null || animal.Products.Any(p=>p.Item==requiredProduct));
        var herd=Herd(ranch).ToArray();
        var food=herd.SelectMany(a=>a.Stats.Eats.Values.Select(n=>n.Value)).GroupBy(c=>c.Item)
            .Select(g=>new ItemQuantity(g.Key,(int)Math.Min(int.MaxValue,g.Sum(c=>(long)c.Quantity)))).ToArray();
        long Unlocked(Item item)=>Locked(bank,item)?0:Math.Max(0,bank.Inventory.GetQuantity(item)-InventoryReservations.ForConsumption(item.Id));
        bool ShortOfFeed()=>food.Any(c=>Unlocked(c.Item)<c.Quantity);
        if(!projectsOnly && RuntimeState.Options.Ranching && ShortOfFeed()) {
            yield return new("Restock Ranching feed",Array.Empty<InventoryWalletTransaction>(),food
                .Select(c=>new ItemQuantity(c.Item,(int)Math.Min(int.MaxValue,c.Quantity*3L))).ToArray());
        }

        var sites=ranch.ActiveLand.Values.Where(l=>Met(l.Land.Requirements)&&Met(l.Land.DisplayRequirements))
            .OrderByDescending(l=>l.IsPurchased).ThenBy(l=>l.Land.Id,StringComparer.Ordinal).ToArray();
        if(!projectsOnly && RuntimeState.Options.Ranching)
        foreach(var site in sites) {
            var pen=site.ActiveEnclosure;
            if(pen?.CurrentEnclosure==null || pen.Maintenance>=.75) continue;
            var current=pen.CurrentEnclosure;
            yield return new("Repair "+current.DisplayName.Text,new[]{ranch.GetRepairCostsTransaction(current.Costs,pen.Maintenance)},
                Array.Empty<ItemQuantity>(),()=>{
                    double before=pen.Maintenance;
                    pen.Repair();
                    return pen.Maintenance>before?"Repaired "+current.DisplayName.Text:null;
                });
        }
        if(upkeepOnly) yield break;
        bool upgrades=RuntimeState.Options.RanchingUpgrades;
        foreach(var site in sites.Where(l=>l.IsPurchased && l.ActiveEnclosure?.CurrentEnclosure!=null)) {
            var pen=site.ActiveEnclosure;
            bool full=pen.ActiveAnimals.Count>=pen.CurrentEnclosure.AnimalLimit;
            if(upgrades && (full || targeted && sameEnclosure && pen.CurrentEnclosure.AnimalLimit<requiredCount) && !ShortOfFeed() && pen.NextEnclosure is { } next && Met(next.Requirements) && Met(next.DisplayRequirements) &&
                Met(next.Category.Requirements) && Met(next.Category.DisplayRequirements) && pen.IsUpgradeOfCurrent(next) && (!targeted || next.Animals.Any(Wanted)))
                yield return new("Upgrade to "+next.DisplayName.Text,new[]{ranch.GetBuildCostsTransaction(next.Costs)},food,()=>{
                    pen.UpgradeTo(next);
                    return pen.CurrentEnclosure==next?"Upgraded to "+next.DisplayName.Text:null;
                });

            if(!targeted && upgrades && pen.ActiveAnimals.Count>0)
                foreach(var upgrade in ranch.AvailableUpgrades.Where(u=>!pen.ActiveUpgrades.Contains(u) &&
                    Met(u.Requirements)&&Met(u.DisplayRequirements)))
                    yield return new("Buy "+upgrade.DisplayName.Text+" for "+pen.CurrentEnclosure.DisplayName.Text,
                        new[]{ranch.GetBuildCostsTransaction(upgrade.Costs)},food,()=>{
                            pen.PurchaseEnclosureUpgrade(upgrade);
                            return pen.ActiveUpgrades.Contains(upgrade)?"Bought "+upgrade.DisplayName.Text+
                                " for "+pen.CurrentEnclosure.DisplayName.Text:null;
                        });

            if(projectsOnly || !buyAnimals || full || ShortOfFeed()) continue;
            foreach(var animal in pen.CurrentEnclosure.Animals.Where(a=>site.Animals.Contains(a) && AnimalOpen(a) && Wanted(a))
                .OrderByDescending(a=>a.BaseExperience)) {
                if(targeted && (sameEnclosure
                    ? pen.CurrentEnclosure.AnimalLimit<requiredCount || pen.ActiveAnimals.Count(a=>a.Recipe==animal)>=requiredCount
                    : herd.Count(a=>a.Recipe==animal)>=requiredCount)) continue;
                if(!pen.DummyActiveAnimals.TryGetValue(animal,out var model) || !pen.CanAddNewAnimal(animal)) continue;
                var feed=food.Concat(model.Stats.Eats.Values.Select(n=>n.Value)).ToArray();
                yield return new("Add "+animal.DisplayName.GetPluralText(1)+" to "+pen.CurrentEnclosure.DisplayName.Text,
                    new[]{pen.GetAnimalCosts(animal)},feed,()=>RuntimeState.Options.BuyRanchAnimals && pen.AddNewAnimal(animal,false)
                        ?"Added "+animal.DisplayName.GetPluralText(1):null);
            }
        }

        if(!upgrades || ShortOfFeed()) yield break;
        bool established=sites.Any(l=>l.IsPurchased && l.ActiveEnclosure?.ActiveAnimals.Count>0);
        bool existingCapacity=!targeted && sites.Any(l=>l.IsPurchased && (l.ActiveEnclosure?.CurrentEnclosure==null ||
            l.ActiveEnclosure.ActiveAnimals.Count<l.ActiveEnclosure.CurrentEnclosure.AnimalLimit));
        foreach(var site in sites.Where(l=>l.ActiveEnclosure?.CurrentEnclosure==null &&
            (l.IsPurchased || !existingCapacity && (expand || !established)))) {
            foreach(var type in site.DummyActiveEnclosures.Keys.Where(e=>Met(e.Requirements)&&Met(e.DisplayRequirements)&&
                Met(e.Category.Requirements)&&Met(e.Category.DisplayRequirements)&&
                (!ranch.FirstEnclosureCache.TryGetValue(e,out var first) || first==e) && (!targeted || e.Animals.Any(Wanted)))
                .OrderByDescending(e=>e.Animals.Where(AnimalOpen).Select(a=>a.BaseExperience).DefaultIfEmpty().Max())) {
                var costs=new List<InventoryWalletTransaction>();
                if(!site.IsPurchased) costs.Add(ranch.GetBuildCostsTransaction(site.Land.Costs));
                costs.Add(ranch.GetBuildCostsTransaction(type.Costs));
                string Build() {
                    if(!site.IsPurchased) site.PurchaseLand();
                    if(site.IsPurchased) site.BuildEnclosure(type);
                    return site.ActiveEnclosure?.CurrentEnclosure==type?"Built "+type.DisplayName.Text:null;
                }
                if(!buyAnimals || projectsOnly) {
                    yield return new("Establish "+type.DisplayName.Text,costs.ToArray(),food,Build);
                    continue;
                }
                foreach(var animal in type.Animals.Where(a=>AnimalOpen(a) && Wanted(a)).OrderByDescending(a=>a.BaseExperience)) {
                    var stockedCosts=costs.Append(ranch.GetBuildCostsTransaction(animal.PurchaseCosts)).ToArray();
                    yield return new("Establish "+type.DisplayName.Text,stockedCosts,food.Concat(animal.Eats).ToArray(),Build);
                }
            }
        }
    }

    static bool AnimalOpen(RanchingAnimal animal)=>Met(animal.Requirements)&&Met(animal.DisplayRequirements)&&
        Met(animal.Category.Requirements)&&Met(animal.Category.DisplayRequirements);
}
