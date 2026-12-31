using System;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HuaZhi
{
    static partial class Checks
    {
        static HttpResponseMessage StreamReply(PausedAnswerStream stream)
        {
            return new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(stream) };
        }

        static void TestBurstCoalescesSmallDeltasAndCopiesTheLastOneInOrder()
        {
            const string unit="先到先印";
            string middle=string.Concat(Enumerable.Repeat(unit,1000));
            string frames=string.Concat(Enumerable.Repeat(string.Concat(unit.Select(c=>ResponseDelta(c.ToString()))),1000));
            using (var stream=new PausedAnswerStream(ResponseDelta("队列："),frames,ResponseDelta("。")+ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>StreamReply(stream) }))
            {
                string copied=null;
                var panel=new AnswerWindow(Responses(),chat,()=>{},copyText:s=>copied=s);
                var w=panel.View;
                try
                {
                    var output=Field<RichTextBox>(w,"Output");
                    panel.Begin(new Bitmap(32,24));
                    stream.WaitForPause();
                    // A lone first word must already be visible, even before a second piece arrives.
                    w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                    Equal("队列：",TranscriptText(w).Trim());
                    int changes=0;
                    output.TextChanged+=delegate { changes++; };
                    stream.Resume();
                    stream.WaitForPause(1);
                    PumpUntil(()=>TranscriptText(w).Trim().Length==4003);
                    Equal("队列："+middle,TranscriptText(w).Trim());
                    Click(w,"Copy");
                    Equal("队列："+middle,copied);
                    Console.WriteLine("4,000 pending deltas: document changes = {0}",changes);
                    Equal(true,changes>0 && changes<100);
                    stream.Resume(1);
                    WaitForAnswer(w);
                    Equal("复制回答",Field<TextBlock>(w,"CopyText").Text);
                    Click(w,"Copy");
                    Equal("队列："+middle+"。",copied);
                    Equal(copied,TranscriptText(w).Trim());
                }
                finally { w.Close(); }
            }
        }

        static void TestBurstStopKeepsAcceptedTextAndDropsLateDeliveryAfterRetry()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("前文"),ResponseDelta("已收到"),ResponseDelta("迟到")+ResponseEnd))
            {
                var http=new EndpointStub { Reply=n=>n==1 ? StreamReply(stream) : StreamResult(ResponseDelta("新的回答")+ResponseEnd) };
                using (var chat=new Chat(http))
                {
                    string copied=null;
                    var panel=new AnswerWindow(Responses(),chat,()=>{},copyText:s=>copied=s);
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(32,24));
                        PumpUntil(()=>TranscriptText(w).Contains("前文"));
                        stream.Resume();
                        stream.WaitForPause(1); // Stop while the UI still has the second group pending.
                        Click(w,"Action");
                        Click(w,"Copy");
                        Equal("前文已收到",copied);
                        Equal("已停止",Field<TextBlock>(w,"Status").Text);
                        Click(w,"Action");
                        WaitForAnswer(w);
                        w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                        Equal("新的回答",TranscriptText(w).Trim());
                        Equal(false,http.Request.Contains("前文") || http.Request.Contains("已收到"));
                        Equal(2,http.Calls);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestBurstCloseBeforeDeliveryReleasesText()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("旧选区"),ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>StreamReply(stream) }))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                panel.Begin(new Bitmap(35,28));
                stream.WaitForPause();
                w.Close();
                w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                Equal("",TranscriptText(w).Trim());
                Equal(false,Field<Button>(w,"Copy").IsEnabled);
            }
        }

        static void TestCloseWhileSecondBatchIsQueuedReleasesTheTranscript()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("已显示"),ResponseDelta("待显示"),ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>StreamReply(stream) }))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                panel.Begin(new Bitmap(35,28));
                PumpUntil(()=>TranscriptText(w).Contains("已显示"));
                stream.Resume();
                stream.WaitForPause(1);
                Equal("已显示",TranscriptText(w).Trim());
                w.Close();
                // Use the same dispatcher and a later timer as a barrier for any leaked tick.
                var barrier=new DispatcherTimer(DispatcherPriority.ContextIdle,w.Dispatcher) { Interval=TimeSpan.FromMilliseconds(40) };
                barrier.Tick+=delegate { barrier.Stop(); };
                barrier.Start();
                PumpUntil(()=>!barrier.IsEnabled);
                Equal("",TranscriptText(w).Trim());
            }
        }
    }
}
