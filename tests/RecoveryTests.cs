using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace HuaZhi
{
    static partial class Checks
    {
        sealed class BrokenConnection : MemoryStream
        {
            public BrokenConnection(string first) : base(Encoding.UTF8.GetBytes(first)) {}
            public override Task<int> ReadAsync(byte[] data,int offset,int length,CancellationToken cancel)
            {
                if (Position==Length) throw new IOException("private diagnostic data");
                return base.ReadAsync(data,offset,length,cancel);
            }
        }

        static HttpResponseMessage BrokenReply(string first)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(new BrokenConnection(first)) };
        }

        static void TestInterruptedNetworkShowsWhatArrivedBeforeDisconnect()
        {
            var http=new EndpointStub { Reply=n=>BrokenReply(n==1 ? "" : ResponseDelta("打印的前半段")) };
            using (var chat=new Chat(http))
            {
                foreach (bool partial in new[]{false,true})
                {
                    var shown=new StringBuilder();
                    try { Send(chat,Responses(),new Conversation(SampleUri),"问题",s=>shown.Append(s)); throw new Exception(); }
                    catch (ChatError e)
                    {
                        Equal(true,e.Message.Contains("网络") || e.Message.Contains("连接"));
                        Equal(false,e.Message.Contains("private diagnostic"));
                        Equal(partial,e.Message.Contains("不完整"));
                        Equal(partial ? "打印的前半段" : "",shown.ToString());
                    }
                }
                Equal(2,http.Calls);
            }
        }

        static void TestRecoveredFinalTextMatchesTheWindowCopyAndNextQuestion()
        {
            const string full="队首任务先打印。";
            var http=new EndpointStub { Reply=n=>StreamResult(n==1 ? ResponseDelta("队首")+CompletedOutput(MessageOutput(full)) :
                ResponseDelta("接下来处理第二个。")+ResponseEnd) };
            using (var chat=new Chat(http))
            {
                string copied=null;
                var panel=new AnswerWindow(Responses(),chat,()=>{},copyText:text=>copied=text);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(31,24));
                    WaitForAnswer(w);
                    Equal(full,TranscriptText(w).Trim());
                    Click(w,"Copy");
                    Equal(full,copied);
                    Field<TextBox>(w,"Question").Text="然后呢？";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Equal(2,http.Request.Split(new[]{full},StringSplitOptions.None).Length);
                }
                finally { w.Close(); }
            }
        }

        static void TestInterruptedFirstAnswerCanBeRewordedOnSameImage()
        {
            foreach (var options in new[]{Config(),Responses()})
            {
                bool responses=options.Format==ApiFormat.Responses;
                var http=new EndpointStub { Reply=n=>n==1 ? (responses ? StreamResult(ResponseDelta("残缺内容")) :
                    StreamResult("data: {\"choices\":[{\"delta\":{\"content\":\"残缺内容\"},\"finish_reason\":\"length\"}]}\n\n")) :
                    (responses ? StreamResult(ResponseDelta("新的解释")+ResponseEnd) : Chunks("新的解释")) };
                using (var chat=new Chat(http))
                using (var image=new Bitmap(67,41))
                {
                    string copied=null;
                    var panel=new AnswerWindow(options,chat,()=>{},copyText:text=>copied=text);
                    var w=panel.View;
                    var input=Field<TextBox>(w,"Question");
                    try
                    {
                        image.SetPixel(13,20,Color.Coral);
                        string original=RegionMath.Encode(image);
                        panel.Begin(image,"原来的问题");
                        PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                        Equal(true,TranscriptText(w).Contains("残缺内容"));
                        Equal(true,input.IsEnabled);
                        Equal("原来的问题",input.Text);
                        Equal(true,Field<TextBlock>(w,"CopyText").Text.Contains("片段"));
                        Click(w,"Copy");
                        Equal("残缺内容",copied);
                        input.Text="换个角度，只说第一步";
                        Equal(true,Field<Button>(w,"Send").IsEnabled);
                        Equal(1,http.Calls);
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(2,http.Calls);
                        Equal(2,http.Request.Split(new[]{original},StringSplitOptions.None).Length);
                        Equal(true,http.Request.Contains("换个角度，只说第一步"));
                        Equal(false,http.Request.Contains("原来的问题") || http.Request.Contains("残缺内容"));
                        Equal(false,TranscriptText(w).Contains("残缺内容"));
                        Equal("复制回答",Field<TextBlock>(w,"CopyText").Text);
                        Equal("",input.Text);
                        input.Text="继续";
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(true,http.Request.Contains("换个角度，只说第一步") && http.Request.Contains("新的解释"));
                        Equal(false,http.Request.Contains("原来的问题") || http.Request.Contains("残缺内容"));
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestInterruptedRetryPreservesRealDraftButClearsAutomaticPrefill()
        {
            foreach (string initial in new[]{Conversation.Intro,"未完成的第一问"})
            foreach (bool edit in new[]{false,true})
            {
                var http=new EndpointStub { Reply=n=>n==1 ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Chunks("现在已完成") };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Config(),chat,()=>{});
                    var w=panel.View;
                    var input=Field<TextBox>(w,"Question");
                    try
                    {
                        panel.Begin(new Bitmap(27,34),initial);
                        PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                        string sent=http.Request;
                        Equal(true,input.IsEnabled);
                        Equal(initial==Conversation.Intro ? "" : initial,input.Text);
                        Equal(initial!=Conversation.Intro,Field<Button>(w,"Send").IsEnabled);
                        if (edit) input.Text="改写的草稿";
                        Click(w,"Action");
                        WaitForAnswer(w);
                        Equal(sent,http.Request);
                        Equal(2,http.Calls);
                        Equal(edit ? "改写的草稿" : "",input.Text);
                    }
                    finally { w.Close(); }
                    Equal("",input.Text);
                }
            }
        }

        static void TestInterruptedStopDoubleClickCannotRestartGeneration()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("前半句"),ResponseEnd))
            {
                var http=new EndpointStub { Reply=n=>n==1 ? StreamReply(stream) : StreamResult(ResponseDelta("改问完成")+ResponseEnd) };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Responses(),chat,()=>{});
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(42,23));
                        PumpUntil(()=>TranscriptText(w).Contains("前半句"));
                        Field<TextBox>(w,"Question").Text="新问题";
                        QuickMouseClick(w,"Action",1);
                        QuickMouseClick(w,"Action",2);
                        Equal("已停止",Field<TextBlock>(w,"Status").Text);
                        Equal(true,Field<TextBlock>(w,"Error").Text.Contains("不完整"));
                        Equal(true,TranscriptText(w).Contains("前半句"));
                        Equal(1,http.Calls);
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(true,http.Request.Contains("新问题"));
                        Equal(false,http.Request.Contains("前半句"));
                        Equal(2,http.Calls);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestInterruptedDuringImagePreparationCanImmediatelyAskAgain()
        {
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            using (var cut=new Bitmap(128,48))
            {
                cut.SetPixel(0,0,Color.Green);
                string encoded=RegionMath.Encode(cut);
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(cut,"先前的问题");
                    // Don't dispatch the worker's first callback before the user stops.
                    Click(w,"Action");
                    Equal("已停止",Field<TextBlock>(w,"Status").Text);
                    Equal(Visibility.Visible,Field<Button>(w,"Action").Visibility);
                    var input=Field<TextBox>(w,"Question");
                    Equal(true,input.IsEnabled);
                    input.Text="改问打印顺序";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Equal(2,http.Request.Split(new[]{encoded},StringSplitOptions.None).Length);
                    Equal(true,http.Request.Contains("改问打印顺序"));
                    Equal(false,http.Request.Contains("先前的问题") || TranscriptText(w).Contains("先前的问题"));
                }
                finally { w.Close(); }
            }
        }

        static void TestBrokenBitmapRequiresReselectionWithoutAnyUpload()
        {
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    var cut=new Bitmap(34,24);
                    cut.Dispose();
                    panel.Begin(cut,"不可用图片");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    Equal(Visibility.Collapsed,Field<Button>(w,"Action").Visibility);
                    Equal(Visibility.Visible,Field<Button>(w,"Reselect").Visibility);
                    Equal(false,Field<TextBox>(w,"Question").IsEnabled);
                    Equal(0,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestInterruptedWebSummaryShowsCheckedSourcesWithoutCommitting()
        {
            var http=new EndpointStub { Reply=n=>n==1 ? Chunks("<search>Python release</search>") :
                n==2 ? BrokenReply("data: {\"choices\":[{\"delta\":{\"content\":\"未总结完\"}}]}\n\n") : Chunks("直接解释") };
            var feed=new FeedStub();
            using (var chat=new Chat(http,feed))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,26),"请查一下 Python 版本");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    var sources=Field<Button>(w,"Sources");
                    Equal(Visibility.Visible,sources.Visibility);
                    Equal(2,sources.ContextMenu.Items.Count);
                    Equal(false,Field<TextBlock>(w,"Status").Text=="已联网");
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("来源"));
                    Field<CheckBox>(w,"Web").IsChecked=false;
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Equal(3,http.Calls);
                    Equal(1,feed.Calls);
                    Equal(null,sources.ContextMenu);
                    Equal(false,TranscriptText(w).Contains("未总结完") || TranscriptText(w).Contains("来源 2"));
                    Equal(false,http.Request.Contains("未总结完") || http.Request.Contains("3.14.1"));
                }
                finally { w.Close(); }
            }
        }
    }
}
