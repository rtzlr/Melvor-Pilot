using System;
using System.Collections.Generic;
using System.Linq;

internal static class UnitTests
{
    internal static void Run()
    {
        Action[] cases = {
            QueueOnlyUsesFirstPendingGoal, FlexibleQueueHonorsFocusAndPriorities, UpkeepRespectsFocusPreferenceAndQueueOnly, TemplatesUseFreshGoalIds,MasteryModeRespectsQueueOnly,
            QueuePersistencePreservesOrderAndMode, QueuePersistenceRejectsBadRows, QueueRulesRoundTrip,
            ProfilePathsAreIsolated, SettingsMigrateLegacyValues, SettingsRoundTrip,
            SnapshotsPreserveValues, SnapshotsRequireCompatibleBuild,
            RouteRankingPrefersReadyUnlocks, RouteRankingIncludesSupplyTime,
            FundingCheckpointsRespectFocus, PlannedTransactionsDeferChanges, QueueSkipsBeforeSelectingHead, QueueRulesRespectMissingTargets,
            RunnerTests.CookingUsesExistingFish,RunnerTests.ManualStopIsRespected,RunnerTests.DelayedStartIsCancelled,RunnerTests.ManualCompletionsAreExcluded,
            RunnerTests.InstantShopSupplyReachesTarget, RunnerTests.UntrackedManualRestartIsRespected,
            RunnerTests.ItemCreditStopsWithOwnership, RunnerTests.CookThenFishAfterRestart, MasteryRanksQuickTasksAheadOfPets,
            GoldSalesRequireOpeningStockOptIn, ThievingDefaultsToXp, GoldForecastsRespectFloorAndFocus,
            TrainingCostsCanReverseRankings, ProductiveBatchesAreKept, FishingRespectsPinnedCatches, BeastcraftingRewardOddsUseNativeSteps
        };
        var failures=new List<string>();
        foreach(var test in cases)
        {
            try { test(); Console.WriteLine("PASS "+test.Method.Name); }
            catch(Exception error) { failures.Add(test.Method.Name+": "+error.Message); }
        }
        if(failures.Count>0) throw new Exception(string.Join(Environment.NewLine,failures));
        Console.WriteLine($"{cases.Length} unit tests passed.");
    }

    static void Require(bool condition,string message)
    {
        if(!condition) throw new InvalidOperationException(message);
    }

    static GoalWorkspace.Entry Goal(int id,string target,int quantity=1)
        => new(id.ToString("x32"),"Item stock",target,quantity);

    static void MasteryRanksQuickTasksAheadOfPets()
    {
        var quick=RoutePlanner.MasteryRank(false,false,30,false);
        var longTask=RoutePlanner.MasteryRank(false,false,1800,true);
        var pet=RoutePlanner.MasteryRank(true,false,1,true);
        Require(quick.CompareTo(longTask)<0 && quick.CompareTo(pet)<0,"Short deterministic tasks beat preferred long tasks and pet hunts.");
    }

    static void GoldForecastsRespectFloorAndFocus()
    {
        long floor=RoutePlanner.SaleFloor(20,100);
        Require(floor==100 && RoutePlanner.SaleGrowth(50,floor,30)==0 && RoutePlanner.SaleGrowth(80,floor,40)==20,
            "Production only credits units the seller would release.");
        Require(RoutePlanner.SaleGrowth(130,floor,40)==40,"Existing saleable stock is valued once.");
        Require(!RoutePlanner.MatchesIncomeFocus("Mining","Cooking") && RoutePlanner.MatchesIncomeFocus("Mining","Mining")
            && RoutePlanner.MatchesIncomeFocus("All skills","Cooking"),"Only lead activities are constrained by GP focus.");
    }

    static void TrainingCostsCanReverseRankings()
    {
        double thug=.96*20/RoutePlanner.AttemptSeconds(2,.96,2,0);
        double fletcher=.62*45/RoutePlanner.AttemptSeconds(2,.62,4,1);
        Require(thug>fletcher && thug<.95*45/RoutePlanner.AttemptSeconds(2,.95,4,0),
            "Higher XP per success only wins when equipment and food-adjusted throughput support it.");
        double hunt=RoutePlanner.TimeForExperience(9000,9.5,10,75,.12);
        Require(hunt<9000d/10 && RoutePlanner.TimeForExperience(9000,9.5,10,900,.12)>9000d/10,
            "An affordable journal unlock can beat a mature animal when it pays back in time.");
        Require(RoutePlanner.RepeatedSupplySeconds(0,40,120,20)==200,"Mastery charges for five later batches.");
        Require(RoutePlanner.ProgressionValueSeconds(50,100000,1)==-10,"Byproduct value cannot dominate actual training time.");
    }

