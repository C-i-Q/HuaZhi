using System;
using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Point = System.Windows.Point;

namespace HuaZhi
{
    static partial class Checks
    {
        // The input also works while streaming. Wait for a committed answer, not an editable box.
        static void WaitForAnswer(Window w)
        {
            PumpUntil(()=>Field<Button>(w,"Action").Visibility==Visibility.Collapsed &&
                Field<Button>(w,"Reselect").Visibility==Visibility.Visible && Field<CheckBox>(w,"Web").IsEnabled);
            Equal(Visibility.Collapsed,Field<TextBlock>(w,"Error").Visibility);
            Equal(true,Field<TextBox>(w,"Question").IsEnabled);
        }

        static void TestQuickActionsSendOneContextualFollowUpWithoutDraft()
        {
            foreach (var options in new[] { Config(), Responses() })
            {
                var http=new EndpointStub();
                if (options.Format==ApiFormat.Responses) http.Reply=n=>StreamResult(ResponseDelta("本例先弹出 10。")+ResponseEnd);
                else http.Reply=n=>Chunks("本例先弹出 10。");
                using (var chat=new Chat(http))
                using (var cut=new Bitmap(52,32))
                {
                    string original=RegionMath.Encode(cut);
                    var panel=new AnswerWindow(options,chat,()=>{});
                    var w=panel.View;
                    var input=Field<TextBox>(w,"Question");
                    try
                    {
                        panel.Begin(cut,"队列里最先取出什么？");
                        WaitForAnswer(w);
                        const string draft="还没决定要不要发的内容";
                        input.Text=draft;
                        int count=1;
                        foreach (var action in new[]{"Detailed","Example"})
                        {
                            var button=Field<Button>(w,action);
                            Equal(true,button!=null && button.IsEnabled && button.Visibility==Visibility.Visible);
                            Click(w,action);
                            Click(w,action);
                            Equal(false,Field<Button>(w,"Send").IsEnabled);
                            Equal(draft,input.Text);
                            WaitForAnswer(w);
                            Equal(++count,http.Calls);
                            Equal(false,http.Request.Contains(draft));
                            Equal(2,http.Request.Split(new[]{original},StringSplitOptions.None).Length);
                            Equal(true,http.Request.Contains("队列里最先取出什么？") && http.Request.Contains("本例先弹出 10。"));
                            var body=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(http.Request);
                            var messages=(object[])body[options.Format==ApiFormat.Responses?"input":"messages"];
                            var last=(Dictionary<string,object>)messages[messages.Length-1];
                            string text=(string)last["content"];
                            Equal(true,text.Contains(action=="Detailed"?"详细解释":"例子"));
                            Equal(draft,input.Text);
                        }
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(4,http.Calls);
                        Equal(true,http.Request.Contains(draft));
                        Equal("",input.Text);
                    }
                    finally { w.Close(); }
                }
            }
        }

        // Reproduce both parts of a WPF double click without moving the system pointer.
        static void QuickMouseClick(Window w,string action,int clicks)
        {
            var args=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left) {
                RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent
            };
            typeof(MouseButtonEventArgs).GetProperty("ClickCount").SetValue(args,clicks,null);
            Field<Button>(w,action).RaiseEvent(args);
            if (!args.Handled) Click(w,action);
        }

