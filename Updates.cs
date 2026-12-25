using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Runtime.Serialization.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

public class UpdateSource {
    public string repository, tagPrefix, asset;
    public void Validate() {
        if(!Regex.IsMatch(repository??"", @"\A[A-Za-z0-9_-]+/[A-Za-z0-9_-][A-Za-z0-9_.-]*\z") ||
           !Regex.IsMatch(tagPrefix??"", @"\A[A-Za-z0-9_.-]+\z") ||
           !Regex.IsMatch((asset??"").Replace("{version}","1.0.0"), @"\A[A-Za-z0-9_.-]+\.exe\z"))
            throw new InvalidDataException("Invalid update source");
    }
}
public class ReleaseAsset { public string name,digest; }
public class ReleaseInfo {
    public string tag_name;
    public bool prerelease,draft;
    public ReleaseAsset[] assets;
}
class Updates {
    internal static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;
    internal static readonly UpdateSource MainSource=new UpdateSource {
        repository="niuji/TaskbarHost",tagPrefix="v",asset="TaskbarHost-v{version}-win-x64.exe"
    };
    const int MaxSize=16*1024*1024;
    internal static T Read<T>(byte[] bytes) {
        using(var stream=new MemoryStream(bytes))
            return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
    }
    static byte[] Download(string url,int limit) {
        ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
        var req=(HttpWebRequest)WebRequest.Create(url);
        req.UserAgent="TaskbarHost/"+Current.ToString(3);
        req.Timeout=req.ReadWriteTimeout=15000;
        req.AutomaticDecompression=DecompressionMethods.GZip;
        using(var response=req.GetResponse())
        using(var stream=response.GetResponseStream())
        using(var data=new MemoryStream()) {
            if(response.ResponseUri.Scheme!="https" || response.ContentLength>limit)
                throw new InvalidDataException("Invalid download");
            byte[] buffer=new byte[32768];
            int n;
            while((n=stream.Read(buffer,0,buffer.Length))!=0) {
                if(data.Length+n>limit) throw new InvalidDataException("Download too large");
                data.Write(buffer,0,n);
            }
            return data.ToArray();
        }
    }
    internal static string Digest(byte[] data) {
        using(var hash=SHA256.Create())
            return "sha256:"+BitConverter.ToString(hash.ComputeHash(data)).Replace("-","").ToLowerInvariant();
    }
    internal static Version Select(UpdateSource source,ReleaseInfo[] releases,Version installed,out ReleaseAsset file) {
        source.Validate();
        file=null;
        Version best=installed;
        foreach(var release in releases) {
            if(release.draft || release.prerelease || release.tag_name==null ||
                !release.tag_name.StartsWith(source.tagPrefix,StringComparison.Ordinal)) continue;
            string suffix=release.tag_name.Substring(source.tagPrefix.Length);
            Version version;
            if(!Regex.IsMatch(suffix,@"\A[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(suffix+".0",out version) || version.ToString(3)!=suffix || version<=best) continue;
            var match=(release.assets??new ReleaseAsset[0]).SingleOrDefault(a=>a.name==source.asset.Replace("{version}",suffix));
            if(match==null) continue;
            file=match;
            best=version;
        }
        return best;
    }
    internal static Version FileVersion(string path) {
        var f=FileVersionInfo.GetVersionInfo(path);
        return new Version(f.FileMajorPart,f.FileMinorPart,f.FileBuildPart,f.FilePrivatePart);
    }
    internal static void Stage(string path,Version version,byte[] bytes,string digest) {
        if(bytes.Length>MaxSize || Digest(bytes)!=digest) throw new InvalidDataException("SHA-256 mismatch");
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            output.Write(bytes,0,bytes.Length);
        if(FileVersion(path)!=version) throw new InvalidDataException("Version mismatch");
    }

    internal class Package {
        public string path,hash;
        public Version version;
    }
    internal class Result {
        public Package host;
        public int count,errors;
    }
    static Package Fetch(string target,UpdateSource source,Version installed,Func<string,int,byte[]> download) {
        source.Validate();
        string api="https://api.github.com/repos/"+source.repository+"/releases?per_page=100";
        var releases=Read<ReleaseInfo[]>(download(api,8*1024*1024));
        ReleaseAsset asset;
        Version newer=Select(source,releases,installed,out asset);
        if(asset==null) return null;
        if(!Regex.IsMatch(asset.digest??"", @"\Asha256:[a-f0-9]{64}\z"))
            throw new InvalidDataException("Missing GitHub asset digest");
        string url="https://github.com/"+source.repository+"/releases/download/"+
            source.tagPrefix+newer.ToString(3)+"/"+asset.name;
        byte[] bytes=download(url,MaxSize);
        string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            Stage(temp,newer,bytes,asset.digest);
            return new Package {path=temp,hash=asset.digest,version=newer};
        } catch { File.Delete(temp); throw; }
    }
    internal static bool InstallPlugin(string target,Package package,string original) {
        if(!File.Exists(target) || Digest(File.ReadAllBytes(target))!=original) return false;
        if(Digest(File.ReadAllBytes(package.path))!=package.hash) throw new InvalidDataException("Changed download");
        File.Replace(package.path,target,null);
        return true;
    }
    internal static Result Check(string root,bool plugins,Func<string,int,byte[]> download=null) {
        if(download==null) download=Download;
        var result=new Result();
        if(!plugins) {
            var target=Path.Combine(root,"TaskbarHost.exe");
            result.host=Fetch(target,MainSource,Current,download);
            return result;
        }
        foreach(var target in Directory.GetFiles(Path.Combine(root,"plugins"),"*.exe")) {
            string config=Path.ChangeExtension(target,".update.json");
            if(!File.Exists(config)) continue;
            try {
                if(new FileInfo(target).Length>MaxSize || new FileInfo(config).Length>8192)
                    throw new InvalidDataException("Update input too large");
                string original=Digest(File.ReadAllBytes(target));
                byte[] settings=File.ReadAllBytes(config);
                var source=Read<UpdateSource>(settings);
                var package=Fetch(target,source,FileVersion(target),download);
                if(package==null) continue;
                try {
                    if(!File.Exists(config) || !settings.SequenceEqual(File.ReadAllBytes(config)) ||
                        !InstallPlugin(target,package,original)) continue;
                    Host.Log("updated "+Path.GetFileName(target)+" "+package.version);
                    result.count++;
                } finally { File.Delete(package.path); }
            } catch(Exception e) {
                result.errors++;
                Host.Log("update "+Path.GetFileName(target)+" "+e.Message);
            }
        }
        return result;
    }

    // Run the verified new executable alongside the old one until the latter releases its lock.
    internal static Process Start(string file,string args) {
        return Process.Start(new ProcessStartInfo(file,args) {
            UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(file)
        });
    }
    internal static void Launch(Package package) {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string helper=Path.Combine(root,"TaskbarHost.install.exe");
        var name=AssemblyName.GetAssemblyName(package.path);
        if(name.Name!="TaskbarHost" || name.Version!=package.version || package.version<=Current ||
            Digest(File.ReadAllBytes(package.path))!=package.hash)
            throw new InvalidDataException("Unexpected host package");
        if(File.Exists(helper)) File.Replace(package.path,helper,null);
        else File.Move(package.path,helper);
        string id=Guid.NewGuid().ToString("N");
        using(var ready=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.AutoReset,id)) {
            using(var child=Start(helper,"--install "+Process.GetCurrentProcess().Id+" "+id+" "+package.hash)) {
                if(!ready.WaitOne(5000)) throw new IOException("Installer did not start");
            }
        }
    }
    internal static void Install(string[] args) {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        string target=Path.Combine(root,"TaskbarHost.exe");
        string backup=target+".previous";
        string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
        string self=Assembly.GetExecutingAssembly().Location;
        bool stopped=false,replaced=false;
        try {
            if(args.Length!=4 || Path.GetFileName(self)!="TaskbarHost.install.exe" ||
                Digest(File.ReadAllBytes(self))!=args[3] || FileVersion(target)>=Current) return;
            using(var parent=Process.GetProcessById(int.Parse(args[1])))
            using(var ready=System.Threading.EventWaitHandle.OpenExisting(args[2])) {
                if(!String.Equals(parent.MainModule.FileName,target,StringComparison.OrdinalIgnoreCase)) return;
                File.Copy(self,temp);
                ready.Set();
                if(!parent.WaitForExit(30000)) return;
            }
            stopped=true;
            File.Replace(temp,target,backup);
            replaced=true;
            using(var next=Start(target,"--updated "+Process.GetCurrentProcess().Id)) {
                if(next.WaitForExit(5000) && next.ExitCode!=0) throw new IOException("New host exited during startup");
            }
            Host.Log("installed host "+Current);
        } catch(Exception e) {
            Host.Log("install "+e.Message);
            if(stopped) {
                if(replaced) File.Replace(backup,target,null);
                Start(target,"--rollback");
            }
        } finally { File.Delete(temp); }
    }

