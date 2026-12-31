using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Bitmap = System.Drawing.Bitmap;

namespace HuaZhi
{
    static partial class Checks
    {
        // Test discovery reflects over Checks before the cold tray probe. A WPF type
        // constraint here would load PresentationFramework even for that non-UI probe.
        static T FindVisual<T>(DependencyObject root, Predicate<T> match) where T:class
        {
            var here=root as T;
            if (here!=null && match(here)) return here;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            {
                var child=FindVisual<T>(VisualTreeHelper.GetChild(root,i),match);
                if (child!=null) return child;
            }
            return null;
        }

        static void TestNarrowReaderHasSlimUsableScrollbarAndPageCommands()
        {
            using (var chat=new Chat(new EndpointStub { Reply=n=>Chunks(string.Concat(Enumerable.Repeat("按提交顺序依次打印。\n",45))) }))
            {
                var answer=new AnswerWindow(Config(),chat,()=>{});
                var w=answer.View;
                try
                {
                    answer.Begin(new Bitmap(35,24));
                    WaitForAnswer(w);
                    Layout(w,338,333);
                    var output=Field<RichTextBox>(w,"Output");
                    var bar=FindVisual<ScrollBar>(output,b=>b.Orientation==Orientation.Vertical && b.ActualHeight>0);
                    Equal(true,bar!=null && bar.ActualWidth>=10 && bar.ActualWidth<=14);
                    var thumb=FindVisual<Thumb>(bar,t=>t.ActualHeight>0);
                    Equal(true,thumb!=null && thumb.ActualWidth>=10);
                    var page=FindVisual<RepeatButton>(bar,b=>b.Command==ScrollBar.PageDownCommand && b.ActualHeight>0);
                    Equal(true,page!=null && !page.Focusable);
                    ScrollBar.PageDownCommand.Execute(null,bar);
                    Layout(w,338,333);
                    Equal(true,output.VerticalOffset>0);
                    ScrollBar.PageUpCommand.Execute(null,bar);
                    Layout(w,338,333);
                    Equal(true,output.VerticalOffset<1);
                }
                finally { w.Close(); }
            }
        }

