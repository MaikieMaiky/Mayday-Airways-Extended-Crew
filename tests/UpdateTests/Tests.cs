using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;
using ExtendedCrew.Update;

class Tests
{
    static void Expect(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
    }
    static void Reject<T>(Action test, string name) where T : Exception
    {
        try { test(); } catch (T) { Console.WriteLine("PASS rejected " + name); return; }
        throw new Exception("not rejected: " + name);
    }

    static void Main(string[] args)
    {
        var current = Feed.Current;
        Expect(Feed.RetryTime(1000, 25, 1200) == 1025, "Retry-After takes precedence");
        Expect(Feed.RetryTime(1000, null, 1100) == 1100, "reset time from GitHub");
        Expect(Feed.RetryTime(1000, null, 0) == 1600, "missing retry header fallback");
        Expect(Feed.RetryTime(1000, null, long.MaxValue) == 87400, "bounded cooldown");
        var next = new Version(current.Major,current.Minor,current.Build + 1).ToString();
        var stable = new Release { tag_name = "v" + next };
        var preview = new Release { tag_name = "v" + (current.Major+1) + ".0.0", prerelease = true };
        var releases = new[] { new Release {tag_name = "v0.0.1"}, stable, preview,
            new Release {tag_name = "v99.1.1",draft=true}, new Release {tag_name="v99.0/../other"},
            new Release {tag_name = "v" + current} };
        var json = new JavaScriptSerializer();
        var retired = new Release { tag_name="v3.0.0", prerelease=true };
        Expect(!Feed.Candidates(Encoding.UTF8.GetBytes(json.Serialize(new[]{retired})),true).Any(),"ignore retired misnumbered preview");
        var listing = Encoding.UTF8.GetBytes(json.Serialize(releases));
        Expect(Feed.Candidates(listing,false).Single().tag_name == stable.tag_name,"stable only, no downgrade or draft");
        Expect(Feed.Candidates(listing,true).First().tag_name == preview.tag_name,"preview selection");
        Expect(Feed.Candidates(Encoding.UTF8.GetBytes("[]"),false).Length == 0,"empty public feed");

        string game = args[0];
        if (!File.Exists(Path.Combine(game,"test-fixture.only")) || File.Exists(Path.Combine(game,"MaydayAirways.exe"))) throw new Exception("fixture only");
        var hash = Install.GameHash(game);
        var files = Install.Shared.Concat(new[] {Install.Helper,Install.Plugin}).ToArray();
        var zip = new MemoryStream();
        using (var z = new ZipArchive(zip,ZipArchiveMode.Create,true))
            foreach (var file in files)
            {
                string source = Install.Shared.Contains(file) ? Path.Combine(game,file) :
                    Path.Combine(args[1],Path.GetFileName(file));
                using (var s = z.CreateEntry("payload/" + file).Open()) {
                    byte[] b = File.ReadAllBytes(source); s.Write(b,0,b.Length);
                }
            }
        var bytes = zip.ToArray();
        var m = new Manifest {
            schemaVersion = 1, product = "ExtendedCrew", platform = "win-x64",
            tag = stable.tag_name, version = next, channel = "stable",
            game = new Manifest.Game { appId=5460910, assemblySha256=hash,
                version = Feed.Target.Element("SupportedGameVersion").Value, steamBuild=(int)Feed.Target.Element("SteamBuild") },
            asset = new Manifest.Asset {name="ExtendedCrew-"+next+"-win-x64.zip",bytes=bytes.Length,sha256=Feed.Hash(bytes)}
        };
        var data = Encoding.UTF8.GetBytes(json.Serialize(m));
        stable.assets = new[]
        {
            new Release.Attachment {name="update.json",state="uploaded",size=data.Length,digest="sha256:"+Feed.Hash(data)},
            new Release.Attachment {name=m.asset.name,state="uploaded",size=bytes.Length,digest="sha256:"+Feed.Hash(bytes)}
        };
        var response = Encoding.UTF8.GetBytes(json.Serialize(releases));
        var candidate = Feed.Candidates(response,false).Single();
        m = Feed.Verify(data,candidate);
        byte[] Index(string channel, params Manifest[] releases) => Encoding.UTF8.GetBytes(json.Serialize(new Feed.Index {
            schemaVersion=1,product="ExtendedCrew",channel=channel,releases=releases }));
        var site = Index("stable",m);
        Expect(Feed.SelectSite(site,false,hash,null,out _).tag == m.tag,"site stable offer");
        Expect(Feed.SelectSite(Index("stable"),false,hash,null,out _) == null,"no stable release yet");
        Expect(Feed.SelectSite(Index("preview",m),true,hash,m.asset.sha256,out _).tag == m.tag,"preview includes stable");
        Reject<InvalidDataException>(()=>Feed.SelectSite(site,true,hash,null,out _),"wrong site channel");
        Reject<InvalidDataException>(()=>Feed.SelectSite(Index("stable",m,m),false,hash,null,out _),"duplicate site release");
        Reject<InvalidDataException>(()=>Feed.SelectSite(site,false,hash,new string('0',64),out _),"changed site digest after consent");
        Reject<InvalidDataException>(()=>Feed.SelectSite(new byte[]{123},false,hash,null,out _),"malformed site JSON");
        m.channel="preview";
        Reject<InvalidDataException>(()=>Feed.SelectSite(Index("stable",m),false,hash,null,out _),"preview release on stable site");
        Expect(Feed.SelectSite(Index("preview",m),true,hash,null,out _).tag == m.tag,"site preview offer");
        m.channel="stable";
        Expect(Feed.Compatible(m,hash),"GitHub release with manifest and ZIP only");
        Expect(!Feed.Compatible(m,new string('b',64)),"game mismatch");
        preview.assets = stable.assets;
        Reject<InvalidDataException>(()=>Feed.Verify(data,preview),"channel and tag mismatch");
        candidate.assets[1].digest = null;
        Reject<InvalidDataException>(()=>Feed.Verify(data,candidate),"missing GitHub digest");
        candidate.assets[1].digest = "sha256:"+new string('0',64);
        Reject<InvalidDataException>(()=>Feed.Verify(data,candidate),"mismatched ZIP digest");
        candidate.assets[1].digest = stable.assets[1].digest;
        candidate.assets[1].state = "pending";
        Reject<InvalidDataException>(()=>Feed.Verify(data,candidate),"upload incomplete");
        candidate.assets[1].state = "uploaded";
        candidate.assets[0].size++;
        Reject<InvalidDataException>(()=>Feed.Verify(data,candidate),"manifest size mismatch");
        candidate.assets = stable.assets.Concat(stable.assets).ToArray();
        Reject<InvalidDataException>(()=>Feed.Verify(data,candidate),"ambiguous assets");
        data[0]^=1;
        Reject<InvalidDataException>(()=>Feed.Verify(data,stable),"modified manifest");
        var payload = Install.Inspect(bytes,m.asset);
        bytes[0]^=1;
        Reject<InvalidDataException>(()=>Install.Inspect(bytes,m.asset),"changed ZIP");
        var bad = new MemoryStream();
        using (var z = new ZipArchive(bad,ZipArchiveMode.Create,true)) z.CreateEntry("payload/../escape.exe");
        Reject<InvalidDataException>(()=>Install.Inspect(bad.ToArray(),new Manifest.Asset {
            bytes=bad.Length,sha256=Feed.Hash(bad.ToArray())}),"path traversal");
        var old = files.ToDictionary(f=>f,f=>Feed.Hash(File.ReadAllBytes(Path.Combine(game,f))));
        var wrong = new Dictionary<string,byte[]>(payload);
        wrong["winhttp.dll"] = new byte[]{1};
        Reject<NotSupportedException>(()=>Install.CheckShared(game,wrong),"different loader");
        foreach (string other in new[]{"MorePlayer.dll","MaydayUnlock.dll"})
        {
            var conflict = Path.Combine(game,"MaydayMods",other);
            using (File.Open(conflict,FileMode.CreateNew)) { }
            try { Reject<NotSupportedException>(()=>Install.CheckShared(game,payload),other); }
            finally { File.Delete(conflict); }
        }
        wrong = new Dictionary<string,byte[]>(payload);
        wrong[Install.Plugin] = payload[Install.Helper];
        Reject<InvalidDataException>(()=>Install.Apply(game,m,wrong,()=>false),"wrong plugin assembly");
        var assembly = Path.Combine(game, "MaydayAirways_Data/Managed/Assembly-CSharp.dll");
        var original = File.ReadAllBytes(assembly);
        File.AppendAllText(assembly,"simulated Steam update");
        try { Reject<NotSupportedException>(()=>Install.Apply(game,m,payload,()=>false),"game changed after download"); }
        finally { File.WriteAllBytes(assembly,original); }
        Expect(files.All(f=>old[f] == Feed.Hash(File.ReadAllBytes(Path.Combine(game,f)))),"no writes on validation failure");
        int calls=0;
        Reject<IOException>(()=>Install.Apply(game,m,payload,()=>++calls==2),"game reopened between replacements");
        Expect(files.All(f=>old[f] == Feed.Hash(File.ReadAllBytes(Path.Combine(game,f)))),"restore after interrupted swap");
        string removal=Path.Combine(game,"ExtendedCrew.Uninstall.exe");
        File.WriteAllText(removal,"foreign");
        Reject<NotSupportedException>(()=>Install.Apply(game,m,payload,()=>false),"modified uninstaller");
        Expect(File.ReadAllText(removal)=="foreign","foreign file untouched");
        File.Copy(Path.Combine(game,Install.Helper),removal,true);
        calls=0;
        Reject<IOException>(()=>Install.Apply(game,m,payload,()=>++calls==3),"reopened before uninstaller swap");
        Expect(files.All(f=>old[f]==Feed.Hash(File.ReadAllBytes(Path.Combine(game,f)))) &&
            old[Install.Helper]==Feed.Hash(File.ReadAllBytes(removal)),"all three binaries restored");
        File.Delete(removal);
        Install.Apply(game,m,payload,()=>false);
        Reject<InvalidDataException>(()=>Install.Apply(game,m,payload,()=>false),"second application of same package");
        Expect(files.All(f=>payload[f].SequenceEqual(File.ReadAllBytes(Path.Combine(game,f)))),"applied next plugin and helper");
        Expect(File.ReadAllText(Path.Combine(game,"ExtendedCrew.cfg"))=="user" &&
            File.ReadAllText(Path.Combine(game,"MaydayMods/Other.dll"))=="other","retained config and other mod");
    }
}
