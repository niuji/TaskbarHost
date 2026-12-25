using System;
using System.IO;
using System.Text;
using System.Linq;

static class UpdateTests {
    static void Require(bool ok,string why) {
        if(!ok) throw new Exception(why);
    }
    static byte[] Feed(string tag,string asset,string digest) {
        return Encoding.UTF8.GetBytes("[{\"tag_name\":\""+tag+"\",\"assets\":[{\"name\":\""+asset+
            "\",\"digest\":\""+digest+"\"}]}]");
    }
    public static void Run() {
        var stable=new ReleaseInfo { tag_name="v2.10.0",assets=new[]{new ReleaseAsset {name="TaskbarHost-v2.10.0-win-x64.exe"}} };
        var preview=new ReleaseInfo { tag_name="v3.0.0", prerelease=true,assets=new[]{new ReleaseAsset {name="TaskbarHost-v3.0.0-win-x64.exe"}} };
        ReleaseAsset file;
        var newer=Updates.Select(Updates.MainSource,new[]{stable,preview},new Version(2,9,0,0),out file);
        Require(newer==new Version(2,10,0,0) && file==stable.assets[0],"Stable version comparison");
        Updates.Select(Updates.MainSource,new[]{stable},newer,out file);
        Require(file==null,"Same version");
        string dir=Path.Combine(Path.GetTempPath(),"TaskbarHostTests-"+Guid.NewGuid());
        string plugins=Directory.CreateDirectory(Path.Combine(dir,"plugins")).FullName;
        try {
            var host=new Updates.Channel(dir,false,false);
#if HOST_RELEASE
            Require(host.Enabled,"Release builds default to automatic checks");
#else
            Require(!host.Enabled,"Development builds default to manual checks");
#endif
            bool initial=host.Enabled;
            host.Toggle();
            var reopened=new Updates.Channel(dir,false,false);
            Require(reopened.Enabled!=initial,"Host preference");
            reopened.Toggle();
            Require(new Updates.Channel(dir,false,false).Enabled==initial,"Host preference reset");
            var manual=new Updates.Channel(dir,true,false);
            manual.Toggle();
            manual.Poll();
            Require(!manual.Enabled && !manual.Busy,"Plugins require a manual check");
            manual.Run();
            Require(manual.Busy,"Manual check started");
            while(manual.Busy) { manual.Poll(); System.Threading.Thread.Sleep(10); }
            Require(manual.Status=="暂无更新","Manual check finished");
            var source=Path.GetFullPath(@"bin\plugins\Mouse.exe");
            byte[] bytes=File.ReadAllBytes(source);
            string version=Updates.FileVersion(source).ToString(3);
            string digest=Updates.Digest(bytes);
            var feed=Feed("demo-v"+version,"sample.exe",digest);
            string target=Path.Combine(plugins,"Example.exe");
            string config=Path.ChangeExtension(target,".update.json");
            File.WriteAllText(config,"{\"repository\":\"example/project\",\"tagPrefix\":\"demo-v\",\"asset\":\"sample.exe\"}");
            File.WriteAllText(target,"prior version");
            File.WriteAllText(Path.Combine(plugins,"Other.exe"),"untouched");
            Func<string,int,byte[]> download=(url,limit)=>{
                if(url.StartsWith("https://api.github.com/repos/example/project/")) return feed;
                Require(url=="https://github.com/example/project/releases/download/demo-v"+version+"/sample.exe","Plugin URL");
                return bytes;
            };
            var result=Updates.Check(dir,false,(url,limit)=>Encoding.UTF8.GetBytes("[]"));
            Require(result.host==null && File.ReadAllText(target)=="prior version","Host does not update plugins");
            result=Updates.Check(dir,true,(url,limit)=>url.Contains("api.github.com")?feed:new byte[]{0});
            Require(result.errors==1 && File.ReadAllText(target)=="prior version","Reject corrupted download");
            result=Updates.Check(dir,true,download);
            Require(result.count==1 && File.ReadAllBytes(target).SequenceEqual(bytes),"Independent plugin update");
            Require(File.ReadAllText(Path.Combine(plugins,"Other.exe"))=="untouched","Unmanaged plugin untouched");
            Require(Updates.Check(dir,true,download).count==0,"No repeated replacement");
        } finally { Directory.Delete(dir,true); }
        Console.WriteLine("Update tests passed.");
    }
}
