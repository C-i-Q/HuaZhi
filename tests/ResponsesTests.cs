using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace HuaZhi
{
    static partial class Checks
    {
        static Settings Responses(bool think = false)
        {
            return Config().Edit(Service,"demo-vision","Alt+Q",think,"",format:ApiFormat.Responses);
        }

        const string ResponseEnd = "event: response.completed\ndata: {\"type\":\"response.completed\",\"response\":{\"status\":\"completed\"}}\n\n";

        static string ResponseDelta(string text)
        {
            return "event: response.output_text.delta\r\ndata: " + new JavaScriptSerializer().Serialize(
                new { type="response.output_text.delta", delta=text, output_index=0, content_index=0 }) + "\r\n\r\n";
        }

        static string ResponseEvent(object frame)
        {
            return "data: "+new JavaScriptSerializer().Serialize(frame)+"\n\n";
        }

        static object MessageOutput(params string[] parts)
        {
            return new { type="message", role="assistant", status="completed",
                content=Array.ConvertAll(parts,s=>new { type="output_text", text=s }) };
        }

        static string CompletedOutput(params object[] items)
        {
            return ResponseEvent(new { type="response.completed",response=new { status="completed", output=items } });
        }

        static void TestResponsesCompletesOnlyTheMissingSuffixOnce()
        {
            const string full="先提交的文件先打印。";
            string done=ResponseEvent(new { type="response.output_text.done", text=full, output_index=0,content_index=0 });
            string completed=CompletedOutput(MessageOutput(full));
            foreach (var end in new[]{done+ResponseEnd,completed,done+done+completed})
            foreach (var prefix in new[]{"","先提交",full})
            {
                var http=new EndpointStub { Reply=n=>StreamResult((prefix=="" ? "" : ResponseDelta(prefix))+end) };
                using (var chat=new Chat(http))
                {
                    var shown=new List<string>();
                    Equal(full,Send(chat,Responses(),new Conversation(SampleUri),"解释队列",shown.Add));
                    Equal(full,string.Concat(shown));
                    Equal(prefix.Length>0 && prefix!=full ? 2 : 1,shown.Count);
                    if (prefix.Length>0) Equal(prefix,shown[0]);
                }
            }
        }

        static void TestResponsesFinalOutputUsesAssistantTextAndOriginalIndexes()
        {
            var hidden=new[] { new { type="output_text",text="无关字段" } };
            string end=CompletedOutput(new { type="reasoning",content=hidden },new { type="message",role="user",content=hidden },
                MessageOutput("先进","先出"),new { type="function_call",content="忽略工具输出" },MessageOutput("。"));
            string start=ResponseEvent(new { type="response.output_text.delta",output_index=2,content_index=0,delta="先进" })+
                ResponseEvent(new { type="response.output_text.delta",output_index=2,content_index=1,delta="先" });
            foreach (string prefix in new[]{"",start})
            using (var chat=new Chat(new EndpointStub { Reply=n=>StreamResult(prefix+end) }))
            {
                var shown=new StringBuilder();
                Equal("先进先出。",Send(chat,Responses(),new Conversation(SampleUri),"解释队列",s=>shown.Append(s)));
                Equal("先进先出。",shown.ToString());
            }
        }

        static void TestResponsesDoesNotAssignMissingIndexesToAReasoningItem()
        {
            const string full="先看队首。";
            string start=ResponseEvent(new { type="response.output_text.delta",delta="先看" });
            string done=ResponseEvent(new { type="response.output_text.done",text=full });
            string end=CompletedOutput(new { type="reasoning",summary="内部说明" },MessageOutput(full));
            string indexed=ResponseEvent(new { type="response.output_text.delta",output_index=1,content_index=0,delta="先看" });
            foreach (string data in new[]{start+end,start+done+end,indexed+done+end,indexed+done+ResponseEnd,start+done+ResponseEnd})
            using (var chat=new Chat(new EndpointStub { Reply=n=>StreamResult(data) }))
            {
                var shown=new StringBuilder();
                Equal(full,Send(chat,Responses(),new Conversation(SampleUri),"说明",s=>shown.Append(s)));
                Equal(full,shown.ToString());
            }
        }

        static void TestResponsesDoesNotCommitContradictoryOrFailedFinalText()
        {
            var http=new EndpointStub();
            string done=ResponseEvent(new { type="response.output_text.done", text="AB完整", output_index=0, content_index=0 });
            using (var chat=new Chat(http))
            {
                foreach (var end in new[]{done,done+"data: [DONE]\n\n",done+ResponseEvent(new { type="response.failed" }),
                    done+ResponseEvent(new { type="response.incomplete" }),done+ResponseEnd.Replace("\"completed\"","\"failed\""),
                    done+CompletedOutput(MessageOutput("AB不同")),CompletedOutput(MessageOutput("不同")),
                    CompletedOutput(MessageOutput("A","BC")),CompletedOutput(new { type="message",role="assistant",status="incomplete",
                        content=new[]{ new { type="output_text",text="AB半句" } } })})
                {
                    var shown=new StringBuilder();
                    http.Reply=n=>StreamResult(ResponseDelta("AB")+end);
                    Throws<ChatError>(()=>Send(chat,Responses(),new Conversation(SampleUri),"解释队列",s=>shown.Append(s)));
                    Equal("AB",shown.ToString());
                }
                http.Reply=n=>StreamResult(ResponseDelta("A")+ResponseEvent(new { type="response.output_text.delta",
                    output_index=0,content_index=1,delta="B" })+CompletedOutput(MessageOutput("AX","B")));
                var visible=new StringBuilder();
                Throws<ChatError>(()=>Send(chat,Responses(),new Conversation(SampleUri),"解释队列",s=>visible.Append(s)));
                Equal("AB",visible.ToString());
            }
        }

        static void TestResponsesCompletedRefusalAndLongTailRespectStreamBounds()
        {
            string first=ResponseEvent(new { type="response.refusal.delta",delta="无法回答",output_index=0,content_index=0 });
            var refusal=new { type="message", role="assistant", content=new[]{new { type="refusal",refusal="无法回答" }} };
            var http=new EndpointStub { Reply=n=>StreamResult(first+CompletedOutput(refusal)) };
            using (var chat=new Chat(http))
            {
                var shown=new StringBuilder();
                Equal("无法回答",Send(chat,Responses(),new Conversation(SampleUri),"问题",s=>shown.Append(s)));
                Equal("无法回答",shown.ToString());
                shown.Clear();
                string prefix=new string('答',39999);
                http.Reply=n=>StreamResult(ResponseDelta("答")+CompletedOutput(MessageOutput(prefix+"📄结尾")));
                Throws<ChatError>(()=>Send(chat,Responses(),new Conversation(SampleUri),"问题",s=>shown.Append(s)));
                Equal(prefix,shown.ToString());
            }
        }

        static void TestResponsesExplicitEmptyOutputRejectsThePartialTurn()
        {
            foreach (string first in new[]{ResponseDelta("前半句"),ResponseEvent(new { type="response.output_text.done",text="前半句" })})
            {
                var http=new EndpointStub { Reply=n=>StreamResult(n==1 ? first+CompletedOutput() : ResponseDelta("另一问")+ResponseEnd) };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Responses(),chat,()=>{});
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new System.Drawing.Bitmap(24,20),"原问题");
                        PumpUntil(()=>Field<System.Windows.Controls.CheckBox>(w,"Web").IsEnabled);
                        Equal("回答中断",Field<System.Windows.Controls.TextBlock>(w,"Status").Text);
                        Field<System.Windows.Controls.TextBox>(w,"Question").Text="换个问题";
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(false,http.Request.Contains("前半句") || http.Request.Contains("原问题"));
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestResponsesChecksRefusalTextAgainstTheFinalMessage()
        {
            string prefix=ResponseEvent(new { type="response.refusal.delta",delta="无法",output_index=0,content_index=0 });
            string done=ResponseEvent(new { type="response.refusal.done",refusal="无法回答",output_index=0,content_index=0 });
            string completed=CompletedOutput(new { type="message",role="assistant",content=new[]{ new { type="refusal",refusal="无法回答" } } });
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            {
                foreach (string body in new[]{prefix+completed,completed,done+ResponseEnd,prefix+done+completed})
                {
                    http.Reply=n=>StreamResult(body);
                    var shown=new StringBuilder();
                    Equal("无法回答",Send(chat,Responses(),new Conversation(SampleUri),"问题",s=>shown.Append(s)));
                    Equal("无法回答",shown.ToString());
                }
                foreach (string end in new[]{completed.Replace("无法回答","另一段"),CompletedOutput(MessageOutput("无法回答")),CompletedOutput()})
                {
                    http.Reply=n=>StreamResult(prefix+end);
                    var shown=new StringBuilder();
                    Throws<ChatError>(()=>Send(chat,Responses(),new Conversation(SampleUri),"问题",s=>shown.Append(s)));
                    Equal("无法",shown.ToString());
                }
            }
        }

        static void TestResponsesFinalOnlyTextStillUsesTheCheckedSearchPath()
        {
            var feed = new FeedStub();
            var http = new EndpointStub { Reply=n=>StreamResult(n==1 ? ResponseDelta("<sea")+
                CompletedOutput(MessageOutput("<search>Python release</search>")) : CompletedOutput(MessageOutput("已查证 [1]"))) };
            using (var chat=new Chat(http,feed))
            {
                var shown=new StringBuilder();
                string answer=chat.SendAsync(Responses(),new Conversation(SampleUri),"联网查一下 Python",s=>shown.Append(s),
                    CancellationToken.None,new SearchTurn(true)).GetAwaiter().GetResult();
                Equal("已查证 [1]",answer);
                Equal(answer,shown.ToString());
                Equal(1,feed.Calls);
                Equal(2,http.Calls);
            }
        }

        static void TestResponsesStream()
        {
            string data = "data: {\"type\":\"response.reasoning_summary_text.delta\",\"delta\":\"ignore\"}\n\n" +
                ResponseDelta("先进") + ResponseDelta("先出") +
                "data: {\"type\":\"response.output_text.done\",\"text\":\"先进先出\"}\n\n" + ResponseEnd;
            var http = new EndpointStub { Reply = n => StreamResult(data) };
            var convo = new Conversation(SampleUri);
            using (var chat = new Chat(http))
            {
                var chunks = new List<string>();
                string answer = Send(chat,Responses(),convo,"说明 FIFO",chunks.Add);
                Equal("先进先出",answer);
                Equal(2,chunks.Count);
                Equal("先进",chunks[0]);
                Equal(Service+"/responses",http.Address);
                Equal("Bearer "+Fake,http.Auth);
                var body = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(http.Request);
                Equal("demo-vision",body["model"]);
                Equal(true,body["stream"]);
                Equal(false,body["store"]);
                Equal(true,body.ContainsKey("input"));
                foreach (string key in new[] { "messages", "reasoning", "reasoning_effort", "thinking" })
                    Equal(false,body.ContainsKey(key));
                foreach (string token in new[] { "\"type\":\"input_text\"", "\"type\":\"input_image\"", "\"image_url\":\""+SampleUri+"\"", "说明 FIFO" })
                    Equal(true,http.Request.Contains(token));

                convo.Remember("说明 FIFO",answer);
                for (int i=0;i<5;i++) convo.Remember("prev-"+i,"reply-"+i);
                Send(chat,Responses(true),convo,"用排队举例",s=>{});
                body = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(http.Request);
                Equal("high",((Dictionary<string,object>)body["reasoning"])["effort"]);
                Equal(false,body.ContainsKey("thinking") || body.ContainsKey("reasoning_effort"));
                foreach (string token in new[] { SampleUri, "说明 FIFO", "先进先出", "prev-2", "reply-4", "用排队举例" })
                    Equal(2,http.Request.Split(new[]{token},StringSplitOptions.None).Length);
                Equal(false,http.Request.Contains("prev-1"));
            }
        }

        static void TestResponsesRejectsFailedTruncatedOrEmptyStreams()
        {
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            {
                foreach (var ending in new[] { "", "data: [DONE]\n\n", "data: {\"type\":\"response.incomplete\"}\n\n"+ResponseEnd,
                    "data: {\"type\":\"response.failed\"}\n\n"+ResponseEnd, "data: {\"type\":\"error\",\"message\":\"hidden\"}\n\n"+ResponseEnd,
                    ResponseEnd.Replace("\"completed\"","\"incomplete\"") })
                {
                    http.Reply = n => StreamResult(ResponseDelta("partial")+ending);
                    Throws<ChatError>(()=>Send(chat,Responses(),new Conversation(SampleUri),"q",s=>{}));
                }
                http.Reply = n => StreamResult(ResponseEnd);
                Throws<ChatError>(()=>Send(chat,Responses(),new Conversation(SampleUri),"q",s=>{}));
            }
        }

        static void TestResponsesSearch()
        {
            var feed = new FeedStub();
            var http = new EndpointStub { Reply = n => StreamResult((n == 1 ?
                ResponseDelta("<sea")+ResponseDelta("rch>Python release</search>") : ResponseDelta("已核实 [1]")) + ResponseEnd) };
            using (var chat = new Chat(http,feed))
            {
                var shown = new StringBuilder();
                var answer = chat.SendAsync(Responses(),new Conversation(SampleUri),"查最新版本",s=>shown.Append(s),
                    CancellationToken.None,new SearchTurn(true)).GetAwaiter().GetResult();
                Equal("已核实 [1]",answer);
                Equal(answer,shown.ToString());
                Equal(1,feed.Calls);
                Equal(false,feed.PrivateHeaders);
                Equal(2,http.Calls);
                Equal(Service+"/responses",http.Address);
                Equal(true,http.Request.Contains("3.14.1"));
                Equal(true,http.Request.Contains("input_image"));
            }
        }
    }
}