        static void TestAnswerStatusDistinguishesStopErrorAndSuccess()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("第一段"),ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>n==1 ? StreamReply(stream) :
                n==2 ? BrokenReply(ResponseDelta("未完成的段落")) : StreamResult(ResponseDelta("完整解释")+ResponseEnd) }))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                var status=Field<TextBlock>(w,"Status");
                try
                {
                    panel.Begin(new Bitmap(42,28));
                    PumpUntil(()=>TranscriptText(w).Contains("第一段"));
                    Layout(w,344,333);
                    var active=((SolidColorBrush)status.Foreground).Color;
                    Click(w,"Action");
                    Layout(w,344,333);
                    var stopped=((SolidColorBrush)status.Foreground).Color;
                    Equal("已停止",status.Text);
                    Click(w,"Action");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    Layout(w,344,333);
                    var failed=((SolidColorBrush)status.Foreground).Color;
                    Equal(true,status.Text.Contains("中断"));
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Layout(w,344,333);
                    var done=((SolidColorBrush)status.Foreground).Color;
                    Equal(4,new[]{active,stopped,failed,done}.Distinct().Count());
                    Equal("已回答",status.Text);
                }
                finally { w.Close(); }
            }
        }

        static void TestPictureDragHintsAndPinActionDescribeBothWindows()
        {
            var q=new QuestionWindow(new Bitmap(48,28),(cut,prompt,image,web)=>cut.Dispose());
            using (var chat=new Chat(new EndpointStub()))
            {
                var answer=new AnswerWindow(Config(),chat,()=>{});
                try
                {
                    foreach (var w in new[]{q.View,answer.View})
                    {
                        var drag=Field<FrameworkElement>(w,"DragBar");
                        Equal(Cursors.SizeAll,drag.Cursor);
                        Equal(true,Convert.ToString(drag.ToolTip).Contains("浮图"));
                    }
                    var pin=Field<Button>(answer.View,"Pin");
                    Click(answer.View,"Pin");
                    Equal(true,AutomationProperties.GetName(pin).Contains("取消"));
                    Click(answer.View,"Pin");
                    Equal(false,AutomationProperties.GetName(pin).Contains("取消"));
                }
                finally { q.View.Close(); answer.View.Close(); }
            }
        }

        static void TestLeadEmphasisKeepsMultiSentenceExplanationsAtBodySize()
        {
            var compact=RenderAnswerText("FIFO 就是先进先出。\n先交的报告先打印。");
            Equal(true,compact.Blocks.FirstBlock.FontSize>compact.Blocks.LastBlock.FontSize);
            var longLead=RenderAnswerText("先交十页报告，再交一页申请表。即使申请表更短，也要等报告打印完。\n这是先进先出。");
            Equal(longLead.Blocks.LastBlock.FontSize,longLead.Blocks.FirstBlock.FontSize);
            var explicitHeading=RenderAnswerText("### 输入。输出。\n说明");
            Equal(true,explicitHeading.Blocks.FirstBlock.FontSize>explicitHeading.Blocks.LastBlock.FontSize);
        }

        static void TestQuotedQuestionShowsTheExcerptSeparatelyFromTheWrittenPrompt()
        {
            using (var chat=new Chat(new EndpointStub { Reply=n=>Chunks(n==1 ? "打印队列" : "按顺序打印。") }))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(43,29));
                    WaitForAnswer(w);
                    AttachWords(w,"打印队列");
                    Field<TextBox>(w,"Question").Text="能先打短文件吗？";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Layout(w,338,388);
                    var section=(Section)Field<RichTextBox>(w,"Output").Document.Blocks.LastBlock;
                    var heading=section.Blocks.FirstBlock;
                    var text=AnswerRangeText(heading).Replace("\r\n","\n");
                    Equal(true,text.StartsWith("“打印队列”\n",StringComparison.Ordinal));
                    Equal(true,text.EndsWith("能先打短文件吗？",StringComparison.Ordinal));
                }
                finally { w.Close(); }
            }
        }

        static void TestMinimalWindowCanShowFullRetryAndNoDraftMessages()
        {
            var http=new EndpointStub { Reply=n=>new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(38,32));
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    foreach(int width in new[]{320,338,464})
                    {
                        var root=Layout(w,width,298);
                        var waiting=Field<TextBlock>(w,"Waiting");
                        var error=Field<TextBlock>(w,"Error");
                        double textBottom=waiting.TranslatePoint(new Point(0,waiting.ActualHeight),root).Y;
                        double errorTop=error.TranslatePoint(new Point(),root).Y;
                        Equal(true,waiting.ActualHeight>10 && textBottom<errorTop);
                        Equal(true,Field<Button>(w,"Action").ActualWidth>58);
                    }
                }
                finally { w.Close(); }
            }
        }

        static void TestNarrowHeaderKeepsStatusReadableWhenSourcesAndJumpAreVisible()
        {
            var http=new EndpointStub { Reply=n=>n==1 ? Chunks("<search>Python release</search>") : Chunks(string.Concat(Enumerable.Repeat("Python 版本信息。\n",15))) };
            using (var chat=new Chat(http,new FeedStub()))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(41,24));
                    WaitForAnswer(w);
                    foreach (int width in new[]{320,338,464,320})
                    {
                        Layout(w,width,298);
                        w.Dispatcher.Invoke(delegate{},DispatcherPriority.ApplicationIdle);
                        Layout(w,width,298);
                        Equal(Visibility.Visible,Field<Button>(w,"Latest").Visibility);
                        Equal(Visibility.Visible,Field<Button>(w,"Sources").Visibility);
                        var label=Field<TextBlock>(w,"Status");
                        var full=new TextBlock { Text=label.Text, FontSize=label.FontSize, FontFamily=label.FontFamily };
                        full.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        Equal(true,label.ActualWidth+1>=full.DesiredSize.Width);
                        if (width==464) Equal(Visibility.Visible,Field<TextBlock>(w,"Brand").Visibility);
                    }
                }
                finally { w.Close(); }
            }
        }

        static void TestCompactReaderHasRoomForSourcesRetryAndQuoteAtCommonScales()
        {
            foreach (double scale in new[]{1.0,1.25,1.5,1.75,2.0})
            {
                var http=new EndpointStub { Reply=n=>n==1 ? Chunks("查看 Python 的下载页。") :
                    n==2 ? Chunks("<search>Python release</search>") :
                    BrokenReply("data: {\"choices\":[{\"delta\":{\"content\":\"已核对部分内容。\"}}]}\n\n") };
                using (var chat=new Chat(http,new FeedStub()))
                {
                    var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                    var w=panel.View;
                    try
                    {
                        VisualTreeHelper.SetRootDpi(w,new DpiScale(scale,scale));
                        panel.Begin(new Bitmap(32,26));
                        WaitForAnswer(w);
                        AttachWords(w,"Python");
                        Field<TextBox>(w,"Question").Text="请查一下 Python 的官网";
                        Click(w,"Send");
                        PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                        var root=Layout(w,338,298);
                        w.Dispatcher.Invoke(delegate{},DispatcherPriority.ApplicationIdle);
                        Layout(w,338,298);
                        foreach (string id in new[]{"Action","Reselect","Copy","RemoveQuote","Sources","Send"})
                        {
                            var button=Field<Button>(w,id);
                            var corner=button.TranslatePoint(new Point(button.ActualWidth,button.ActualHeight),root);
                            Equal(true,button.Visibility==Visibility.Visible && button.ActualWidth>=24 && corner.X<334 && corner.Y<294);
                        }
                        Equal(true,Field<RichTextBox>(w,"Output").ActualHeight>=40);
                        var label=Field<TextBlock>(w,"Status");
                        var full=new TextBlock { Text=label.Text, FontSize=label.FontSize, FontFamily=label.FontFamily };
                        full.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                        Equal(true,label.ActualWidth+2>=full.DesiredSize.Width);
                    }
                    finally { w.Close(); }
                }
            }
        }
    }
}
