using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;

namespace HuaZhi
{
    static partial class Checks
    {
        const string OfficialFile = "https://github.com/C-i-Q/HuaZhi/releases/download/v1.10.0/HuaZhi-win-x64.zip";

        static void updating()
        {
            var original = File.ReadAllBytes("bin/update-test/initial/HuaZhi.exe");
            var next = File.ReadAllBytes("bin/update-test/next/HuaZhi.exe");
            Equal(new Version(1,4,0,0),System.Reflection.AssemblyName.GetAssemblyName("bin/update-test/initial/HuaZhi.exe").Version);
            Equal(ReleaseInfo.Current.ToString(),System.Reflection.AssemblyName.GetAssemblyName("bin/update-test/next/HuaZhi.exe").Version.ToString(3));
            foreach (string scenario in new[] { "wrong-version", "locked", "fail-start", "restart" })
            {
                string token = Guid.NewGuid().ToString("N");
                string dir = Path.Combine(Path.GetTempPath(),"HuaZhi update " + token);
                string exe = Path.Combine(dir,"HuaZhi.exe");
                Directory.CreateDirectory(dir);
                try
                {
                    File.WriteAllBytes(exe,original);
                    File.WriteAllText(Path.Combine(dir,"settings.dat"),"untouched");
                    File.WriteAllBytes(Path.Combine(dir,"candidate.bin"),scenario=="wrong-version" ? original : next);
                    if (scenario=="fail-start") File.WriteAllText(Path.Combine(dir,scenario),"");
                    File.WriteAllText(Path.Combine(dir,"test-event"),token);
                    bool ok = scenario=="restart";
                    using (var signal = new EventWaitHandle(false,EventResetMode.ManualReset,token))
                    using (var held = scenario=="locked" ? File.Open(exe,FileMode.Open,FileAccess.Read,FileShare.Read) : null)
                    using (var first = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true }))
                    {
                        Equal(true,first.WaitForExit(20000));
                        Equal(ok ? 0 : 1,first.ExitCode);
                        Equal(ok,signal.WaitOne(ok ? 5000 : 0));
                        if (ok)
                        {
                            int childId=int.Parse(File.ReadAllText(Path.Combine(dir,"child-pid")));
                            try { using (var child = Process.GetProcessById(childId)) Equal(true,child.WaitForExit(5000)); }
                            catch (ArgumentException) { /* The child already exited. */ }
                        }
                    }
                    Equal(true,System.Linq.Enumerable.SequenceEqual(ok ? next : original,File.ReadAllBytes(exe)));
                    Equal("untouched",File.ReadAllText(Path.Combine(dir,"settings.dat")));
                    Equal(0,Directory.GetFiles(dir,"HuaZhi.exe.*-*").Length);
                    Console.WriteLine("Isolated updater: " + scenario + " OK");
                }
                finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
            }
        }

        static string Metadata(byte[] bytes, string url = OfficialFile)
        {
            using (var hash = SHA256.Create())
            {
                string digest = BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
                return new JavaScriptSerializer().Serialize(new { tag_name="v1.10.0", prerelease=false, draft=false,
                    assets=new[] { new { name="HuaZhi-win-x64.zip",size=bytes.Length,browser_download_url=url,digest="sha256:"+digest } } });
            }
        }

        static UpdatePackage PackageForTests()
        {
            using (var client = new SettingsClient(new CatalogStub { Reply=()=>JsonResult(Metadata(new byte[123])) }))
                return client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        static byte[] PackageZip(params string[] names)
        {
            using (var stream = new MemoryStream())
            {
                using (var archive = new ZipArchive(stream,ZipArchiveMode.Create,true))
                    foreach (string name in names)
                        using (var file = archive.CreateEntry(name).Open()) file.Write(new byte[]{1,2,3},0,3);
                return stream.ToArray();
            }
        }

        static void TestUpdateRestrictsSourceVersionDigestAndArchitecture()
        {
            var stub = new CatalogStub();
            using (var client = new SettingsClient(stub))
            {
                string valid = Metadata(new byte[120]);
                foreach (string json in new[] { valid.Replace("C-i-Q","other"), valid.Replace("github.com","github.com.invalid"),
                    valid.Replace("https://","http://"), valid.Replace("sha256:","no:"),valid.Replace("x64","arm64"),
                    valid.Replace("1.10.0","1.1.0"),valid.Replace("/v1.10.0/","/v1.9.0/"),valid.Replace("120,","99999999,") })
                {
                    stub.Reply=()=>JsonResult(json);
                    Equal(false,client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult().CanInstall);
                }
            }
        }

        static void TestDownloadOnlyAfterConfirmationAndVerifyZip()
        {
            byte[] zip = PackageZip("HuaZhi/HuaZhi.exe","HuaZhi/README.txt");
            var stub = new CatalogStub { Reply=()=>JsonResult(Metadata(zip)) };
            using (var client = new SettingsClient(stub))
            {
                var offer = client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(true,offer.CanInstall);
                Equal(1,stub.Calls);
                string location = "https://release-assets.githubusercontent.com/test.zip";
                int progress=0;
                stub.Reply=()=> {
                    if (stub.Destination.AbsoluteUri != OfficialFile)
                        return new HttpResponseMessage(HttpStatusCode.OK) { Content=new ByteArrayContent(zip) };
                    var response = new HttpResponseMessage(HttpStatusCode.Found);
                    response.Headers.Location=new Uri(location);
                    return response;
                };
                byte[] exe = client.DownloadAsync(offer,CancellationToken.None,n=>progress=n).GetAwaiter().GetResult();
                Equal("01-02-03",BitConverter.ToString(exe));
                Equal(100,progress);
                Equal(null,stub.Auth);
                Equal(false,stub.HasCookie || stub.HasBody);
                Equal(3,stub.Calls);
                location="https://release-assets.githubusercontent.com.evil.invalid/other";
                Throws<ChatError>(()=>client.DownloadAsync(offer,CancellationToken.None,null).GetAwaiter().GetResult());
                Equal(4,stub.Calls);
                zip[zip.Length-1]^=1;
                stub.Reply=()=>new HttpResponseMessage(HttpStatusCode.OK) { Content=new ByteArrayContent(zip) };
                Throws<ChatError>(()=>client.DownloadAsync(offer,CancellationToken.None,null).GetAwaiter().GetResult());
            }
        }

        static void TestUpdateRequiresOneUnambiguousProgramInArchive()
        {
            var stub = new CatalogStub();
            using (var client = new SettingsClient(stub))
            foreach (byte[] zip in new[] { PackageZip("other.exe"),PackageZip("../HuaZhi.exe"),PackageZip("HuaZhi.exe","extra/HuaZhi.exe"),new byte[20] })
            {
                stub.Reply=()=>JsonResult(Metadata(zip));
                var offer = client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult();
                stub.Reply=()=>new HttpResponseMessage(HttpStatusCode.OK) { Content=new ByteArrayContent(zip) };
                Throws<ChatError>(()=>client.DownloadAsync(offer,CancellationToken.None,null).GetAwaiter().GetResult());
            }
        }
    }
}
