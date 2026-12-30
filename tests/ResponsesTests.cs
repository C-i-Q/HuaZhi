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