    static void BeastcraftingRewardOddsUseNativeSteps()
    {
        Require(Math.Abs(RoutePlanner.AtLeastOne(.01,5)-(1-Math.Pow(.99,5)))<1e-10,
            "An Astral Offering rolls once per recipe with the native step-adjusted probability.");
        Require(Math.Abs(RoutePlanner.AtLeastOne(.25,2)-.4375)<1e-10,
            "A two-step collectible forecast uses the chance of at least one drop.");
    }

    static void FishingRespectsPinnedCatches()
    {
        foreach(string fish in new[]{"Raw Sea Brass","Minnow","Sardine"}) {
            Require(RoutePlanner.CanTargetCatch(false,false,false),fish+" is a valid natural catch without a pin.");
            Require(RoutePlanner.CanTargetCatch(false,true,true),fish+" already pinned works with locked loadout.");
            Require(!RoutePlanner.CanTargetCatch(false,true,false),fish+" cannot be targeted through a conflicting locked pin.");
            Require(RoutePlanner.CanTargetCatch(true,true,false),fish+" can replace a pin when the game and preferences allow it.");
        }
    }

    static void ProductiveBatchesAreKept()
    {
        Require(RoutePlanner.ShouldKeepBatch(true,true,true),"Preserve a viable committed batch.");
        Require(!RoutePlanner.ShouldKeepBatch(true,false,true) && !RoutePlanner.ShouldKeepBatch(true,true,false),
            "An unavailable or bank-blocked batch does not prevent review.");
    }

    static void ThievingDefaultsToXp()
    {
        Require(AutomationOptions.Parse("",0).ThievingPriority=="XP","New profiles should default to Thieving XP.");
        Require(AutomationOptions.Parse("ThievingPriority=Special targets",0).ThievingPriority=="Special targets","Keep an explicit existing choice.");
    }

    static void GoldSalesRequireOpeningStockOptIn()
    {
        var legacy=AutomationOptions.Parse("Priority=GP per hour\nSales=1",0);
        Require(!legacy.SellExistingForGp,"Legacy bank sales must not opt in to GP mode opening-stock sales.");
        legacy.SellExistingForGp=true;
        Require(AutomationOptions.Parse(legacy.Serialize(),0).SellExistingForGp,"The opt-in should persist.");
    }

    static void QueueSkipsBeforeSelectingHead()
    {
        var rows=new[]{Goal(1,"Skip"),Goal(2,"Skip"),Goal(3,"Wait"),Goal(4,"Later")};
        var policy=new GoalQueuePolicy(true,"All skills",true,false);
        Require(policy.Candidates(rows,e=>e.Target=="Skip").Single()==rows[2],"Skipping must continue to the first eligible queued row only.");
    }

    static void QueueRulesRespectMissingTargets()
    {
        Require(!GoalWorkspace.RuleMet("Stock remaining","missing",0,0,_=>null,_=>null),"A missing item must not be treated as an empty stack.");
        Require(GoalWorkspace.RuleMet("Stock remaining","fish",0,0,_=>0,_=>null),"An empty known stack should trigger the stop.");
        Require(GoalWorkspace.RuleMet("Minutes","",1,60000,_=>null,_=>null),"A time rule should trigger at the exact limit.");
    }

    static void QueueOnlyUsesFirstPendingGoal()
    {
        var first=Goal(1,"Logs");
        var later=Goal(2,"Ore");
        var policy=new GoalQueuePolicy(true,"Mining",false,true);
        Require(policy.Candidates(new[]{first,later}).SequenceEqual(new[]{first}),"Only the head is eligible.");
        Require(policy.Current(new[]{first,later},later.Id)==first,"An active later goal cannot preempt the head.");
        Require(!policy.AutomaticBeforeQueue && !policy.AutomaticAfterQueue,"Disabled automatic planning.");
        Require(policy.WaitsWhenEmpty(false) && policy.WaitsWhenEmpty(true),"Wait when empty or complete.");
        Require(policy.MayPrepareQueuedUnlock,"Allow prerequisites of the queued goal.");
    }

