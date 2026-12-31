using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HuaZhi
{
    static partial class Checks
    {
        sealed class CatalogStub : HttpMessageHandler
        {
            public int Calls;
            public Uri Destination;
            public HttpMethod Method;
            public AuthenticationHeaderValue Auth;
            public bool HasCookie, HasBody, HasAgent;
            public Func<HttpResponseMessage> Reply = () => JsonResult("{\"data\":[]}");

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Interlocked.Increment(ref Calls);
                Destination = request.RequestUri;
                Method = request.Method;
                Auth = request.Headers.Authorization;
                HasCookie = request.Headers.Contains("Cookie");
                HasBody = request.Content != null;
                HasAgent = request.Headers.UserAgent.Count > 0;
                return Task.FromResult(Reply());
            }
        }

        static HttpResponseMessage ReleaseRedirect(string tag)
        {
            var reply=new HttpResponseMessage(HttpStatusCode.Found);
            reply.Headers.Location=new Uri("https://github.com/C-i-Q/HuaZhi/releases/tag/"+tag);
            return reply;
        }

        static void TestStartupOnlyRequestsHeadersUnlessNewer()
        {
            var stub = new CatalogStub { Reply=()=>ReleaseRedirect("v"+ReleaseInfo.Current) };
            using (var client = new SettingsClient(stub))
            {
                var result=client.CheckAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(ReleaseInfo.Current,result.Version);
                Equal(1,stub.Calls);
                Equal(HttpMethod.Head,stub.Method);
                Equal("https://github.com/C-i-Q/HuaZhi/releases/latest",stub.Destination.AbsoluteUri);
                Equal(false,stub.HasBody || stub.HasCookie || stub.Auth!=null);
                stub.Reply=()=>stub.Method==HttpMethod.Head ? ReleaseRedirect("v1.10.0") : JsonResult(Metadata(new byte[123]));
                result=client.CheckAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(true,result.CanInstall);
                Equal(3,stub.Calls);
                Equal("https://api.github.com/repos/C-i-Q/HuaZhi/releases/latest",stub.Destination.AbsoluteUri);
                stub.Reply=()=> {
                    var redirect=ReleaseRedirect("v1.11.0");
                    redirect.Headers.Location=new Uri("https://untrusted.invalid/C-i-Q/HuaZhi/releases/tag/v1.11.0");
                    return redirect;
                };
                Throws<ChatError>(()=>client.CheckAsync(CancellationToken.None).GetAwaiter().GetResult());
                Equal(4,stub.Calls);
            }
        }

        static void TestInconsistentReleaseMetadataCannotReportCurrentOrInstallAnotherVersion()
        {
            var stub = new CatalogStub();
            using (var client = new SettingsClient(stub))
            {
                foreach (var reply in new[] { JsonResult("{\"tag_name\":\"v1.2.0\"}"),JsonResult(Metadata(new byte[123])) })
                {
                    stub.Reply=()=>stub.Method==HttpMethod.Head ? ReleaseRedirect("v1.11.0") : reply;
                    Throws<ChatError>(()=>client.CheckAsync(CancellationToken.None).GetAwaiter().GetResult());
                }
            }
        }

        sealed class UnsizedStream : MemoryStream
        {
            public UnsizedStream(byte[] bytes) : base(bytes,false) { }
            public override bool CanSeek { get { return false; } }
        }

        static HttpResponseMessage JsonResult(string json, HttpStatusCode status = HttpStatusCode.OK)
        {
            return new HttpResponseMessage(status) { Content = new StringContent(json,Encoding.UTF8,"application/json") };
        }

        static void TestModelsRequestParseDedupeAndSort()
        {
            string data = "{\"data\":[{\"id\":\"zeta\"},{\"id\":\"alpha\"},{\"id\":\"alpha\"},{\"id\":\"Alpha\"}," +
                "{\"id\":\"\"},{\"id\":\"   \"},{\"id\":\"bad\\nmodel\"},{\"id\":\"bad\\tmodel\"},{\"id\":\"bad\\u202Ename\"}," +
                "{\"id\":\""+new string('z',201)+"\"},{\"id\":123},{\"id\":\""+Fake+"\"},{},null]}";
            var stub = new CatalogStub { Reply = () => JsonResult(data) };
            using (var client = new SettingsClient(stub))
            {
                string[] models = client.ModelsAsync(Service+"/",Fake,CancellationToken.None).GetAwaiter().GetResult();
                Equal(1,stub.Calls);
                Equal(HttpMethod.Get,stub.Method);
                Equal(Service+"/models",stub.Destination.AbsoluteUri);
                Equal("Bearer "+Fake,stub.Auth.ToString());
                Equal(false,stub.HasCookie || stub.HasBody);
                Equal("Alpha,alpha,zeta",string.Join(",",models));
            }
        }

        static void TestModelsRejectsInvalidInputsAndBadPayload()
        {
            var stub = new CatalogStub();
            using (var client = new SettingsClient(stub))
            {
                foreach (string url in new[] { "", "http://bad.invalid/v1", "https://user@bad.invalid/v1", Service+"?a", Service+"#top" })
                    Throws<ChatError>(() => client.ModelsAsync(url,Fake,CancellationToken.None).GetAwaiter().GetResult());
                foreach (string key in new[] { "", "   ", "has space", "bad\nkey" })
                    Throws<ChatError>(() => client.ModelsAsync(Service,key,CancellationToken.None).GetAwaiter().GetResult());
                Equal(0,stub.Calls);
                foreach (string body in new[] { "", "bad json", "{}", "{\"data\":null}", "{\"data\":[]}", "{\"data\":[{},null]}" })
                {
                    stub.Reply = () => JsonResult(body);
                    Throws<ChatError>(() => client.ModelsAsync(Service,Fake,CancellationToken.None).GetAwaiter().GetResult());
                }
                foreach (int code in new[] { 302, 401, 403, 404, 429, 500 })
                {
                    stub.Reply = () => JsonResult(Fake,(HttpStatusCode)code);
                    try { client.ModelsAsync(Service,Fake,CancellationToken.None).GetAwaiter().GetResult(); throw new Exception(); }
                    catch (ChatError e) { Equal(false,e.Message.Contains(Fake)); Equal(true,e.Message.Contains(code.ToString())); }
                }
            }
        }

        static void TestSettingsClientLimitsBothKnownAndUnknownResponseSizes()
        {
            // Valid JSON with a large ignored field: only the size guard can reject it.
            var bytes = Encoding.UTF8.GetBytes("{\"data\":[{\"id\":\"valid\"}],\"tag_name\":\"v1.3.0\",\"padding\":\"" + new string('中',750000) + "\"}");
            var stub = new CatalogStub();
            using (var client = new SettingsClient(stub))
            foreach (bool sized in new[] { true,false })
            {
                stub.Reply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = sized ?
                    (HttpContent)new ByteArrayContent(bytes) : new StreamContent(new UnsizedStream(bytes)) };
                Throws<ChatError>(() => client.ModelsAsync(Service,Fake,CancellationToken.None).GetAwaiter().GetResult());
                Throws<ChatError>(() => client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult());
            }
        }

        static void TestSettingsClientCancellationAndSingleRequest()
        {
            var pending = new PendingRead();
            var stub = new CatalogStub { Reply = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(pending) } };
            using (var client = new SettingsClient(stub))
            using (var stop = new CancellationTokenSource())
            {
                var task = client.ModelsAsync(Service,Fake,stop.Token);
                Equal(true,pending.Started.Wait(2000));
                var next = client.LatestAsync(stop.Token);
                int calls = stub.Calls;
                stop.Cancel();
                Throws<OperationCanceledException>(() => task.GetAwaiter().GetResult());
                Throws<OperationCanceledException>(() => next.GetAwaiter().GetResult());
                Equal(1,calls);
                Throws<OperationCanceledException>(() => client.LatestAsync(stop.Token).GetAwaiter().GetResult());
                Equal(1,stub.Calls);
            }
        }

        static void TestLatestUsesFixedAnonymousEndpointAndNumericVersion()
        {
            var stub = new CatalogStub { Reply = () => JsonResult("{\"data\":[{\"id\":\"demo\"}]}") };
            using (var client = new SettingsClient(stub))
            {
                client.ModelsAsync(Service,Fake,CancellationToken.None).GetAwaiter().GetResult();
                stub.Reply = () => JsonResult("{\"tag_name\":\"v1.10.0\",\"draft\":false,\"prerelease\":false,\"html_url\":\"https://evil.invalid\"}");
                var latest = client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult();
                Equal(HttpMethod.Get,stub.Method);
                Equal("https://api.github.com/repos/C-i-Q/HuaZhi/releases/latest",stub.Destination.AbsoluteUri);
                Equal(null,stub.Auth);
                Equal(false,stub.HasCookie || stub.HasBody);
                Equal(true,stub.HasAgent);
                Equal(new Version(1,10,0),latest.Version);
                Equal(false,latest.CanInstall);
                Equal(new Version(1,4,0),ReleaseInfo.Current);
            }
        }

        static void TestLatestRejectsDraftPrereleaseAndInvalidTags()
        {
            var stub = new CatalogStub();
            using (var client = new SettingsClient(stub))
            {
                foreach (string body in new[] { "bad json", "{}", "{\"tag_name\":\"v1.10.0\",\"draft\":true}",
                    "{\"tag_name\":\"v1.10.0\",\"prerelease\":true}", "{\"tag_name\":\"v1.10.0-beta.1\"}",
                    "{\"tag_name\":\"v1.2\"}", "{\"tag_name\":\"v1.2.3.4\"}", "{\"tag_name\":\"release-1.2.0\"}" })
                {
                    stub.Reply = () => JsonResult(body);
                    Throws<ChatError>(() => client.LatestAsync(CancellationToken.None).GetAwaiter().GetResult());
                }
            }
        }
    }
}
