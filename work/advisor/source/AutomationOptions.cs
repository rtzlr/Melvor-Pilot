using System;
using System.Collections.Generic;
using System.Globalization;

internal sealed class AutomationOptions
{
    internal const string MasteryMode = "Mastery";
    internal static readonly string[] Priorities = { "Progression", "XP per hour", "GP per hour", "Skill upgrades", "Passive XP", MasteryMode };
    internal static readonly string FileName = "automation-options.txt";
    internal string Priority = "Progression";
    internal long GoldFloor, GoldTarget;
    internal int ItemReserve = 200, BankBuyAt = 3, BankPrepareAt = 8, CraftBatch = 20;
    internal bool Tools = true, BankSpace = true, Astrology = true, Farming = true, Ranching = true,
        Sales = true, EarnGold = true, Restock = true, Thieving = true, Agility = true;
    internal bool SellOtherSurplus, SellExistingForGp, BuyRanchAnimals;
    internal bool FarmingUpgrades=true, RanchingUpgrades=true, QueueFirst=true;
    internal bool TendPassiveSkillsDuringFocus=true;
    internal bool DryRun, ApproveSales, LockLoadout, AutoToolbelt;
    internal bool ResumeAfterQueue=true;
    internal int OfflineHours=8, ThievingToolLimit=200;
    internal string ThievingPriority="XP", ThievingTarget="";
    internal string FishingBait="";
    internal readonly Dictionary<string,int> ItemRules=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
    internal int ReserveFor(string id)
    {
        int amount;
        return ItemRules.TryGetValue(id,out amount) && amount>=0 ? amount : ItemReserve;
    }
    internal bool BlocksSale(string id) { int rule; return ItemRules.TryGetValue(id,out rule) && rule<0; }
    internal bool BlocksConsumption(string id) { int rule; return ItemRules.TryGetValue(id,out rule) && rule==-2; }

