using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class PilotUpdates
{
    internal const string Releases = "https://github.com/rtzlr/Melvor-Pilot/releases";
    const string Latest = "https://api.github.com/repos/rtzlr/Melvor-Pilot/releases/latest";
    const long MaxPackage = 64 * 1024 * 1024;
    const string StagePrefix = ".pilot-update-";
    const string Candidate = "candidate.exe", Helper = "apply.exe", Backup = "previous.exe", Ready = "ready";
    internal static readonly Version Installed = Version.Parse(
        typeof(PilotUpdates).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>().Version);

    internal sealed class Release
    {
        internal readonly Version Build;
        internal readonly Uri Download;
        internal readonly string Digest;
        internal readonly long Size;
        internal Release(Version build, Uri download, string digest, long size)
        {
            Build = build; Download = download; Digest = digest; Size = size;
        }
        internal string Label { get { return Build.ToString(3) + (Build.Revision == 0 ? "" : " (build " + Build.Revision + ")"); } }
    }

    static HttpClient Client()
    {
        var handler = new HttpClientHandler { SslProtocols = System.Security.Authentication.SslProtocols.Tls12 };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Melvor-Pilot/" + Installed.ToString(3));
        return client;
    }

    internal static async Task<Release> Check()
    {
        using (var client = Client())
        {
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return SelectPackage(await client.GetStringAsync(Latest).ConfigureAwait(false), Installed);
        }
    }

    static object Field(IDictionary<string,object> obj, string name)
    {
        object value;
        return obj.TryGetValue(name, out value) ? value : null;
    }

    internal static Release SelectPackage(string json, Version installed)
    {
        var data = new JavaScriptSerializer().DeserializeObject(json) as IDictionary<string,object>;
        if (data == null || !Equals(Field(data,"draft"),false) || !Equals(Field(data,"prerelease"),false))
            throw new InvalidDataException("The release information is incomplete.");
        string tag = Field(data,"tag_name") as string ?? "";
        Version version;
        if (!tag.StartsWith("v",StringComparison.Ordinal) || !Version.TryParse(tag.Substring(1),out version) ||
            version.Build < 0 || version.Revision >= 0 || tag != "v" + version.ToString(3))
            throw new InvalidDataException("The release version could not be read.");
        var assets = Field(data,"assets") as object[];
        if (assets == null) throw new InvalidDataException("The release asset list is missing.");
        var latest = new Version(version.Major,version.Minor,version.Build,0);
        Release best = null;
        string prefix = "MelvorPilot-" + version.ToString(3);
        foreach (var item in assets)
        {
            var asset = item as IDictionary<string,object>;
            if (asset == null || !Equals(Field(asset,"state"),"uploaded")) continue;
            string name = Field(asset,"name") as string ?? "";
            int revision = 0;
            string updaterPrefix = prefix + "-Updater.";
            if (name != prefix + ".zip")
            {
                if (name.Length <= updaterPrefix.Length + 4 || !name.StartsWith(updaterPrefix,StringComparison.Ordinal) || !name.EndsWith(".zip",StringComparison.Ordinal) ||
                    !int.TryParse(name.Substring(updaterPrefix.Length,name.Length-updaterPrefix.Length-4),
                        NumberStyles.None,CultureInfo.InvariantCulture,out revision) ||
                    revision < 1 || revision > 65535 || name != updaterPrefix + revision + ".zip") continue;
            }
            var build = new Version(version.Major,version.Minor,version.Build,revision);
            if (build > latest) latest = build;
            if (build <= installed || (best != null && build <= best.Build)) continue;
            string digest = Field(asset,"digest") as string ?? "";
            string download = Releases + "/download/" + tag + "/" + name;
            long size;
            if (!string.Equals(Field(asset,"browser_download_url") as string,download,StringComparison.Ordinal) ||
                !digest.StartsWith("sha256:",StringComparison.Ordinal) || !IsHash(digest.Substring(7)) ||
                !long.TryParse(Convert.ToString(Field(asset,"size"),CultureInfo.InvariantCulture),out size) ||
                size <= 0 || size > MaxPackage) continue;
            best = new Release(build,new Uri(download),digest.Substring(7),size);
        }
        if (latest > installed && (best == null || best.Build != latest))
            throw new InvalidDataException("The latest Windows package does not have valid verification information.");
        return best;
    }

    static bool IsHash(string value)
    {
        if (value.Length != 64) return false;
        foreach (char c in value) if (!Uri.IsHexDigit(c)) return false;
        return true;
    }

    static string Hash(string path)
    {
        using (var file = File.OpenRead(path))
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
    }

    internal static async Task<string> Stage(Release release)
    {
        string target = Application.ExecutablePath;
        string stage = Path.Combine(Path.GetDirectoryName(target),StagePrefix+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            string package = Path.Combine(stage,"update.zip");
            using (var client = Client())
            using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
            using (var response = await client.GetAsync(release.Download,HttpCompletionOption.ResponseHeadersRead,deadline.Token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                Uri final = response.RequestMessage.RequestUri;
                if (final.Scheme != Uri.UriSchemeHttps ||
                    (final.Host != "github.com" && !final.Host.EndsWith(".githubusercontent.com",StringComparison.Ordinal)))
                    throw new InvalidDataException("The download left GitHub's HTTPS servers.");
                using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var output = File.Create(package))
                {
                    byte[] buffer = new byte[81920];
                    int count;
                    long total = 0;
                    while ((count = await input.ReadAsync(buffer,0,buffer.Length,deadline.Token).ConfigureAwait(false)) != 0)
                    {
                        total += count;
                        if (total > release.Size) throw new InvalidDataException("The ZIP exceeded its published size.");
                        await output.WriteAsync(buffer,0,count,deadline.Token).ConfigureAwait(false);
                    }
                    if (total != release.Size) throw new InvalidDataException("The ZIP download was incomplete.");
                }
            }
            ExtractVerified(package,Path.Combine(stage,Candidate),release);
            File.Delete(package);
            File.Copy(target,Path.Combine(stage,Helper));
            return stage;
        }
        catch { Clean(stage); throw; }
    }

    internal static void ExtractVerified(string package, string output, Release release)
    {
        if (new FileInfo(package).Length != release.Size ||
            !string.Equals(Hash(package),release.Digest,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded ZIP did not match GitHub's SHA-256 digest.");
        using (var zip = ZipFile.OpenRead(package))
        {
            ZipArchiveEntry exe = zip.GetEntry("Melvor Pilot.exe");
            if (exe == null || exe.Length < 1 || exe.Length > MaxPackage)
                throw new InvalidDataException("The package does not contain a valid Melvor Pilot executable.");
            exe.ExtractToFile(output);
        }
        if (FileVersion(output) != release.Build)
            throw new InvalidDataException("The executable version does not match the release.");
    }

    static Version FileVersion(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        return new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart,info.FilePrivatePart);
    }

    static string Quote(string value) { return "\"" + value + "\""; }

    static Process Start(string path, string args)
    {
        return Process.Start(new ProcessStartInfo(path,args) {
            UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path)
        });
    }

    internal static bool GameOpen()
    {
        var games = Process.GetProcessesByName("Melvor2");
        try { return games.Length != 0; }
        finally { foreach (var game in games) game.Dispose(); }
    }

    internal static void LaunchInstaller(string stage, Release release)
    {
        if (GameOpen()) throw new InvalidOperationException("Close Melvor before installing the update.");
        string exe = Path.Combine(stage,Candidate);
        using (var self = Process.GetCurrentProcess())
        using (Start(Path.Combine(stage,Helper),"--apply-pilot-update "+self.Id+" "+
            Quote(Path.GetFileName(Application.ExecutablePath))+" "+release.Build+" "+Hash(exe))) { }
    }

    static bool IsStage(string path)
    {
        string name = Path.GetFileName(path);
        Guid id;
        return name != null && name.StartsWith(StagePrefix,StringComparison.Ordinal) &&
            Guid.TryParseExact(name.Substring(StagePrefix.Length),"N",out id);
    }

    internal static int Apply(string[] args,Action<string> report=null)
    {
        if (report==null) report=message=>MessageBox.Show(message,"Melvor Pilot update");
        string stage = Path.GetDirectoryName(Application.ExecutablePath);
        int pid;
        Version build;
        if (args.Length != 5 || Path.GetFileName(Application.ExecutablePath) != Helper || !IsStage(stage) ||
            !int.TryParse(args[1],out pid) || pid < 1 || args[2] != Path.GetFileName(args[2]) ||
            args[2].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !args[2].EndsWith(".exe",StringComparison.OrdinalIgnoreCase) ||
            !Version.TryParse(args[3],out build) || build <= Installed || !IsHash(args[4])) return 1;
        string target = Path.Combine(Path.GetDirectoryName(stage),args[2]);
        string candidate = Path.Combine(stage,Candidate), backup = Path.Combine(stage,Backup);
        bool replaced = false, previousExited = false;
        Process updated = null;
        FileStream installLock = null;
        try
        {
            Process previous = null;
            try { previous = Process.GetProcessById(pid); } catch (ArgumentException) { }
            using (previous)
            {
                if (previous != null && !previous.WaitForExit(20000))
                    throw new IOException("The running Pilot window did not close.");
            }
            previousExited = true;
            installLock = new FileStream(target+".update.lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,
                1,FileOptions.DeleteOnClose);
            if (GameOpen()) throw new InvalidOperationException("Melvor reopened before the update could be installed.");
            if (FileVersion(target) != Installed || FileVersion(candidate) != build ||
                !Hash(candidate).Equals(args[4],StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The staged update or current executable changed.");
            File.Replace(candidate,target,backup);
            replaced = true;
            updated = Start(target,"--pilot-update-ready "+Quote(Path.GetFileName(stage)));
            var timeout = Stopwatch.StartNew();
            while (timeout.Elapsed < TimeSpan.FromSeconds(20) && !updated.HasExited)
            {
                if (File.Exists(Path.Combine(stage,Ready))) return 0;
                Thread.Sleep(100);
            }
            throw new IOException("The updated Pilot did not report a successful startup.");
        }
        catch (Exception error)
        {
            try
            {
                if (replaced)
                {
                    if (updated != null && !updated.HasExited) { updated.Kill(); updated.WaitForExit(); }
                    File.Replace(backup,target,null);
                }
                if (previousExited) using (Start(target,"--pilot-update-rollback")) { }
                report(error.Message+"\nThe previous build is still available.");
            }
            catch (Exception recovery)
            {
                report(error.Message+"\nRecovery could not finish: "+recovery.Message+
                    "\nCheck the previous executable at "+backup);
                return 1;
            }
            Clean(stage);
            return 1;
        }
        finally
        {
            if (updated != null) updated.Dispose();
            if (installLock != null) installLock.Dispose();
        }
    }

    internal static async void SignalReady(string stageName)
    {
        if (stageName != Path.GetFileName(stageName) || !IsStage(stageName)) return;
        string stage = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath),stageName);
        try
        {
            File.WriteAllText(Path.Combine(stage,Ready),"ready");
            for (int attempt=0;attempt<10 && Directory.Exists(stage);attempt++)
            {
                await Task.Delay(3000);
                // The helper can still need its backup until it has seen the startup marker.
                if (CanRemoveHelper(stage)) Clean(stage);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static bool CanRemoveHelper(string stage)
    {
        try { File.Delete(Path.Combine(stage,Helper)); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static void Clean(string stage)
    {
        if (!IsStage(stage)) return;
        foreach (string name in new[]{Candidate,Helper,Backup,Ready,"update.zip"})
            try { File.Delete(Path.Combine(stage,name)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        try { Directory.Delete(stage); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