        static void TestQuickDoubleClickNeverRepeatsAfterFastReply()
        {
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(40,30));
                    WaitForAnswer(w);
                    int expected=1;
                    foreach (string action in new[]{"Detailed","Example"})
                    {
                        QuickMouseClick(w,action,1);
                        WaitForAnswer(w);
                        Equal(++expected,http.Calls);
                        QuickMouseClick(w,action,2);
                        WaitForAnswer(w);
                        Equal(expected,http.Calls);
                        QuickMouseClick(w,action,1);
                        WaitForAnswer(w);
                        Equal(++expected,http.Calls);
                    }
                }
                finally { w.Close(); }
            }
        }

        static void TestDraftSurvivesStopAndRetryAndIsNeverQueued()
        {
            var slow=new PendingRead();
            var http=new EndpointStub { Reply=n=>n==1 ? new HttpResponseMessage(HttpStatusCode.OK) {
                Content=new StreamContent(slow) } : Chunks("完成。") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                var input=Field<TextBox>(w,"Question");
                try
                {
                    panel.Begin(new Bitmap(40,30),"最初的问题");
                    PumpUntil(()=>slow.Started.IsSet);
                    Equal(true,input.IsEnabled);
                    input.Text="暂存的追问";
                    Click(w,"Send");
                    Equal(false,Field<Button>(w,"Send").IsEnabled);
                    Equal(1,http.Calls);
                    Click(w,"Action");
                    Equal("已停止",Field<TextBlock>(w,"Status").Text);
                    Equal(true,input.IsEnabled && Field<Button>(w,"Send").IsEnabled);
                    Equal(1,http.Calls); // An explicit edit is allowed; nothing was queued.
                    Equal("暂存的追问",input.Text);
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Equal(2,http.Calls);
                    Equal("暂存的追问",input.Text);
                    Equal(true,Field<Button>(w,"Send").IsEnabled);
                    Equal(true,http.Request.Contains("最初的问题") && !http.Request.Contains(input.Text));
                }
                finally { w.Close(); }
                Equal("",input.Text);
            }
        }

        static void TestFailedQuickActionCanRetryTheSameQuestion()
        {
            var http=new EndpointStub {Reply=n=>n==2 ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Chunks("成功。")};
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(40,30));
                    WaitForAnswer(w);
                    Equal(true,w.FindName("Example")!=null);
                    Click(w,"Example");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    var sent=http.Request;
                    Equal(2,http.Calls);
                    Click(w,"Detailed");
                    Equal(Visibility.Visible,Field<Button>(w,"Action").Visibility);
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Equal(3,http.Calls);
                    Equal(sent,http.Request);
                }
                finally { w.Close(); }
            }
        }

        static void TestNarrowAnswerWithSourcesAndBothQuickActions()
        {
            var http=new EndpointStub {Reply=n=>n==1 ? Chunks("<search>Python release</search>") : Chunks("发布页 [1]")};
            using (var chat=new Chat(http,new FeedStub()))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,30),"请联网查一下发布页");
                    WaitForAnswer(w);
                    foreach (int width in new[]{464,338,400,620})
                    {
                        var root=Layout(w,width,333);
                        double previous=0;
                        foreach (string id in new[]{"Detailed","Example","Copy","Reselect"})
                        {
                            var button=Field<Button>(w,id);
                            Equal(true,button!=null && button.Visibility==Visibility.Visible && button.ActualWidth>=28);
                            double left=button.TranslatePoint(new Point(),root).X;
                            // At 150% DPI neighboring edges can differ by a floating-point rounding error.
                            Equal(true,left+0.001>=previous && left+button.ActualWidth <= width-7);
                            previous=left+button.ActualWidth;
                        }
                        var sources=Field<Button>(w,"Sources");
                        Equal(true,sources.ActualWidth>=44 && sources.Visibility==Visibility.Visible);
                        var status=Field<TextBlock>(w,"Status");
                        var full=new TextBlock { Text=status.Text, FontSize=status.FontSize, FontFamily=status.FontFamily };
                        full.Measure(new System.Windows.Size(double.PositiveInfinity,double.PositiveInfinity));
                        Equal("已联网",status.Text);
                        Equal(true,status.ActualWidth+1>=full.DesiredSize.Width);
                        Equal(true,Field<RichTextBox>(w,"Output").ActualHeight>=90);
                    }
                    Field<CheckBox>(w,"Web").IsChecked=false;
                    Click(w,"Detailed");
                    WaitForAnswer(w);
                    Equal(null,Field<Button>(w,"Sources").ContextMenu);
                    Equal(false,http.Request.Contains("<search>"));
                }
                finally { w.Close(); }
            }
        }
    }
}
