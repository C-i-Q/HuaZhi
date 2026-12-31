using System;
using System.Drawing;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Web.Script.Serialization;
using Point = System.Windows.Point;

namespace HuaZhi
{
    static partial class Checks
    {
        static Button QuoteButton(Window w)
        {
            var button=Field<Button>(w,"Quote");
            Equal(true,button!=null);
            return button;
        }

        static void AttachWords(Window w, string text)
        {
            SelectWords(w,text);
            Equal(Visibility.Visible,QuoteButton(w).Visibility);
            Click(w,"Quote");
            Equal(Visibility.Visible,Field<Border>(w,"QuoteDraft").Visibility);
            Equal(true,Field<RichTextBox>(w,"Output").Selection.IsEmpty);
        }

        static string DraftExcerpt(Window w)
        {
            // The preview can contain rich math spans, so read its displayed inlines.
            var preview=Field<TextBlock>(w,"QuotePreview");
            return new TextRange(preview.ContentStart,preview.ContentEnd).Text;
        }

        static string QuotedLiteral(string message)
        {
            return new JavaScriptSerializer().Deserialize<string>(message.Substring(message.LastIndexOf('\n')+1));
        }

        static void TestQuoteDraftOnlySendsExplicitlyAttachedWordsAndWrittenQuestion()
        {
            foreach (var options in new[]{Config(),Responses()})
            {
                const string words="打印\"调度\"";
                var http=new EndpointStub { Reply=n=>{
                    string answer=n==1 ? "旁边的文字。"+words+"，先来先服务。" : "后续的解释。";
                    return options.Format==ApiFormat.Responses ? StreamResult(ResponseDelta(answer)+ResponseEnd) : Chunks(answer);
                } };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(options,chat,()=>{});
                    var w=panel.View;
                    var input=Field<TextBox>(w,"Question");
                    try
                    {
                        panel.Begin(new Bitmap(35,21));
                        WaitForAnswer(w);
                        Equal(Visibility.Collapsed,QuoteButton(w).Visibility);
                        input.Text="这里能不能插队？";
                        AttachWords(w,words);
                        Equal("这里能不能插队？",input.Text);
                        Equal(1,http.Calls);
                        Equal(words,DraftExcerpt(w));
                        SelectWords(w,"先来先服务");
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(2,http.Calls);
                        string sent=LastUserQuestion(http.Request);
                        Equal(true,sent.Contains("这里能不能插队？") && sent.Contains("引用"));
                        Equal(words,QuotedLiteral(sent));
                        Equal(false,sent.Contains("旁边的文字") || sent.Contains("先来先服务"));
                        Equal("",input.Text);
                        Equal(Visibility.Collapsed,Field<Border>(w,"QuoteDraft").Visibility);
                        Equal(true,TranscriptText(w).Contains("这里能不能插队？") && TranscriptText(w).Contains("后续的解释"));
                        SelectWords(w,words);
                        input.Text="正常提问";
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal("正常提问",LastUserQuestion(http.Request));
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestQuoteDraftReplaceCancelAndWindowCleanup()
        {
            var http=new EndpointStub { Reply=n=>Chunks("报告，申请表。") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                var input=Field<TextBox>(w,"Question");
                try
                {
                    panel.Begin(new Bitmap(35,21));
                    WaitForAnswer(w);
                    AttachWords(w,"报告");
                    Click(w,"Send");
                    Equal(1,http.Calls);
                    input.Text="为什么？";
                    AttachWords(w,"申请表");
                    Equal("申请表",DraftExcerpt(w));
                    Click(w,"RemoveQuote");
                    Equal(Visibility.Collapsed,Field<Border>(w,"QuoteDraft").Visibility);
                    Equal("为什么？",input.Text);
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Equal("为什么？",LastUserQuestion(http.Request));
                    AttachWords(w,"报告");
                    input.Text="未发送";
                }
                finally { w.Close(); }
                Equal(2,http.Calls);
                Equal("",input.Text);
                Equal("",DraftExcerpt(w));
                Equal(Visibility.Collapsed,Field<Border>(w,"QuoteDraft").Visibility);
            }
        }

        static void TestQuoteDraftKeepsOldTurnAndDraftSeparateFromQuickActionAndRetry()
        {
            var http=new EndpointStub { Reply=n=>n==2 ? Chunks("旧轮邻句。先进先出。后方的内容。") :
                n==8 ? new System.Net.Http.HttpResponseMessage(HttpStatusCode.Forbidden) : Chunks("新回答"+n) };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                var input=Field<TextBox>(w,"Question");
                try
                {
                    panel.Begin(new Bitmap(32,19));
                    WaitForAnswer(w);
                    for (int i=0;i<5;i++) { input.Text="接着说"+i; Click(w,"Send"); WaitForAnswer(w); }
                    AttachWords(w,"先进先出");
                    input.Text="这和栈有什么关系？";
                    Click(w,"Example");
                    WaitForAnswer(w);
                    Equal(false,http.Request.Contains("先进先出") || http.Request.Contains(input.Text));
                    Equal(Visibility.Visible,Field<Border>(w,"QuoteDraft").Visibility);
                    Equal("这和栈有什么关系？",input.Text);
                    Click(w,"Send");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    string request=http.Request;
                    Equal(false,request.Contains("旧轮邻句") || request.Contains("后方的内容"));
                    Equal("先进先出",QuotedLiteral(LastUserQuestion(request)));
                    Equal("这和栈有什么关系？",input.Text);
                    Equal("先进先出",DraftExcerpt(w));
                    input.Text="另一个问题";
                    Click(w,"RemoveQuote");
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Equal(request,http.Request);
                    Equal("另一个问题",input.Text);
                    Equal(9,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestQuoteDraftWholeFormulaAndLengthGuard()
        {
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? @"已知 $n_i^2$。" : new string('长',2001)) };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(24,19));
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    var formula=TopMathSpans(output.Document.Blocks.FirstBlock)[0];
                    output.Selection.Select(formula.ContentStart,formula.ContentEnd);
                    Equal(Visibility.Visible,QuoteButton(w).Visibility);
                    Click(w,"Quote");
                    Equal("ni2",DraftExcerpt(w));
                    Field<TextBox>(w,"Question").Text="下标表示什么？";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Equal("$n_i^2$",QuotedLiteral(LastUserQuestion(http.Request)));
                    Equal(false,TranscriptText(w).Contains("$n_i^2$"));
                    AttachWords(w,new string('长',2000));
                    SelectWords(w,new string('长',2001));
                    Click(w,"Quote");
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("2000"));
                    Equal(2,http.Calls);
                    Field<TextBox>(w,"Question").Text="请解释";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Equal(new string('长',2000),QuotedLiteral(LastUserQuestion(http.Request)));
                }
                finally { w.Close(); }
            }
        }

