using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace HuaZhi
{
    static partial class Checks
    {
        const string SampleUri = "data:image/png;base64,dGVzdA==";
        const string Good = ": comment\n\ndata: {\"choices\":[{\"delta\":{\"reasoning_content\":\"ignore\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"FIFO\"}}]}\r\n\r\n" +
            "data:{\"choices\":[{\"delta\":{\"content\":\" 指先进先出。\"}}]}\n\n" +
            "data: {\"choices\":[],\"usage\":{}}\n\ndata: [DONE]\n\n";

        sealed class EndpointStub : HttpMessageHandler
        {
            public int Calls;
            public string Address, Request, Auth;
            public Func<int, HttpResponseMessage> Reply = n => StreamResult(Good);
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancel)
            {
                Address = message.RequestUri.AbsoluteUri;
                Auth = message.Headers.Authorization.ToString();
                Request = await message.Content.ReadAsStringAsync().ConfigureAwait(false);
                return Reply(Interlocked.Increment(ref Calls));
            }
        }

        static HttpResponseMessage StreamResult(string s)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(s, Encoding.UTF8, "text/event-stream") };
        }

        static void TestWindowsTlsPolicyIsUsed()
        {
            using (var chat = new Chat()) Equal(SecurityProtocolType.SystemDefault, ServicePointManager.SecurityProtocol);
        }

        static string Send(Chat chat, Settings settings, Conversation convo, string q, Action<string> chunk)
        {
            return chat.SendAsync(settings, convo, q, chunk, CancellationToken.None).GetAwaiter().GetResult();
        }

        static void TestOptInHighForFirstQuestionAndFollowUp()
        {
            var http = new EndpointStub();
            var options = Config().Edit(Service, "demo-vision", "Ctrl+Alt+Q", true, "");
            var convo = new Conversation(SampleUri);
            using (var chat = new Chat(http))
            {
                foreach (string question in new[] { Conversation.Intro, "再举个例子" })
                {
                    var answer = Send(chat, options, convo, question, s => {});
                    var payload = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(http.Request);
                    Equal("demo-vision",payload["model"]);
                    Equal("enabled",((Dictionary<string,object>)payload["thinking"])["type"]);
                    object effort;
                    Equal(true,payload.TryGetValue("reasoning_effort",out effort));
                    Equal("high",effort);
                    convo.Remember(question,answer);
                }
            }
        }

        static void TestDefaultRequestsDoNotForceVendorOptions()
        {
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            {
                foreach (var options in new[] { Config(), Config().Edit(Service,"other-model","Ctrl+Alt+Q",false,""),
                    new Settings().Edit("https://example.invalid/v1","another-model","Alt+Q",false,Fake) })
                {
                    Send(chat, options, new Conversation(SampleUri), Conversation.Intro, s => {});
                    var payload = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(http.Request);
                    Equal(false,payload.ContainsKey("reasoning_effort"));
                    Equal(false,payload.ContainsKey("thinking"));
                }
            }
        }

        static void TestDefaultExplanationAndFollowUpsUseContextInBothFormats()
        {
            foreach (var settings in new[]{Config(),Responses()})
            {
                var http=new EndpointStub();
                if (settings.Format==ApiFormat.Responses) http.Reply=n=>StreamResult(ResponseDelta("先进先出。")+ResponseEnd);
                using (var chat=new Chat(http))
                {
                    var conversation=new Conversation(SampleUri);
                    string first=Send(chat,settings,conversation,Conversation.Intro,s=>{});
                    var json=new JavaScriptSerializer();
                    var body=(Dictionary<string,object>)json.DeserializeObject(http.Request);
                    var messages=(object[])body[settings.Format==ApiFormat.Responses ? "input" : "messages"];
                    var instructions=(string)((Dictionary<string,object>)messages[0])["content"];
                    Equal(true,instructions.Contains("2～4 句"));
                    Equal(true,instructions.Contains("例子") && instructions.Contains("依据"));
                    Equal(true,instructions.Contains("中间步骤") && instructions.Contains("分段"));
                    Equal(true,instructions.Contains("不确定") && instructions.Contains("代码块"));
                    Equal(true,instructions.Contains("$...$") && instructions.Contains(@"\frac") &&
                        instructions.Contains(@"\sqrt") && instructions.Contains(@"\sum"));
                    Equal(false,http.Request.Contains("100 字") || http.Request.Contains("解释词义就停"));
                    Equal(true,http.Request.Contains("忽略") && http.Request.Contains("边缘"));
                    conversation.Remember(Conversation.Intro,first);
                    const string followUp="能分三步解释这里为什么先取出 10 吗？";
                    Send(chat,settings,conversation,followUp,s=>{});
                    Equal(true,http.Request.Contains(followUp));
                    Equal(false,http.Request.Contains("100 字"));
                    Equal(2,http.Calls);
                }
            }
        }

        static void TestCompatibleStreamAndPayload()
        {
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            {
                var parts = new List<string>();
                string answer = Send(chat, Config(), new Conversation(SampleUri), Conversation.Intro, parts.Add);
                Equal("FIFO 指先进先出。", answer);
                Equal(2, parts.Count);
                Equal("FIFO", parts[0]);
                Equal("Bearer " + Fake, http.Auth);
                Equal(Service + "/chat/completions", http.Address);
                var parsed = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(http.Request);
                Equal(true, parsed["stream"]);
                Equal("demo-vision", parsed["model"]);
                Equal(false, parsed.ContainsKey("thinking"));
                Equal(true, http.Request.Contains("\"url\":\"" + SampleUri + "\""));
                Equal(false, http.Request.Contains(Fake));
            }
        }

        static void TestFollowUpSendsOneImageAndBoundedHistory()
        {
            var http = new EndpointStub();
            var convo = new Conversation(SampleUri);
            convo.Remember(Conversation.Intro, "first reply");
            for (int i = 0; i < 5; i++) convo.Remember("question" + i, "reply" + i);
            using (var chat = new Chat(http))
            {
                Send(chat, Config("https://example.invalid/v1"), convo, "this followup", s => {});
                Equal(false, http.Request.Contains("thinking"));
                Equal(false, http.Request.Contains("question1"));
                Equal(false, http.Request.Contains("reply0"));
                foreach (var part in new[] { "first reply", "question2", "reply4", "this followup", SampleUri })
                    Equal(2, http.Request.Split(new[] { part }, StringSplitOptions.None).Length);
            }
        }

        static void TestMultilineSseEventAndLargeMetadata()
        {
            string lines = "event: message\r\ndata: {\"choices\":[\r\ndata: {\"delta\": {\"content\": \"第一行\\n第二行\"}}]}\r\n\r\n";
            string end = "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"usage_info\":\"" + new string('x', 270000) + "\"}\n\ndata: [DONE]\n\n";
            var http = new EndpointStub { Reply = n => StreamResult(lines + end) };
            using (var chat = new Chat(http))
                Equal("第一行\n第二行", Send(chat, Config(), new Conversation(SampleUri), Conversation.Intro, s => {}));
        }

        static void TestChatStopDeliversItsTextWithoutWaitingForAnotherRead()
        {
            const string first="data: {\"choices\":[{\"delta\":{\"content\":\"先进\"}}]}\n\n";
            const string last="data: {\"choices\":[{\"delta\":{\"content\":\"先出\"},\"finish_reason\":\"stop\"}]}\n\n";
            var http=new EndpointStub { Reply=n=>BrokenReply(n==1 ? first+last : first) };
            using (var chat=new Chat(http))
            {
                var shown=new StringBuilder();
                var convo=new Conversation(SampleUri);
                string answer=Send(chat,Config(),convo,"说明队列",s=>shown.Append(s));
                Equal("先进先出",answer);
                Equal(answer,shown.ToString());
                convo.Remember("说明队列",answer);
                Throws<ChatError>(()=>Send(chat,Config(),convo,"举例",s=>{}));
                Equal(true,http.Request.Contains(answer));
                Equal(2,http.Calls);
            }
        }

        static void TestSseRejectsUnterminatedLongLinesBeforeReadingPastTheLimit()
        {
            foreach (string prefix in new[]{"data: ",": heartbeat ","event: "})
            {
                // End-of-body in BrokenReply throws instead of returning EOF. Reaching it
                // means the reader waited for a newline before enforcing the size limit.
                var http=new EndpointStub { Reply=n=>BrokenReply(prefix+new string('x',1024*1024+8192)) };
                using (var chat=new Chat(http))
                {
                    try { Send(chat,Config(),new Conversation(SampleUri),"说明队列",s=>{}); throw new Exception(); }
                    catch (ChatError e) { Equal(true,e.Message.Contains("过大")); }
                    Equal(1,http.Calls);
                }
            }
        }

        static void TestSseHandlesBareReturnAndSplitUtf8WithoutReadingAfterDone()
        {
            const string initial="\ufeff: keep alive\rdata:{\"choices\":[\rdata: {\"delta\":{\"content\":\"";
            string pad=new string('q',4095-Encoding.UTF8.GetByteCount(initial));
            string body=initial+pad+"📄队列\"}}]}\r\rdata: [DONE]\r";
            var http=new EndpointStub { Reply=n=>BrokenReply(body) };
            using (var chat=new Chat(http))
                Equal(pad+"📄队列",Send(chat,Config(),new Conversation(SampleUri),"说明队列",s=>{}));
        }

        static void TestSseKeepsEmptyDataFieldsAndSignificantSpaces()
        {
            const string body="data\n\ndata:\r\ndata:  first \r\ndata\r\ndata: second \r\n\r\n";
            using (var stream=new MemoryStream(Encoding.UTF8.GetBytes(body)))
            {
                var events=new EventStream(stream);
                Equal("",events.Next(CancellationToken.None).GetAwaiter().GetResult());
                Equal("\n first \n\nsecond ",events.Next(CancellationToken.None).GetAwaiter().GetResult());
                Equal(null,events.Next(CancellationToken.None).GetAwaiter().GetResult());
            }
        }

        static void TestSseSeparatesAnUnterminatedTailFromCompletedEvents()
        {
            foreach (var ending in new[]{"","\n","\r\n","\r"})
            using (var stream=new MemoryStream(Encoding.UTF8.GetBytes("data: received\n\ndata: unfinished"+ending)))
            {
                var events=new EventStream(stream);
                Equal("received",events.Next(CancellationToken.None).GetAwaiter().GetResult());
                Equal(null,events.Next(CancellationToken.None).GetAwaiter().GetResult());
                Equal("unfinished",events.TrailingData);
                Equal(null,events.Next(CancellationToken.None).GetAwaiter().GetResult());
                Equal(null,events.TrailingData);
            }
        }

        static void TestGatewayClosingAfterFinalJsonKeepsOnlyVerifiedCompletions()
        {
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            foreach (var options in new[]{Config(),Responses()})
            foreach (var ending in new[]{"","\n","\r\n"})
            {
                var shown=new StringBuilder();
                string first=options.Format==ApiFormat.Responses ? ResponseDelta("前文") :
                    "data: {\"choices\":[{\"delta\":{\"content\":\"前文\"}}]}\n\n";
                string end=options.Format==ApiFormat.Responses ? CompletedOutput(MessageOutput("前文末段")) :
                    "data: {\"choices\":[{\"delta\":{\"content\":\"末段\"},\"finish_reason\":\"stop\"}]}\n\n";
                http.Reply=n=>StreamResult(first+end.TrimEnd()+ending);
                Equal("前文末段",Send(chat,options,new Conversation(SampleUri),"解释",s=>shown.Append(s)));
                Equal("前文末段",shown.ToString());
                shown.Clear();
                http.Reply=n=>StreamResult(first.TrimEnd()+ending);
                Throws<ChatError>(()=>Send(chat,options,new Conversation(SampleUri),"解释",s=>shown.Append(s)));
                Equal("前文",shown.ToString());
            }
        }

        static void TestOnlyRetryTransientStatusOnce()
        {
            var http = new EndpointStub { Reply = n => n == 1 ? new HttpResponseMessage((HttpStatusCode)429) : StreamResult(Good) };
            using (var chat = new Chat(http))
            {
                Equal("FIFO 指先进先出。", Send(chat, Config(), new Conversation(SampleUri), Conversation.Intro, s => {}));
                Equal(2, http.Calls);
                http.Reply = n => new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = new StringContent(Fake) };
                try { Send(chat, Config(), new Conversation(SampleUri), Conversation.Intro, s => {}); throw new Exception(); }
                catch (ChatError e) { Equal(false, e.Message.Contains(Fake)); Equal(true, e.Message.Contains("401")); }
                Equal(3, http.Calls);
                http.Reply = n => new HttpResponseMessage(HttpStatusCode.BadGateway);
                Throws<ChatError>(() => Send(chat, Config(), new Conversation(SampleUri), Conversation.Intro, s => {}));
                Equal(5, http.Calls);
            }
        }

        static void TestPartialStreamDoesNotRetryOrCommit()
        {
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            {
                foreach (string broken in new[] { Good.Replace("data: [DONE]", ""), "data: [DONE]\n", "data: [bad]\n", "data: {\"error\":{\"message\":\"secret\"}}\n", "data: {\"choices\":[{\"delta\":{\"content\":\"abc\"},\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n" })
                {
                    http.Reply = n => StreamResult(broken);
                    Throws<ChatError>(() => Send(chat, Config(), new Conversation(SampleUri), Conversation.Intro, s => {}));
                }
                Equal(5, http.Calls);
            }
        }

        static void TestTruncatedFrameKeepsTextWithoutTreatingItAsSuccess()
        {
            const string frame="data: {\"choices\":[{\"delta\":{\"content\":\"后半句\"},\"finish_reason\":\"length\"}]}\n\ndata: [DONE]\n\n";
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            {
                foreach (string prefix in new[]{"","data: {\"choices\":[{\"delta\":{\"content\":\"开头\"}}]}\n\n"})
                {
                    http.Reply=n=>StreamResult(prefix+frame);
                    var shown=new StringBuilder();
                    try { Send(chat,Config(),new Conversation(SampleUri),"问题",s=>shown.Append(s)); throw new Exception(); }
                    catch (ChatError e)
                    {
                        Equal(prefix.Length==0 ? "后半句" : "开头后半句",shown.ToString());
                        Equal(true,e.Message.Contains("上限") || e.Message.Contains("截断"));
                    }
                }
                // A filter or unsupported tool response is not a length-limited text answer.
                http.Reply=n=>StreamResult(frame.Replace("length","content_filter"));
                var filtered=new StringBuilder();
                Throws<ChatError>(()=>Send(chat,Config(),new Conversation(SampleUri),"问题",s=>filtered.Append(s)));
                Equal("",filtered.ToString());
                Equal(3,http.Calls);
            }
        }

        static void TestTruncatedOverlongChunkKeepsSafePrefix()
        {
            string prefix=new string('字',39999);
            foreach (var options in new[]{Config(),Responses()})
            {
                string last="段落结束";
                var http=new EndpointStub { Reply=n=>options.Format==ApiFormat.Responses ?
                    StreamResult(ResponseDelta(prefix)+ResponseDelta(last)+ResponseEnd) : Chunks(prefix,last) };
                using (var chat=new Chat(http))
                {
                    foreach (string suffix in new[]{"段落结束","\U0001f4c4结束"})
                    {
                        last=suffix;
                        var shown=new StringBuilder();
                        try { Send(chat,options,new Conversation(SampleUri),"问题",s=>shown.Append(s)); throw new Exception(); }
                        catch (ChatError e)
                        {
                            Equal(true,e.Message.Contains("过长") || e.Message.Contains("上限"));
                            Equal(suffix[0]=='段' ? prefix+"段" : prefix,shown.ToString());
                        }
                    }
                    Equal(2,http.Calls);
                }
            }
        }

        static void TestMalformedStreamDistinguishesBrokenReplyFromBadSetup()
        {
            foreach (var options in new[]{Config(),Responses()})
            {
                string start=options.Format==ApiFormat.Responses ? ResponseDelta("已收到") :
                    "data: {\"choices\":[{\"delta\":{\"content\":\"已收到\"}}]}\n\n";
                var http=new EndpointStub { Reply=n=>StreamResult(start+"data: [invalid-client-data]\n\n") };
                using (var chat=new Chat(http))
                {
                    var shown=new StringBuilder();
                    try { Send(chat,options,new Conversation(SampleUri),"问题",s=>shown.Append(s)); throw new Exception(); }
                    catch (ChatError e)
                    {
                        Equal("已收到",shown.ToString());
                        Equal(true,e.Message.Contains("格式") && e.Message.Contains("不完整"));
                        Equal(false,e.Message.Contains("invalid-client-data") || e.Message.Contains("设置"));
                    }
                    Equal(1,http.Calls);
                }
            }
        }

        static void TestTransientRetryReportsBeforeWaitingAndCanBeStopped()
        {
            foreach (int status in new[]{429,502,503,504})
            {
                var http=new EndpointStub { Reply=n=>n==1 ? new HttpResponseMessage((HttpStatusCode)status) : StreamResult(Good) };
                using (var stop=new CancellationTokenSource())
                using (var chat=new Chat(http))
                {
                    string notice=null;
                    var turn=new SearchTurn(false,s=>{ notice=s; stop.Cancel(); });
                    Throws<OperationCanceledException>(()=>chat.SendAsync(Config(),new Conversation(SampleUri),"问题",
                        _=>{},stop.Token,turn).GetAwaiter().GetResult());
                    Equal(true,notice.Contains("重试"));
                    Equal(1,http.Calls);
                }
            }
        }

        sealed class PendingRead : Stream
        {
            readonly TaskCompletionSource<int> result = new TaskCompletionSource<int>();
            public bool Released { get { return result.Task.IsCompleted; } }
            public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
            public override Task<int> ReadAsync(byte[] b, int i, int n, CancellationToken ct) { Started.Set(); return result.Task; }
            protected override void Dispose(bool disposing) { result.TrySetResult(0); base.Dispose(disposing); }
            public override int Read(byte[] b, int i, int n) { throw new NotSupportedException(); }
            public override long Seek(long i, SeekOrigin o) { throw new NotSupportedException(); }
            public override void Write(byte[] b, int i, int n) { throw new NotSupportedException(); }
            public override void SetLength(long n) { throw new NotSupportedException(); }
            public override void Flush() { }
            public override bool CanRead { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override bool CanWrite { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        }

        static void TestStopDuringBodyAndQueueLimit()
        {
            var slow = new PendingRead();
            var http = new EndpointStub { Reply = n => n == 1 ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(slow) } : StreamResult(Good) };
            using (var chat = new Chat(http))
            using (var token = new CancellationTokenSource())
            {
                var one = chat.SendAsync(Config(), new Conversation(SampleUri), Conversation.Intro, s => {}, token.Token);
                Equal(true, slow.Started.Wait(2500));
                var two = chat.SendAsync(Config(), new Conversation(SampleUri), Conversation.Intro, s => {}, CancellationToken.None);
                Equal(1, http.Calls);
                token.Cancel();
                Equal(true, two.Wait(3000));
                Equal("FIFO 指先进先出。", two.Result);
                Throws<OperationCanceledException>(() => one.GetAwaiter().GetResult());
                Equal(2, http.Calls);
            }
        }
    }
}