    internal static AutomationOptions Parse(string text,long legacyGoldFloor)
    {
        var values=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var line in text.Split('\n'))
        {
            int split=line.IndexOf('=');
            if(split>0) values[line.Substring(0,split)]=line.Substring(split+1).Trim();
        }
        var options=new AutomationOptions();
        string priority;
        if(values.TryGetValue("Priority",out priority)) {
            if(priority=="Tool upgrades") priority="Skill upgrades";
            if(Array.IndexOf(Priorities,priority)>=0) options.Priority=priority;
        }
        options.GoldFloor=Number(values,"GoldFloor",legacyGoldFloor,1000000000000L);
        options.GoldTarget=Number(values,"GoldTarget",0,1000000000000L);
        options.ItemReserve=(int)Number(values,"ItemReserve",200,100000);
        options.BankBuyAt=(int)Number(values,"BankBuyAt",3,100);
        options.BankPrepareAt=Math.Max(options.BankBuyAt,(int)Number(values,"BankPrepareAt",8,100));
        options.CraftBatch=Math.Max(1,(int)Number(values,"CraftBatch",20,200));
        options.Tools=Flag(values,"Tools"); options.BankSpace=Flag(values,"BankSpace"); options.Astrology=Flag(values,"Astrology");
        options.Farming=Flag(values,"Farming"); options.Ranching=Flag(values,"Ranching"); options.Sales=Flag(values,"Sales");
        options.FarmingUpgrades=values.ContainsKey("FarmingUpgrades")?Flag(values,"FarmingUpgrades"):options.Farming;
        options.RanchingUpgrades=values.ContainsKey("RanchingUpgrades")?Flag(values,"RanchingUpgrades"):options.Ranching;
        options.QueueFirst=Flag(values,"QueueFirst");
        options.TendPassiveSkillsDuringFocus=Flag(values,"TendPassiveSkillsDuringFocus");
        options.EarnGold=Flag(values,"EarnGold"); options.Restock=Flag(values,"Restock"); options.Thieving=Flag(values,"Thieving");
        options.Agility=Flag(values,"Agility");
        options.SellExistingForGp=values.TryGetValue("SellExistingForGp",out priority) && priority=="1";
        options.SellOtherSurplus=values.TryGetValue("SellOtherSurplus",out priority) && priority=="1";
        options.BuyRanchAnimals=values.TryGetValue("BuyRanchAnimals",out priority) && priority=="1";
        options.DryRun=values.TryGetValue("DryRun",out priority) && priority=="1";
        options.ApproveSales=values.TryGetValue("ApproveSales",out priority) && priority=="1";
        options.LockLoadout=values.TryGetValue("LockLoadout",out priority) && priority=="1";
        options.AutoToolbelt=values.TryGetValue("AutoToolbelt",out priority) && priority=="1";
        options.ResumeAfterQueue=Flag(values,"ResumeAfterQueue");
        if(values.TryGetValue("FishingBait",out priority)) options.FishingBait=priority;
        options.OfflineHours=(int)Math.Max(1,Number(values,"OfflineHours",8,72));
        options.ThievingToolLimit=(int)Number(values,"ThievingToolLimit",200,100000);
        if(values.TryGetValue("ThievingPriority",out priority) && Array.IndexOf(new[]{"Special targets","XP","GP","Specific loot"},priority)>=0)
            options.ThievingPriority=priority;
        if(values.TryGetValue("ThievingTarget",out priority)) options.ThievingTarget=priority;
        foreach(var pair in values) {
            int rule;
            if(pair.Key.StartsWith("ItemRule.",StringComparison.Ordinal) && pair.Key.Length>9 &&
                Int32.TryParse(pair.Value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out rule) && rule>=-2 && rule<=1000000)
                options.ItemRules[pair.Key.Substring(9)]=rule;
        }
        return options;
    }

    static long Number(Dictionary<string,string> values,string key,long fallback,long max)
    {
        string text; long value;
        if(!values.TryGetValue(key,out text) || !long.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value)) value=fallback;
        return Math.Max(0,Math.Min(max,value));
    }

    static bool Flag(Dictionary<string,string> values,string key)
    {
        string text;
        return !values.TryGetValue(key,out text) || text!="0";
    }

    internal string Serialize()
    {
        var lines=new List<string>{
            "Priority="+Priority, Pair("GoldFloor",GoldFloor), Pair("GoldTarget",GoldTarget), Pair("ItemReserve",ItemReserve),
            Pair("BankBuyAt",BankBuyAt), Pair("BankPrepareAt",BankPrepareAt), Pair("CraftBatch",CraftBatch),
            Pair("Tools",Tools), Pair("BankSpace",BankSpace), Pair("Astrology",Astrology), Pair("Farming",Farming),
            Pair("Ranching",Ranching), Pair("BuyRanchAnimals",BuyRanchAnimals), Pair("Sales",Sales), Pair("EarnGold",EarnGold), Pair("Restock",Restock),
            Pair("Thieving",Thieving), Pair("Agility",Agility), Pair("SellOtherSurplus",SellOtherSurplus), Pair("SellExistingForGp",SellExistingForGp),
            Pair("DryRun",DryRun),Pair("ApproveSales",ApproveSales),Pair("LockLoadout",LockLoadout),Pair("AutoToolbelt",AutoToolbelt),
            Pair("ResumeAfterQueue",ResumeAfterQueue),Pair("QueueFirst",QueueFirst),
            Pair("FarmingUpgrades",FarmingUpgrades),Pair("RanchingUpgrades",RanchingUpgrades),
            Pair("TendPassiveSkillsDuringFocus",TendPassiveSkillsDuringFocus),
            "FishingBait="+FishingBait,
            Pair("OfflineHours",OfflineHours),Pair("ThievingToolLimit",ThievingToolLimit),
            "ThievingPriority="+ThievingPriority,"ThievingTarget="+ThievingTarget
        };
        foreach(var rule in ItemRules) lines.Add(Pair("ItemRule."+rule.Key,rule.Value));
        return string.Join("\n",lines);
    }

    static string Pair(string key,long value) { return key+"="+value.ToString(CultureInfo.InvariantCulture); }
    static string Pair(string key,bool value) { return Pair(key,value?1L:0L); }
}
