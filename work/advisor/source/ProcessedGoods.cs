using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Ranching;
using GamesByMalcs.Melvor2.Entities.Woodcutting;

internal static class ProcessedGoods
{
    static readonly ConditionalWeakTable<Game,HashSet<Item>> catalog=new();
    internal static bool Contains(Game game,Item item)=>catalog.GetValue(game,Build).Contains(item);

    static HashSet<Item> Build(Game game)
    {
        var processed=new HashSet<Item>();
        var raw=new HashSet<Item>();
        var data=game.Data;
        foreach(var recipe in data.GetDataRegistryOutput<ArtisanRecipe>().GetAllObjects()
            .Where(r=>r.Ingredients.Items.Count>0))
            processed.UnionWith(recipe.Products.Select(p=>p.Item));
        foreach(var recipe in data.GetDataRegistryOutput<FiremakingRecipe>().GetAllObjects()
            .Where(r=>r.Ingredients.Items.Count>0))
            processed.UnionWith(recipe.Products.Select(p=>p.Item));
        foreach(var recipe in data.GetDataRegistryOutput<HerbloreRecipe>().GetAllObjects()
            .Where(r=>r.Ingredients.Items.Count>0))
            processed.UnionWith(recipe.Products.Select(p=>p.Item));
        processed.UnionWith(data.GetDataRegistryOutput<GrainMillRecipe>().GetAllObjects().Select(r=>r.Product.Item));
        foreach(var recipe in data.GetDataRegistryOutput<FarmingRecipe>().GetAllObjects()) {
            if(recipe.Product.Item.Capabilities.TryGet<CompostCapability>(out _)) processed.Add(recipe.Product.Item);
            else raw.Add(recipe.Product.Item);
        }
        if(game.Entities.TryGetObjectById("MelvorBase:Cooking",out var cooking) && cooking is CookingEntity cook)
            processed.UnionWith(cook.Action.ActiveRecipes.Values.SelectMany(r=>r.Stats.Products.Values).Select(n=>n.Value.Item));
        if(game.Entities.TryGetObjectById("MelvorBase:Woodcutting",out var cutting) && cutting is WoodcuttingEntity wood)
            foreach(var tree in wood.Action.Trees.Values) {
                raw.Add(tree.Recipe.Product.Item);
                raw.UnionWith(tree.Stats.OnHitItemChances.Values.Concat(tree.Stats.OnCutItemChances.Values).Select(n=>n.Value.Item));
            }
        if(game.Entities.TryGetObjectById("MelvorBase:Mining",out var digging) && digging is MiningEntity mine)
            foreach(var rock in mine.Action.Rocks.Values) {
                raw.Add(rock.Recipe.Product.Item);
                raw.UnionWith(rock.Stats.OnHitItemChances.Values.Select(n=>n.Value.Item));
            }
        if(game.Entities.TryGetObjectById("MelvorBase:Fishing",out var fishing) && fishing is FishingEntity fish)
            foreach(var spot in fish.Action.Recipes.Values) {
                raw.Add(spot.Recipe.JunkItem);
                raw.UnionWith(spot.Recipe.RandomProducts.Items.Select(p=>p.Item));
                raw.UnionWith(spot.Recipe.SpecialProducts.Select(p=>p.Item));
            }
        raw.UnionWith(data.GetDataRegistryOutput<HuntingAnimal>().GetAllObjects()
            .SelectMany(a=>a.Products.Concat(a.SurveyingProducts)).Select(p=>p.Item));
        raw.UnionWith(data.GetDataRegistryOutput<RanchingAnimal>().GetAllObjects().SelectMany(a=>a.Products).Select(p=>p.Item));
        processed.ExceptWith(raw);
        return processed;
    }
}