    static void FlexibleQueueHonorsFocusAndPriorities()
    {
        var a=Goal(1,"Logs");
        var b=Goal(2,"Ore");
        var policy=new GoalQueuePolicy(false,"All skills",true,false);
        Require(policy.Candidates(new[]{a,b}).SequenceEqual(new[]{a,b}),"Eligible later goals are preserved.");
        Require(policy.Current(new[]{a,b},b.Id)==b,"Active flexible selection remains current.");
        Require(policy.AutomaticAfterQueue && !policy.AutomaticBeforeQueue,"Queue-first fallback order.");
        Require(policy.WaitsWhenEmpty(true) && !policy.WaitsWhenEmpty(false),"Only a previously populated queue stops automatic work.");
        policy=policy with {QueueFirst=false,ResumeAfterQueue=true};
        Require(policy.AutomaticBeforeQueue && !policy.MayPrepareQueuedUnlock && !policy.WaitsWhenEmpty(true),"Automatic-first preferences.");
        policy=policy with {Focus="Mining"};
        Require(!policy.Candidates(new[]{a,b}).Any() && policy.Current(new[]{a,b},b.Id)==null,"Specific skill pauses a flexible queue.");
    }

    static void QueueRulesRoundTrip()
    {
        var entry=new GoalWorkspace.Entry(1.ToString("x32"),"Skill level","MelvorBase:Woodcutting",50) {
            Activity="MelvorBase:Woodcutting|woodcutting:MelvorBase:Oak",
            Condition="Bank stock",ConditionTarget="MelvorBase:OakLog",ConditionAmount=200,SkipIfFalse=true,
            Stop="Minutes",StopAmount=30
        };
        var settings=new GoalWorkspace.Settings {Start=entry.Id,Repeat=true,End="Idle",Stop="Stock remaining",
            StopTarget="MelvorBase:OakLog",StopAmount=0,Next=2.ToString("x32")};
        var document=GoalWorkspace.Serialize(new[]{entry},true,settings);
        var parsed=GoalWorkspace.Parse(document).Single();
        var parsedSettings=GoalWorkspace.ReadSettings(document);
        Require(GoalWorkspace.SerializeEntry(parsed)==GoalWorkspace.SerializeEntry(entry),"Exact activities and goal rules round-trip.");
        Require(GoalWorkspace.QueueOnly(document) && parsedSettings.Start==entry.Id && parsedSettings.Repeat &&
            parsedSettings.Stop=="Stock remaining" && parsedSettings.StopAmount==0,"Queue options round-trip with the old strict marker.");
        var copy=GoalWorkspace.CopyQueue(new[]{parsed},parsedSettings).Single();
        Require(copy.Id!=parsed.Id && parsedSettings.Start==copy.Id,"Copied queues remap the starting goal.");
        var shared=GoalWorkspace.DecodeShareCode(GoalWorkspace.ShareCode(new[]{entry},true,settings));
        Require(GoalWorkspace.ReadSettings(shared).Next=="" && GoalWorkspace.Parse(shared).Single().Activity==entry.Activity,
            "Share codes keep portable rules and exclude local named-queue links.");
        Require(GoalWorkspace.DecodeShareCode("MPQ1:invalid!!")==null,"Reject an invalid share code.");
    }

    static void QueuePersistencePreservesOrderAndMode()
    {
        var entries=Enumerable.Range(1,100).Select(id=>Goal(id,"Supply",id)).ToArray();
        string text=GoalWorkspace.Serialize(entries,true).Replace("\n","\r\n");
        var parsed=GoalWorkspace.Parse(text);
        Require(GoalWorkspace.QueueOnly(text),"Strict mode survives a CRLF round trip.");
        Require(parsed.Select(e=>(e.Id,e.Quantity)).SequenceEqual(entries.Select(e=>(e.Id,e.Quantity))),"Save all 100 entries in order.");
        Require(!GoalWorkspace.QueueOnly(GoalWorkspace.Serialize(entries)),"Legacy format stays flexible.");
        Require(GoalWorkspace.QueueOnly(GoalWorkspace.Serialize(Array.Empty<GoalWorkspace.Entry>(),true).TrimEnd()),"Empty strict queues preserve mode.");
    }

    static void UpkeepRespectsFocusPreferenceAndQueueOnly()
    {
        var policy=new GoalQueuePolicy(false,"Mining",true,true);
        var defaults=AutomationOptions.Parse("",0);
        Require(defaults.TendPassiveSkillsDuringFocus,"Existing profiles default to tending during skill focus.");
        Require(policy.UpkeepFocus(defaults.TendPassiveSkillsDuringFocus,null)=="All skills","Focus allows Farming and Ranching upkeep.");
        defaults.TendPassiveSkillsDuringFocus=false;
        var saved=AutomationOptions.Parse(defaults.Serialize(),0);
        Require(!saved.TendPassiveSkillsDuringFocus && policy.UpkeepFocus(saved.TendPassiveSkillsDuringFocus,null)=="Mining","Opting out restores focus-limited upkeep.");
        policy=policy with {QueueOnly=true};
        Require(policy.UpkeepFocus(true,null)==null && policy.UpkeepFocus(true,"Farming")=="Farming","Queue only limits upkeep to its first goal.");
    }

