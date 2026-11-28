using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Reflection;

internal static class GamePaths {
    internal const string Title="Melvor Idle 2";
    internal static readonly string LiveFile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MelvorSkillAdvisor","live.txt");
    internal static IEnumerable<string> Installs() {
        var roots=new List<string>();
        string registered=null;
        try { registered=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string; } catch(System.Security.SecurityException) {} catch(UnauthorizedAccessException) {}
        if (registered!=null) roots.Add(registered);
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"Steam"));
        foreach (DriveInfo drive in DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed)) {
            roots.Add(Path.Combine(drive.Name,"Steam"));
            roots.Add(Path.Combine(drive.Name,"SteamLibrary"));
        }
        foreach (string root in roots.ToArray()) {
            string vdf=Path.Combine(root,"steamapps","libraryfolders.vdf");
            try {
                if (File.Exists(vdf)) foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(vdf),"\"path\"\\s+\"([^\"]+)\""))
                    roots.Add(match.Groups[1].Value.Replace(@"\\",@"\"));
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase).Select(s=>Path.Combine(s,"steamapps","common",Title)).Where(s=>File.Exists(Path.Combine(s,"Melvor2.exe")));
    }
    internal static string[] Saves() {
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Games By Malcs",Title,"steam");
        if (!Directory.Exists(root)) return new string[0];
        return Directory.GetDirectories(root).Select(d=>Path.Combine(d,"saves")).Where(Directory.Exists)
            .SelectMany(d=>Directory.GetFiles(d,"save_*.sav")).OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
    }
}
internal static class Brotli {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr LoadLibraryEx(string file,IntPtr reserved,uint flags);
    [DllImport("kernel32.dll", SetLastError=true)] static extern IntPtr GetProcAddress(IntPtr library,string proc);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr Create(IntPtr alloc,IntPtr free,IntPtr opaque);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int Decode(IntPtr state,ref UIntPtr input,ref IntPtr nextIn,ref UIntPtr output,ref IntPtr nextOut,IntPtr total);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate void Destroy(IntPtr state);
    static Create create; static Decode decode; static Destroy destroy;
    static T Export<T>(IntPtr lib,string name) where T:class {
        IntPtr address=GetProcAddress(lib,name);
        if(address==IntPtr.Zero) throw new InvalidDataException("The game's Brotli decoder is incompatible.");
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address,typeof(T));
    }
    internal static void Init(string game) {
        if(decode!=null) return;
        string file=Path.Combine(game,"data_GamesByMalcs.Melvor2_windows_x86_64","System.IO.Compression.Native.dll");
        IntPtr dll=LoadLibraryEx(file,IntPtr.Zero,0x1100);
        if(dll==IntPtr.Zero) throw new IOException("Couldn't load the decoder in the game folder (Windows "+Marshal.GetLastWin32Error()+").");
        create=Export<Create>(dll,"BrotliDecoderCreateInstance"); destroy=Export<Destroy>(dll,"BrotliDecoderDestroyInstance");
        decode=Export<Decode>(dll,"BrotliDecoderDecompressStream");
    }
    internal static byte[] Expand(byte[] compressed) {
        var buffer=new byte[65536]; var input=GCHandle.Alloc(compressed,GCHandleType.Pinned); var output=GCHandle.Alloc(buffer,GCHandleType.Pinned);
        IntPtr state=IntPtr.Zero;
        try {
            state=create(IntPtr.Zero,IntPtr.Zero,IntPtr.Zero); if(state==IntPtr.Zero) throw new OutOfMemoryException();
            UIntPtr remaining=(UIntPtr)(uint)compressed.Length; IntPtr src=input.AddrOfPinnedObject();
            using(var result=new MemoryStream()) {
                for(;;) {
                    UIntPtr space=(UIntPtr)(uint)buffer.Length; IntPtr dst=output.AddrOfPinnedObject();
                    int status=decode(state,ref remaining,ref src,ref space,ref dst,IntPtr.Zero);
                    result.Write(buffer,0,buffer.Length-(int)space.ToUInt64());
                    if(result.Length>64L*1024*1024 || status==0) throw new InvalidDataException("Invalid or oversized save.");
                    // Some game saves terminate after a Brotli flush. The section reader validates the decoded boundaries.
                    if(space==UIntPtr.Zero) continue;
                    if(status==1 || (status==2 && remaining==UIntPtr.Zero)) return result.ToArray();
                    if(status!=3) throw new InvalidDataException("Incomplete compressed save.");
                }
            }
        } finally { if(state!=IntPtr.Zero) destroy(state); input.Free(); output.Free(); }
    }
}
internal sealed class Snapshot {
    internal string Character,Active;
    internal int TotalLevel; internal long Gold;
    internal Dictionary<string,double> XP=new Dictionary<string,double>();
    internal Dictionary<string,long> Items=new Dictionary<string,long>();
    internal Dictionary<string,double> GateCounts=new Dictionary<string,double>();
    internal HashSet<string> Locked=new HashSet<string>();
    static int Count(BinaryReader r,int max) {
        int value=r.ReadInt32(); if(value<0 || value>max) throw new InvalidDataException("Unsupported save collection size."); return value;
    }
    static string Key(BinaryReader r) { string s=r.ReadString(); return s.StartsWith("MelvorBase:",StringComparison.Ordinal)?s.Substring(11):s; }
    internal static Snapshot Load(string file,string game) {
        Brotli.Init(game);
        byte[] data;
        using(var f=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            if(f.Length>32L*1024*1024) throw new InvalidDataException("Save is too large.");
            using(var rd=new BinaryReader(f)) data=Brotli.Expand(rd.ReadBytes((int)f.Length));
        }
        var save=new Snapshot();
        using(var r=new BinaryReader(new MemoryStream(data))) {
            if(r.ReadInt32()!=32) throw new InvalidDataException("Unsupported save format. Expected the v0.11.7-alpha layout (32).");
            r.ReadBytes(16); save.Character=r.ReadString(); r.ReadString(); r.ReadInt64();
            string active=r.ReadString();r.ReadString();string action=r.ReadString();r.ReadString();
            save.Active=String.Join(" / ",new[]{active,action}.Where(s=>s.Length>0));
            save.TotalLevel=r.ReadInt32();save.Gold=r.ReadInt64();r.ReadInt64();r.ReadBoolean();
            int count=Count(r,4096);
            for(int i=0;i<count;i++) {
                string id=Key(r);
                long end=End(r,r.BaseStream.Length);
                // Only these entities need parsing. Other entities can use custom payloads.
                if(id=="Bank" || id=="Combat" || Skills.Contains(id)) {
                    int parts=Count(r,4096);
                    for(int j=0;j<parts;j++) {
                        string part=r.ReadString(); long partEnd=End(r,end);
                        if(part=="Experience") {
                            if(partEnd-r.BaseStream.Position!=8) throw new InvalidDataException("Unsupported experience layout.");
                            double xp=r.ReadDouble();
                            if(double.IsNaN(xp)||double.IsInfinity(xp)||xp<0) throw new InvalidDataException("Invalid XP.");
                            save.XP[id]=xp;
                        }
                        if(part=="Statistics" && (id=="Woodcutting" || id=="Hunting" || id=="Combat" || id=="Bank" || id=="Crafting" || id=="Fishing" || id=="Farming")) save.ReadGates(r,partEnd);
                        if(id=="Bank" && part=="Inventory") save.ReadBank(r);
                        if(r.BaseStream.Position>partEnd) throw new InvalidDataException("Invalid component bounds.");
                        r.BaseStream.Position=partEnd;
                    }
                }
                r.BaseStream.Position=end;
            }
        }
        if(save.XP.Count==0) throw new InvalidDataException("No character skills were found.");
        return save;
    }
    static long End(BinaryReader r,long boundary) {
        int length=r.ReadInt32(); long end=r.BaseStream.Position+length;
        if(length<0||end>boundary) throw new InvalidDataException("Incomplete save section at "+r.BaseStream.Position+" size "+length+" of "+boundary);
        return end;
    }
    static readonly HashSet<string> Skills=new HashSet<string>("Woodcutting Mining Fishing Firemaking Smithing Cooking Crafting Runecrafting Fletching Farming Ranching Hunting Beastcrafting Attack Strength Defence Ranged Magic Hitpoints Prayer Agility Herblore Thieving Slayer Astrology".Split(' '));
    void ReadGates(BinaryReader reader,long end) {
        while(reader.BaseStream.Position < end) {
            int count=Count(reader,4096);
            for(int i=0;i<count;i++) {
                string stat=Key(reader);
                long statEnd=End(reader,end);
                if(stat=="WoodcuttingItemGained" || stat=="CombatEnemyKilled" || stat=="HuntingAnimalTrapped" || stat=="FishingItemGained" || stat=="BankItemFound" || stat=="BankCurrencyFromSale" || stat=="FarmingRecipeHarvested" || stat=="CraftingItemGained"){
                    int entries=Count(reader,100000);
                    for(int j=0;j<entries;j++){
                        double value=reader.ReadDouble(); string item=Key(reader);
                        GateCounts[stat+"/"+item]=value;
                    }
                    if(reader.BaseStream.Position!=statEnd) throw new InvalidDataException("Unknown skill requirement layout.");
                }
                reader.BaseStream.Position=statEnd;
            }
        }
    }
    internal bool HasLevel(string skill,int level) {
        double xp;
        return XP.TryGetValue(skill,out xp) && Planner.Level(xp)>=level;
    }
    internal bool HasCount(string name,int threshold) {
        double count;
        return GateCounts.TryGetValue(name,out count) && count>=threshold;
    }
    internal string MissingUnlock(string skill) {
        switch(skill){
            case "Mining":
            case "Fishing": return HasLevel("Woodcutting",2)?null:"Reach Woodcutting level 2.";
            case "Cooking": return HasCount("FishingItemGained/RawShrimp",20)?null:"Catch 20 Raw Shrimp.";
            case "Agility": return HasLevel("Cooking",15)?null:"Reach Cooking level 15.";
            case "Thieving": return HasLevel("Cooking",10)?null:"Reach Cooking level 10.";
            case "Farming":
                if(!HasCount("WoodcuttingItemGained/BirdNest",1)) return "Find a Bird Nest while Woodcutting.";
                return HasCount("BankItemFound/PotatoSeed",3)?null:"Find 3 Potato Seeds.";
            case "Ranching":
                if(!HasCount("WoodcuttingItemGained/NormalLog",200)) return "Gain 200 Normal Logs from Woodcutting.";
                return HasCount("BankCurrencyFromSale/GoldPieces",20000)?null:"Earn 20,000 GP from bank sales.";
            case "Hunting":
                if(!HasLevel("Crafting",3)) return "Reach Crafting level 3.";
                return HasCount("CraftingItemGained/BasicSnare",5)?null:"Craft 5 Basic Snares.";
            case "Herblore":
                if(!HasLevel("Woodcutting",5) || !HasLevel("Farming",5) || !HasLevel("Crafting",10)) return "Requires Woodcutting 5, Farming 5 and Crafting 10.";
                return HasCount("FarmingRecipeHarvested/PenrilHerb",1)?null:"Harvest a Penril Herb.";
            case "Astrology": return HasLevel("Woodcutting",8) || HasLevel("Farming",5)?null:"Reach Woodcutting 8 or Farming 5.";
            case "Crafting": return HasLevel("Woodcutting",5)?null:"Reach Woodcutting level 5.";
            case "Smithing": return HasLevel("Mining",2)?null:"Reach Mining level 2.";
            case "Firemaking": return HasCount("WoodcuttingItemGained/NormalLog",50)?null:"Gain 50 Normal Logs from Woodcutting.";
            case "Fletching": return HasCount("CombatEnemyKilled/Golbin",1)?null:"Defeat one Golbin.";
            case "Beastcrafting":
                if(!HasLevel("Hunting",15)) return "Reach Hunting level 15 and trap one Bushland Rabbit.";
                return HasCount("HuntingAnimalTrapped/BushlandRabbit",1)?null:"Trap one Bushland Rabbit.";
            case "Runecrafting":
                var incomplete=new List<string>();
                if(!HasLevel("Mining",8)) incomplete.Add("Mining level 8");
                if(!HasLevel("Crafting",5)) incomplete.Add("Crafting level 5");
                if(!HasCount("CombatEnemyKilled/MindGolbin",5)) incomplete.Add("5 Mind Golbin kills");
                return incomplete.Count==0?null:String.Join(", ",incomplete)+".";
            default: return null;
        }
    }
    void ReadBank(BinaryReader r) {
        r.ReadInt32(); int tabs=Count(r,10000);
        for(int t=0;t<tabs;t++) {
            r.ReadInt32();r.ReadInt32();r.ReadInt32();r.ReadBoolean();r.ReadBoolean();
            int stacks=Count(r,300000);
            for(int i=0;i<stacks;i++) {
                int quantity=r.ReadInt32(); bool placeholder=r.ReadBoolean(),locked=r.ReadBoolean();string item=Key(r);
                if(quantity<0) throw new InvalidDataException("Invalid bank quantity.");
                if(locked) Locked.Add(item);
                if(placeholder || quantity==0)continue;
                long old;Items.TryGetValue(item,out old);Items[item]=old+quantity;
            }
            r.ReadString(); int tags=Count(r,4096);
            for(int i=0;i<tags;i++){r.ReadBoolean();r.ReadBoolean();r.ReadString();}
            if(r.ReadBoolean()) r.ReadString();
        }
        int locks=Count(r,300000);for(int i=0;i<locks;i++) Locked.Add(Key(r));
    }
}


