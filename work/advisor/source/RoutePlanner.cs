using System;
using System.Linq;
using System.Collections.Generic;

internal static class RoutePlanner
{
    internal sealed record Recipe(string Name, double Xp, double Seconds, Dictionary<string,long> Cost);
    internal sealed record Unlock(int Level, Recipe Recipe);
    internal sealed record Route(string Skill, Unlock Goal, Recipe Train, int Runs, double Seconds,
        bool GoalStocked, Dictionary<string,long> Missing, double Coverage);

    // Goals are independent alternatives. Each starts from the same current inventory.
    internal static Route Best(string skill, double xpGap, IReadOnlyList<Unlock> targets,
        IEnumerable<Recipe> choices, IReadOnlyDictionary<string,long> bank, Func<Route,double> supplyTime = null)
    {
        var routes = new List<Route>();
        long Have(string item) => bank.TryGetValue(item, out long amount) ? amount : 0;
        foreach (var choice in choices)
        {
            double runs = Math.Ceiling(xpGap / choice.Xp);
            if (!(runs >= 1 && runs <= int.MaxValue && choice.Seconds > 0)) continue;
            int n = (int)runs;
            if (choice.Cost.Values.Any(v => v > long.MaxValue / n)) continue;
            var spent = choice.Cost.ToDictionary(c => c.Key, c => c.Value * n);
            var missing = spent.Where(c => c.Value > Have(c.Key))
                .ToDictionary(c => c.Key, c => c.Value - Have(c.Key));
            bool CanFund(Unlock target) => target.Recipe.Cost.All(c =>
                Have(c.Key) - spent.GetValueOrDefault(c.Key) >= c.Value);
            var funded = targets.FirstOrDefault(CanFund);
            double coverage = spent.Count == 0 ? 1 : spent.Min(c => Math.Min(1, Have(c.Key) / (double)c.Value));
            routes.Add(new(skill, funded ?? targets[0], choice, n, n * choice.Seconds,
                funded != null, missing, coverage));
        }
        if(supplyTime==null) return Rank(routes).FirstOrDefault();
        return routes.Select(route=>(Route:route, Seconds:route.Seconds+supplyTime(route)))
            .Where(option=>double.IsFinite(option.Seconds))
            .OrderBy(option=>option.Seconds).ThenByDescending(option=>option.Route.GoalStocked)
            .Select(option=>option.Route).FirstOrDefault();
    }

    internal static IOrderedEnumerable<Route> Rank(IEnumerable<Route> routes) =>
        routes.OrderBy(r => r.Missing.Count != 0)
            .ThenByDescending(r => r.Missing.Count == 0 && r.GoalStocked)
            .ThenByDescending(r => r.Coverage)
            .ThenBy(r => r.Missing.Count)
            .ThenBy(r => r.Seconds);
}