    static void QueuePersistenceRejectsBadRows()
    {
        string valid=GoalWorkspace.Serialize(new[]{Goal(1,"Logs")});
        string invalid=valid.Replace("\t1","\t0");
        Require(GoalWorkspace.Parse(invalid+"\nnope\n"+valid+"\n"+valid).Count==1,"Reject malformed, zero-quantity, and duplicate entries.");
    }

    static void MasteryModeRespectsQueueOnly()
    {
        var mode=AutomationOptions.Parse("Priority=Mastery",0);
        Require(mode.Priority==AutomationOptions.MasteryMode && AutomationOptions.Parse(mode.Serialize(),0).Priority==mode.Priority,
            "Preserve Mastery when writing and reading character options.");
        var flexible=new GoalQueuePolicy(false,"All skills",true,true,MasteryMode:true);
        var exclusive=flexible with {QueueOnly=true};
        var entry=new GoalWorkspace.Entry("test","Guild points","Smithing",10);
        Require(!flexible.Candidates(new[]{entry}).Any(),"Mastery pauses flexible goals even in All skills.");
        Require(exclusive.Candidates(new[]{entry}).Single()==entry,"Queue only takes precedence over Mastery.");
    }

    static void TemplatesUseFreshGoalIds()
    {
        var entries=new[]{Goal(1,"Logs",10),Goal(2,"Ore",5)};
        var copy=GoalWorkspace.CopyTemplate(entries);
        Require(copy.Select(e=>(e.Kind,e.Target,e.Quantity)).SequenceEqual(entries.Select(e=>(e.Kind,e.Target,e.Quantity))),
            "A template keeps goal order and quantities.");
        Require(!copy.Select(e=>e.Id).Intersect(entries.Select(e=>e.Id)).Any() && copy.Select(e=>e.Id).Distinct().Count()==2,
            "Copied goals do not inherit completion records.");
    }

    static void ProfilePathsAreIsolated()
    {
        const string profile="12345678-aaaa-bbbb-cccc-0123456789ab";
        Require(GoalWorkspace.FileFor("goals",profile)=="profile-12345678aaaabbbbcccc0123456789ab-goals","Profile GUID is canonical.");
        Require(GoalWorkspace.FileFor("goals","../somewhere")=="goals","Invalid profile identifiers use the unscoped setting.");
    }

    static void SettingsMigrateLegacyValues()
    {
        var options=AutomationOptions.Parse("Priority=Tool upgrades\nFarming=0\nRanching=1\nCraftBatch=0\nBankBuyAt=6\nBankPrepareAt=2",750);
        Require(options.Priority=="Skill upgrades" && options.GoldFloor==750,"Keep legacy priorities and gold floor.");
        Require(!options.FarmingUpgrades && options.RanchingUpgrades,"Infer passive upgrade settings from old saves.");
        Require(options.CraftBatch==1 && options.BankPrepareAt==6,"Clamp the crafting and bank thresholds.");
    }

    static void SettingsRoundTrip()
    {
        const string settings="Priority=GP per hour\nQueueFirst=0\nResumeAfterQueue=0\nGoldTarget=500\nItemRule.Coal=75\nItemRule.Ore=-2\nItemRule.Loot=-1\nItemRule.Invalid=-3";
        var options=AutomationOptions.Parse(AutomationOptions.Parse(settings,0).Serialize(),0);
        Require(options.Priority=="GP per hour" && !options.QueueFirst && !options.ResumeAfterQueue && options.GoldTarget==500,"Retain queue and goal preferences.");
        Require(options.ReserveFor("coal")==75 && options.BlocksConsumption("ORE") && options.BlocksSale("Loot"),"Retain case-insensitive item rules.");
        Require(!options.BlocksConsumption("Loot") && !options.ItemRules.ContainsKey("Invalid"),"Distinguish sale protection and invalid rules.");
    }