        static void TestQuoteDraftOnlyWrittenTextCanRequestWebVerification()
        {
            foreach (var options in new[]{Config(),Responses()})
            {
                var feed=new FeedStub();
                var http=new EndpointStub { Reply=n=>{
                    string text=n==1 ? "查一下最新版本。不要联网。学号123456789。" : n==3 ? "<search>Python release</search>" : "直接回答";
                    return options.Format==ApiFormat.Responses ? StreamResult(ResponseDelta(text)+ResponseEnd) : Chunks(text);
                } };
                using (var chat=new Chat(http,feed))
                {
                    var panel=new AnswerWindow(options,chat,()=>{},null,true);
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(35,25));
                        WaitForAnswer(w);
                        var input=Field<TextBox>(w,"Question");
                        AttachWords(w,"查一下最新版本");
                        input.Text="这句话是什么意思？";
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(0,feed.Calls);
                        AttachWords(w,"不要联网");
                        input.Text="请联网查一下 Python 的官网";
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(1,feed.Calls);
                        Equal(4,http.Calls);
                        AttachWords(w,"学号123456789");
                        input.Text="请联网查一下";
                        Click(w,"Send");
                        WaitForAnswer(w);
                        Equal(1,feed.Calls);
                        Equal(false,http.Request.Contains("<search>"));
                        Equal(false,feed.PrivateHeaders);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestQuoteDraftNarrowToolbarAndPreviewStayInsideWindow()
        {
            var http=new EndpointStub { Reply=n=>Chunks("先进先出。"+new string('排',100)) };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(31,22));
                    WaitForAnswer(w);
                    AttachWords(w,new string('排',100));
                    SelectWords(w,"先进先出");
                    foreach (int width in new[]{338,344,370,396,430,464,500,640})
                    {
                        var root=Layout(w,width,333);
                        double right=0;
                        foreach (string id in new[]{"Detailed","Example","Quote","Copy","Reselect"})
                        {
                            var button=Field<Button>(w,id);
                            double left=button.TranslatePoint(new Point(),root).X;
                            Equal(Visibility.Visible,button.Visibility);
                            Equal(true,button.ActualWidth>=28 && left+0.1>=right);
                            right=left+button.ActualWidth;
                            Equal(true,right<=width-7);
                        }
                        var close=Field<Button>(w,"RemoveQuote");
                        Equal(true,close.ActualWidth>=24 && close.TranslatePoint(new Point(close.ActualWidth,0),root).X<=width-7);
                        Equal(true,Field<RichTextBox>(w,"Output").ActualHeight>=90);
                        Equal(true,Field<TextBox>(w,"Question").ActualWidth>120);
                    }
                }
                finally { w.Close(); }
            }
        }
    }
}
