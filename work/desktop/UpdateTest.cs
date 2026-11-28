using System;
using System.CodeDom.Compiler;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.CSharp;

internal static class UpdateTest
{
    static void Verify(bool passed,string message)
    {
        if(!passed) throw new Exception(message);
    }

    static string Asset(string version,string name,string digest,string host="github.com")
    {
        return "{\"state\":\"uploaded\",\"name\":\""+name+"\",\"size\":1234,\"digest\":\""+digest+
            "\",\"browser_download_url\":\"https://"+host+"/rtzlr/Melvor-Pilot/releases/download/v"+version+"/"+name+"\"}";
    }

    static string ReleaseJson(string version,params string[] assets)
    {
        return "{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v"+version+"\",\"assets\":["+string.Join(",",assets)+"]}";
    }

    static void Reject(Action attempt,string message)
    {
        try { attempt(); }
        catch(InvalidDataException) { return; }
        throw new Exception(message);
    }

    static string Hash(string file)
    {
        using(var bytes=File.OpenRead(file))
        using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","");
    }

    static void BuildFixture(string path,Version version,bool acknowledge)
    {
        string body=@"
using System;
using System.IO;
[assembly: System.Reflection.AssemblyFileVersion(""BUILD"")]
class Fixture {
    static void Main(string[] args) {
        string dir=AppDomain.CurrentDomain.BaseDirectory;
        if(args[0]==""--wait"") { System.Threading.Thread.Sleep(1500); return; }
        if(args[0]==""--pilot-update-rollback"") File.WriteAllText(Path.Combine(dir,""restored""),""ok"");
        if(args[0]==""--pilot-update-ready"" && ACKNOWLEDGE) {
            File.WriteAllText(Path.Combine(dir,args[1],""ready""),""ok"");
            System.Threading.Thread.Sleep(1200);
        }
    }
}";
        using(var provider=new CSharpCodeProvider())
        {
            var result=provider.CompileAssemblyFromSource(new CompilerParameters {
                GenerateExecutable=true,OutputAssembly=path,CompilerOptions="/target:winexe"
            },body.Replace("BUILD",version.ToString()).Replace("ACKNOWLEDGE",acknowledge?"true":"false"));
            Verify(!result.Errors.HasErrors,"Could not build an isolated installer fixture.");
        }
    }

    static void TestReplacement(bool acknowledge)
    {
        string root=Path.Combine(Path.GetTempPath(),"mp-"+Guid.NewGuid().ToString("N"));
        string stage=Path.Combine(root,".pilot-update-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        string app=Path.Combine(root,"Pilot.exe"),candidate=Path.Combine(stage,"candidate.exe");
        string helper=Path.Combine(stage,"apply.exe"), marker=Path.Combine(root,"restored");
        Version previous=PilotUpdates.Installed;
        var next=new Version(previous.Major,previous.Minor,previous.Build,previous.Revision+1);
        try
        {
            BuildFixture(app,previous,false);
            BuildFixture(candidate,next,acknowledge);
            File.Copy(Application.ExecutablePath,helper);
            string before=Hash(app), after=Hash(candidate);
            using(var old=Process.Start(new ProcessStartInfo(app,"--wait"){UseShellExecute=false}))
            using(var apply=Process.Start(new ProcessStartInfo(helper,
                "--apply-pilot-update "+old.Id+" Pilot.exe "+next+" "+after) {UseShellExecute=false,CreateNoWindow=true}))
            {
                Verify(apply.WaitForExit(25000),"Installer helper did not exit.");
                Verify(old.HasExited,"Installer must wait for the previous process.");
                Verify(apply.ExitCode==(acknowledge?0:1),"Installer unexpectedly failed or skipped recovery.");
            }
            Verify(Hash(app)==(acknowledge?after:before),"Installed executable did not match the expected build.");
            if(!acknowledge)
            {
                var timeout=Stopwatch.StartNew();
                while(!File.Exists(marker) && timeout.ElapsedMilliseconds<3000) System.Threading.Thread.Sleep(50);
                Verify(File.Exists(marker),"Rollback did not relaunch the previous executable.");
            }
            else System.Threading.Thread.Sleep(1300);
        }
        finally
        {
            PilotUpdates.Clean(stage);
            File.Delete(app);
            File.Delete(marker);
            Directory.Delete(root);
        }
    }

    internal static void Run(string exe)
    {
        string digest="sha256:"+new string('a',64);
        var previous=new Version(1,0,0,0);
        string normal=Asset("1.0.0","MelvorPilot-1.0.0.zip",digest);
        string update=Asset("1.0.0","MelvorPilot-1.0.0-Updater.1.zip",digest);
        string source=Asset("1.0.0","MelvorPilot-1.0.0-Updater.99-Source.zip",digest);
        string malformed=Asset("1.0.0","MelvorPilot-1.0.0-Updater.zip",digest);
        var selection=PilotUpdates.SelectPackage(ReleaseJson("1.0.0",normal,source,malformed,update),previous);
        Verify(selection.Build==new Version(1,0,0,1),"Same-version builds use their update revision.");
        Verify(PilotUpdates.SelectPackage(ReleaseJson("1.0.0",normal,update),selection.Build)==null,"Do not reinstall.");
        Verify(PilotUpdates.SelectPackage(ReleaseJson("1.1.0",Asset("1.1.0","MelvorPilot-1.1.0.zip",digest)),selection.Build)
            .Build==new Version(1,1,0,0),"Recognize a higher stable version.");
        Reject(()=>PilotUpdates.SelectPackage(ReleaseJson("1.0.0",Asset("1.0.0","MelvorPilot-1.0.0-Updater.1.zip",digest,"example.org")),previous),
            "An external ZIP was accepted.");
        Reject(()=>PilotUpdates.SelectPackage(ReleaseJson("1.0.0",Asset("1.0.0","MelvorPilot-1.0.0-Updater.1.zip","")),previous),
            "A missing digest was accepted.");
        string zipPath=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
        string extracted=Path.ChangeExtension(zipPath,".exe");
        try
        {
            using(var zip=ZipFile.Open(zipPath,ZipArchiveMode.Create))
                zip.CreateEntryFromFile(exe,"Melvor Pilot.exe");
            digest=Hash(zipPath);
            var size=new FileInfo(zipPath).Length;
            Reject(()=>PilotUpdates.ExtractVerified(zipPath,extracted,new PilotUpdates.Release(selection.Build,selection.Download,new string('0',64),size)),
                "A corrupted ZIP was accepted.");
            PilotUpdates.ExtractVerified(zipPath,extracted,new PilotUpdates.Release(PilotUpdates.Installed,selection.Download,digest,size));
            Verify(new FileInfo(extracted).Length==new FileInfo(exe).Length,"Verified Windows executable was extracted.");
        }
        finally { File.Delete(extracted);File.Delete(zipPath); }
        Console.WriteLine("PASS stable release selection, build revisions, trusted asset URL, SHA-256, and executable version.");
        if(PilotUpdates.GameOpen()) Console.WriteLine("SKIP isolated installer process tests while Melvor is open.");
        else
        {
            TestReplacement(true);
            TestReplacement(false);
            Console.WriteLine("PASS atomic replacement, restart, and automatic rollback after failed startup.");
        }
    }
}