    static void SnapshotsPreserveValues()
    {
        const string header="MELVOR-AUTO/3\nModBuild=1.0.1\nPairId=pair\n";
        var text=PilotSnapshot.Write(header,new Dictionary<string,string> {
            ["State"]="Running",["Purpose"]="A=B\r\nnext",["QueueRows"]="id\u001fReady\u001fmessage",["Warning"]=null
        });
        var status=PilotSnapshot.Read(text.Split('\n'),"MELVOR-AUTO/3","1.0.1","pair",out var fields);
        Require(status==PilotSnapshot.Status.Ready && fields["Purpose"]=="A=B  next","Keep equals signs and keep values on one line.");
        Require(fields["QueueRows"]=="id\u001fReady\u001fmessage" && fields["Warning"]=="","Retain queue separators and blank fields.");
    }

    static void SnapshotsRequireCompatibleBuild()
    {
        PilotSnapshot.Status Read(params string[] lines)=>PilotSnapshot.Read(lines,"protocol","1.0.1","pair",out _);
        Require(Read()==PilotSnapshot.Status.WrongProtocol,"Reject an empty snapshot.");
        Require(Read("other","ModBuild=1.0.1","PairId=pair","State=Running")==PilotSnapshot.Status.WrongProtocol,"Reject a mismatched protocol.");
        Require(Read("protocol","ModBuild=1.0.0","PairId=pair","State=Running")==PilotSnapshot.Status.WrongBuild,"Reject a mismatched build.");
        Require(Read("protocol","ModBuild=1.0.1","PairId=other","State=Running")==PilotSnapshot.Status.WrongBuild,"Reject a mismatched desktop and mod pair.");
        Require(Read("protocol","junk","=invalid","ModBuild=1.0.1","PairId=pair","State= ")==PilotSnapshot.Status.MissingState,"Ignore malformed lines and reject a missing state.");
    }

    static RoutePlanner.Recipe Recipe(string name,double xp,double seconds,long ore)
        => new(name,xp,seconds,new Dictionary<string,long>{{"Ore",ore}});

    static void RouteRankingPrefersReadyUnlocks()
    {
        var unlock=new RoutePlanner.Unlock(5,Recipe("Upgrade",0,0,2));
        var fast=Recipe("Fast",5,1,3);
        var saving=Recipe("Efficient",5,2,2);
        var bank=new Dictionary<string,long>{{"Ore",6}};
        var route=RoutePlanner.Best("Smithing",10,new[]{unlock},new[]{fast,saving},bank);
        Require(route.Train==saving && route.Runs==2 && route.GoalStocked,"Reserve the unlock ingredients when ranking training.");
        Require(bank["Ore"]==6,"Planning must not deduct bank stock.");
    }

    static void RouteRankingIncludesSupplyTime()
    {
        var unlock=new RoutePlanner.Unlock(5,Recipe("Upgrade",0,0,1));
        var fast=Recipe("Fast",5,1,3);
        var saving=Recipe("Efficient",5,2,1);
        var bank=new Dictionary<string,long>{{"Ore",4}};
        var route=RoutePlanner.Best("Smithing",10,new[]{unlock},new[]{fast,saving},bank,r=>r.Missing.Values.Sum()*3);
        Require(route.Train==saving && route.Missing.Count==0,"Include acquisition time when comparing routes.");
        route=RoutePlanner.Best("Smithing",10,new[]{unlock},new[]{fast},bank);
        Require(route.Missing["Ore"]==2 && !route.GoalStocked,"Report training deficits separately from a funded unlock.");
    }

    static void FundingCheckpointsRespectFocus()
    {
        var batch=new FundingBatch("Purchase","Mine",10,25);
        string text=batch.Encode("All skills");
        Require(FundingBatch.Decode("All skills",text)==batch,"Valid checkpoints round trip.");
        Require(FundingBatch.Decode("Mining",text)==null && FundingBatch.Decode("All skills","invalid")==null,"Reject unrelated or malformed checkpoints.");
        Require(FundingBatch.Decode("All skills",(batch with {Target=0}).Encode("All skills"))==null,"Reject completed or unusable targets.");
    }

    static void PlannedTransactionsDeferChanges()
    {
        int count=0;
        using var outer=new PlannedTransaction();
        Require(PlannedTransaction.Propose("outer",()=>{count++;return "done";},false)=="outer","Preview returns a description.");
        using(var nested=new PlannedTransaction())
            PlannedTransaction.Propose("inner",()=>{count+=10;return "inner";},false);
        Require(count==0 && outer.HasAction,"Nested previews cannot change state.");
        Require(outer.Execute()=="done" && count==1,"Execute only the retained transaction.");
    }
}
