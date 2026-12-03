using System.Linq;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Thieving;

internal static class EmergencyFood
{
    static bool IsLocked(FoodComponent food, FoodItem candidate) =>
        RuntimeState.Options.BlocksConsumption(candidate.Item.Id) ||
        food.Inventory.Stacks.Any(stack => stack.Item == candidate.Item && stack.IsLocked);

    static System.Collections.Generic.IEnumerable<FoodItem> Available(FoodComponent food)
    {
        foreach (var item in food.Inventory.Stacks.Where(stack => !stack.IsPlaceholder && stack.Quantity > 0)
                     .Select(stack => stack.Item).Distinct())
        {
            if (!item.Capabilities.TryGet<FoodCapability>(out var capability) || capability.BaseHealing <= 0) continue;
            var candidate = new FoodItem(item, capability);
            if (!IsLocked(food, candidate) && food.Inventory.GetQuantity(item)>InventoryReservations.ForConsumption(item.Id)) yield return candidate;
        }
    }

    static long MathAvailable(FoodComponent food,FoodItem item) => System.Math.Max(0,food.Inventory.GetQuantity(item.Item)-InventoryReservations.ForConsumption(item.Item.Id));

    internal static bool HasFood(FoodComponent food) => Available(food).Any();
    internal static double HealingStock(FoodComponent food) =>
        Available(food).Sum(item=>(double)item.Food.BaseHealing*MathAvailable(food,item));
    internal static double PricePerHealing(FoodComponent food,GamesByMalcs.Melvor2.Entities.Bank.BankEntity bank) =>
        Available(food).Select(item=>System.Math.Max(0,bank.ItemSales.GetItemStats(item.Item).PricePerItem.Value)/(double)item.Food.BaseHealing)
            .DefaultIfEmpty(0).Max();

    internal sealed class Reserve(FoodComponent food, ICharacterHealth health)
    {
        long lastSample;
        double previous, burnPerSecond;
        internal int Target=> (int)System.Math.Clamp(System.Math.Max(health.Max*4d,burnPerSecond*600),1,int.MaxValue);
        internal bool Low(bool running)
        {
            long now=System.Environment.TickCount64;
            if(lastSample!=0 && now-lastSample<1000) return previous<=Alert;
            double supply=HealingStock(food);
            if(running && lastSample>0 && now-lastSample<10000 && supply<previous)
                burnPerSecond=System.Math.Max((previous-supply)*1000/(now-lastSample),burnPerSecond*0.9);
            previous=supply;
            lastSample=now;
            return supply<=Alert;
        }
        double Alert=>System.Math.Max(health.Max,burnPerSecond*180);
    }

    internal static string Describe(Game game, string goal, string focus)
    {
        string skill=goal.Split(' ')[0];
        if (skill!="Agility" && skill!="Thieving") skill=focus;
        if ((skill!="Agility" && skill!="Thieving") || !game.Entities.TryGetObjectById("MelvorBase:"+skill,out var entity)) return "";
        return entity switch {
            AgilityEntity agility => Read(agility.Food,agility.Action.Health),
            ThievingEntity thieving => Read(thieving.Food,thieving.Action.Health),
            _ => ""
        };
        static string Read(FoodComponent food,ICharacterHealth health)
        {
            long quantity=Available(food).Sum(item=>(long)MathAvailable(food,item));
            return $"{health.Current:N0} / {health.Max:N0} HP   |   {quantity:N0} edible items";
        }
    }

    internal static bool Maintain(FoodComponent food, ICharacterHealth health, int damage)
    {
        if (health.Current <= 0 || health.Max <= damage) return false;
        if (food.SelectedFood is { } selected && IsLocked(food, selected)) food.UnselectFood();
        // Bound work per game frame. Recheck health and stock after every bite.
        for (int bite = 0; bite < 64 && !health.IsFull; bite++)
        {
            int missing = health.Max - health.Current;
            var choice = Available(food)
                .Select(candidate => (Food: candidate, Healing: food.CreateStats(candidate).Healing.Value))
                .Where(candidate => candidate.Healing > 0)
                .OrderByDescending(candidate => System.Math.Min(missing, candidate.Healing))
                .ThenBy(candidate => candidate.Healing)
                .ThenBy(candidate => candidate.Food.Item.Id, System.StringComparer.Ordinal)
                .FirstOrDefault();
            if (choice.Food == null) break;
            if (food.SelectedFood?.Item != choice.Food.Item) food.SelectFood(choice.Food.Item);
            int before = health.Current;
            food.ManualEat();
            if (health.Current <= before) break;
        }
        return health.Current > damage;
    }
}