    internal static void Cleanup(string[] args) {
        int pid;
        if(args.Length!=2 || args[0]!="--updated" || !int.TryParse(args[1],out pid)) return;
        Task.Run(delegate {
            string helper=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"TaskbarHost.install.exe");
            try {
                using(var proc=Process.GetProcessById(pid)) {
                    if(String.Equals(proc.MainModule.FileName,helper,StringComparison.OrdinalIgnoreCase) &&
                        proc.WaitForExit(30000) && FileVersion(helper)==Current) File.Delete(helper);
                }
            } catch(Exception e) { Host.Log("installer cleanup "+e.Message); }
        });
    }

    internal sealed class Channel {
#if HOST_RELEASE
        const bool DefaultAuto=true;
        const string PreferenceFile="host-update.off";
#else
        const bool DefaultAuto=false;
        const string PreferenceFile="host-update.dev.on";
#endif
        readonly string root,flag;
        readonly bool plugins;
        DateTime due;
        Task<Result> job;
        public bool Enabled { get; private set; }
        public string Status { get; private set; }
        public bool Busy { get { return job!=null || pending!=null; } }
        Package pending;
        public Channel(string directory,bool pluginChannel,bool delay) {
            root=directory;
            plugins=pluginChannel;
            flag=Path.Combine(root,PreferenceFile);
            Enabled=!plugins && (DefaultAuto!=File.Exists(flag));
            Status=plugins?"检查插件更新":"检查更新";
            if(!plugins) due=DateTime.UtcNow.AddSeconds(delay?21600:10);
        }
        public void Toggle() {
            if(plugins || Busy) return;
            if(Enabled==DefaultAuto) File.WriteAllText(flag,Enabled?"off":"on");
            else File.Delete(flag);
            Enabled=!Enabled;
            if(Enabled) due=DateTime.UtcNow;
        }
        public void Run() {
            if(Busy) return;
            Status="检查中…";
            job=Task.Run(()=>Check(root,plugins));
        }
        public Package Poll() {
            if(!plugins && !Busy && Enabled && DateTime.UtcNow>=due) Run();
            if(plugins && !Busy && DateTime.UtcNow>=due) Status="检查插件更新";
            if(pending!=null) return pending;
            if(job==null || !job.IsCompleted) return null;
            var finished=job;
            job=null;
            due=plugins?DateTime.UtcNow.AddSeconds(4):DateTime.UtcNow.AddHours(6);
            try {
                var result=finished.GetAwaiter().GetResult();
                Status=result.errors>0?"检查有误":result.count>0?"已更新 "+result.count:
                    result.host!=null?"收起后重启":"暂无更新";
                Host.Log((plugins?"plugins":"host")+" update: "+Status);
                pending=result.host;
                return pending;
            } catch(Exception e) { Fail(e); return null; }
        }
        public void Fail(Exception e) {
            pending=null;
            Status="更新失败";
            Host.Log("update "+e.Message);
        }
        public void Discard() {
            if(pending!=null) {
                try { File.Delete(pending.path); }
                catch(IOException e) { Host.Log(e.Message); }
                pending=null;
            }
        }
    }
}
