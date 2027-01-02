using System;
using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace HuaZhi
{
    static partial class Checks
    {
        const string ContextError="{\"error\":{\"code\":\"context_length_exceeded\",\"message\":\"private server detail\"}}";

        static void TestRecognizedContextErrorsDoNotEchoServiceDataOrRetry()
        {
            foreach (var options in new[]{Config(),Responses()})
            {
                var http=new EndpointStub();
                using (var chat=new Chat(http))
                {
                    var conversation=new Conversation(SampleUri);
                    conversation.Remember("第一问","第一答");
                    foreach (var reply in new Func<HttpResponseMessage>[]{
                        ()=>JsonResult(ContextError,HttpStatusCode.BadRequest),
                        ()=>JsonResult(ContextError.Replace("context_length_exceeded","context_window_exceeded"),(HttpStatusCode)422),
                        ()=>StreamResult("data: "+ContextError+"\n\n"),
                        ()=>StreamResult(ResponseEvent(new { type="error",code="context_length_exceeded",message="private server detail" })),
                        ()=>StreamResult(ResponseEvent(new { type="response.failed",response=new { status="failed",
                            error=new { code="context_length_exceeded",message="private server detail" } } })) })
                    {
                        int calls=http.Calls;
                        http.Reply=n=>reply();
                        var shown=new StringBuilder();
                        try { Send(chat,options,conversation,"继续",s=>shown.Append(s)); throw new Exception(); }
                        catch (ChatError e)
                        {
                            Equal(false,e.Message.Contains("private server detail") || e.Message.Contains("context_length"));
                            Equal(true,e.Message.Contains("过长") || e.Message.Contains("上限"));
                        }
                        Equal(0,shown.Length);
                        Equal(calls+1,http.Calls);
                    }
                }
            }
        }

        static void TestOrdinaryErrorsAndOversizedBodiesDoNotOfferContextReset()
        {
            var http=new EndpointStub();
            using (var chat=new Chat(http))
            {
                foreach (var reply in new Func<HttpResponseMessage>[]{
                    ()=>new HttpResponseMessage(HttpStatusCode.BadRequest),
                    ()=>JsonResult("not json",HttpStatusCode.BadRequest),
                    ()=>JsonResult("{\"error\":{\"message\":\"context_length_exceeded\",\"code\":\"invalid_model\"}}",HttpStatusCode.BadRequest),
                    ()=>JsonResult(ContextError+new string(' ',18000),HttpStatusCode.BadRequest),
                    ()=>new HttpResponseMessage(HttpStatusCode.BadRequest) { Content=new StreamContent(new UnsizedStream(
                        Encoding.UTF8.GetBytes(new string(' ',18000)+ContextError))) },
                    ()=>JsonResult(ContextError,HttpStatusCode.Forbidden) })
                {
                    http.Reply=n=>reply();
                    try { Send(chat,Config(),new Conversation(SampleUri),"问题",s=>{}); throw new Exception(); }
                    catch (ChatError e)
                    {
                        Equal(true,e.Message.Contains("400") || e.Message.Contains("403"));
                        Equal(false,e.Message.Contains("过长") || e.Message.Contains("private") || e.Message.Contains("invalid_model"));
                    }
                }
            }
        }

        static void TestCancellationWhileReadingAnErrorReleasesTheNextQuestion()
        {
            using (var pending=new PendingRead())
            using (var stop=new CancellationTokenSource())
            {
                var http=new EndpointStub { Reply=n=>n==1 ? new HttpResponseMessage(HttpStatusCode.BadRequest) {
                    Content=new StreamContent(pending) } : Chunks("新请求") };
                using (var chat=new Chat(http))
                {
                    var first=chat.SendAsync(Config(),new Conversation(SampleUri),"问题",s=>{},stop.Token);
                    Equal(true,pending.Started.Wait(1500));
                    stop.Cancel();
                    Throws<OperationCanceledException>(()=>first.GetAwaiter().GetResult());
                    Equal(true,pending.Released);
                    Equal("新请求",Send(chat,Config(),new Conversation(SampleUri),"新问题",s=>{}));
                    Equal(2,http.Calls);
                }
            }
        }

        static CheckBox HistoryChoice(Window w)
        {
            var choice=Field<CheckBox>(w,"WithoutHistory");
            if (choice==null) throw new Exception("Missing same-image context recovery control");
            return choice;
        }

        static void WaitForInterruption(Window w)
        {
            PumpUntil(()=>Field<TextBlock>(w,"Status").Text=="回答中断" && Field<CheckBox>(w,"Web").IsEnabled);
        }

        static HttpResponseMessage ContextReply(bool responses, string text)
        {
            return responses ? StreamResult(ResponseDelta(text)+ResponseEnd) : Chunks(text);
        }

        static void TestExplicitSameImageRestartUsesOnlyCurrentPromptAndCommitsAfterSuccess()
        {
            foreach (bool retry in new[]{true,false})
            foreach (var options in new[]{Config(),Responses()})
            {
                bool responses=options.Format==ApiFormat.Responses;
                var http=new EndpointStub { Reply=n=>n==2 ? JsonResult(ContextError,HttpStatusCode.BadRequest) :
                    ContextReply(responses,n==1 ? "旧轮内容。先进先出。队首。" : n==3 ? "新轮的结论。" : "下一轮。") };
                using (var chat=new Chat(http))
                using (var image=new Bitmap(42,28))
                {
                    image.SetPixel(4,3,Color.Coral);
                    string pixels=RegionMath.Encode(image);
                    var panel=new AnswerWindow(options,chat,()=>{});
                    var w=panel.View;
                    var question=Field<TextBox>(w,"Question");
                    try
                    {
                        panel.Begin(image,"旧轮的问题");
                        WaitForAnswer(w);
                        AttachWords(w,"先进先出");
                        question.Text="原问题的依据？";
                        Click(w,"Send");
                        WaitForInterruption(w);
                        var choice=HistoryChoice(w);
                        Equal(Visibility.Visible,choice.Visibility);
                        Equal(false,choice.IsChecked==true);
                        Equal(true,http.Request.Contains("旧轮内容"));
                        Equal(false,Field<TextBlock>(w,"Error").Text.Contains("private"));
                        AttachWords(w,"队首");
                        question.Text="改问顺序";
                        choice.IsChecked=true;
                        choice.IsChecked=false;
                        choice.IsChecked=true;
                        Equal(2,http.Calls);
                        Equal("改问顺序",question.Text);
                        Equal("队首",DraftExcerpt(w));
                        foreach (int width in new[]{320,338,344,396,464})
                        {
                            var root=Layout(w,width,298);
                            var corner=choice.TranslatePoint(new System.Windows.Point(choice.ActualWidth,choice.ActualHeight),root);
                            if (retry && !responses) Console.WriteLine("Context recovery {0} DIP: output height={1}, notice={2}x{3}, toggle={4}x{5}",width,
                                Field<RichTextBox>(w,"Output").ActualHeight,Field<TextBlock>(w,"Error").ActualWidth,
                                Field<TextBlock>(w,"Error").ActualHeight,choice.ActualWidth,choice.ActualHeight);
                            Equal(true,choice.ActualWidth>=78 && choice.ActualHeight>=21 && corner.X<=width-7);
                            Equal(true,Field<RichTextBox>(w,"Output").ActualHeight>=51);
                            Equal(true,Field<TextBox>(w,"Question").ActualWidth>=115);
                        }
                        Click(w,retry ? "Action" : "Send");
                        WaitForAnswer(w);
                        Equal(3,http.Calls);
                        Equal(false,http.Request.Contains("旧轮内容") || http.Request.Contains("旧轮的问题"));
                        Equal(2,http.Request.Split(new[]{pixels},StringSplitOptions.None).Length);
                        Equal(retry,http.Request.Contains("原问题的依据") && http.Request.Contains("先进先出"));
                        Equal(!retry,http.Request.Contains("改问顺序") && http.Request.Contains("队首"));
                        Equal(retry ? "改问顺序" : "",question.Text);
                        Equal(retry ? "队首" : "",DraftExcerpt(w));
                        Equal(Visibility.Collapsed,choice.Visibility);
                        Equal(false,choice.IsChecked==true);
                        Equal(true,TranscriptText(w).Contains("旧轮内容") && TranscriptText(w).Contains("新轮的结论"));
                        Equal(true,TranscriptText(w).Contains("新对话"));
                        Click(w,"Detailed");
                        WaitForAnswer(w);
                        Equal(false,http.Request.Contains("旧轮内容") || http.Request.Contains("旧轮的问题"));
                        Equal(true,http.Request.Contains("新轮的结论"));
                        Equal(2,http.Request.Split(new[]{pixels},StringSplitOptions.None).Length);
                        Equal(4,http.Calls);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestNoContextOptionOnFirstQuestionOrUnrelatedErrors()
        {
            var http=new EndpointStub { Reply=n=>n==1 ? JsonResult(ContextError,HttpStatusCode.BadRequest) : n==2 ? Chunks("已成功") :
                n==3 ? JsonResult("{\"error\":{\"message\":\"context_length_exceeded\"}}",HttpStatusCode.BadRequest) :
                StreamResult("data: {\"choices\":[{\"delta\":{\"content\":\"只收到这里\"},\"finish_reason\":\"length\"}]}\n\n") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(26,18));
                    WaitForInterruption(w);
                    Equal(Visibility.Collapsed,HistoryChoice(w).Visibility);
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("缩小选区"));
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Click(w,"Detailed");
                    WaitForInterruption(w);
                    Equal(Visibility.Collapsed,HistoryChoice(w).Visibility);
                    Click(w,"Action");
                    WaitForInterruption(w);
                    Equal(Visibility.Collapsed,HistoryChoice(w).Visibility);
                    Equal(4,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestContextResetNeverRewritesAnUnquotedQuickQuestion()
        {
            var http=new EndpointStub { Reply=n=>n==2 ? StreamResult(ResponseEvent(new { type="response.failed",
                response=new { status="failed",error=new { code="context_length_exceeded" } } })) : ContextReply(true,"原回答") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                var input=Field<TextBox>(w,"Question");
                try
                {
                    panel.Begin(new Bitmap(37,22));
                    WaitForAnswer(w);
                    input.Text="未发送的草稿";
                    Click(w,"Example");
                    WaitForInterruption(w);
                    string original=http.Request;
                    var choice=HistoryChoice(w);
                    Equal(Visibility.Visible,choice.Visibility);
                    choice.IsChecked=true;
                    Equal(false,Field<Button>(w,"Action").IsEnabled);
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("问题"));
                    Click(w,"Action");
                    Equal(2,http.Calls);
                    Equal("未发送的草稿",input.Text);
                    choice.IsChecked=false;
                    Equal(true,Field<Button>(w,"Action").IsEnabled);
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Equal(original,http.Request);
                    Equal(3,http.Calls);
                    Equal("未发送的草稿",input.Text);
                }
                finally { w.Close(); }
            }
        }

        static void TestFailedOrStoppedContextRestartLeavesTheOldHistoryAvailable()
        {
            foreach (bool stop in new[]{false,true})
            using (var pending=new PendingRead())
            {
                var http=new EndpointStub { Reply=n=>n==2 ? JsonResult(ContextError,HttpStatusCode.BadRequest) : n==3 ?
                    (stop ? new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(pending) } :
                        new HttpResponseMessage(HttpStatusCode.Forbidden)) : Chunks(n==1 ? "上一轮的答案" : "正常回答") };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Config(),chat,()=>{});
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(21,23));
                        WaitForAnswer(w);
                        var input=Field<TextBox>(w,"Question");
                        input.Text="解释这个词";
                        Click(w,"Send");
                        WaitForInterruption(w);
                        string previous=http.Request;
                        var choice=HistoryChoice(w);
                        choice.IsChecked=true;
                        Click(w,"Action");
                        if (stop)
                        {
                            PumpUntil(()=>pending.Started.IsSet);
                            Equal(Visibility.Collapsed,choice.Visibility);
                            Click(w,"Action");
                        }
                        else WaitForInterruption(w);
                        Equal(false,http.Request.Contains("上一轮的答案"));
                        Equal(Visibility.Visible,choice.Visibility);
                        Equal(true,choice.IsChecked==true);
                        choice.IsChecked=false;
                        Click(w,"Action");
                        WaitForAnswer(w);
                        Equal(previous,http.Request);
                        Equal(false,TranscriptText(w).Contains("新对话"));
                        Equal(4,http.Calls);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestContextRecoveryAcrossSearchRespectsTheNextWebChoice()
        {
            foreach (bool keepSearch in new[]{false,true})
            foreach (bool responses in new[]{false,true})
            {
                var feed=new FeedStub();
                string restartedLookup=null;
                var http=new EndpointStub();
                http.Reply=n=>{
                    if (n==4) return JsonResult(ContextError,(HttpStatusCode)422);
                    if (n==5) restartedLookup=http.Request;
                    if (n==1 || n==3 || (n==5 && keepSearch)) return ContextReply(responses,"<search>Python release</search>");
                    return ContextReply(responses,n==2 ? "旧版信息，官网 [1]。" : "新的回答。");
                };
                using (var chat=new Chat(http,feed))
                {
                    var panel=new AnswerWindow(responses ? Responses() : Config(),chat,()=>{},null,true);
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(38,24),"请查一下 Python 官网");
                        WaitForAnswer(w);
                        AttachWords(w,"官网");
                        var input=Field<TextBox>(w,"Question");
                        input.Text="查一下最新版本";
                        Click(w,"Send");
                        WaitForInterruption(w);
                        var choice=HistoryChoice(w);
                        Equal(Visibility.Visible,choice.Visibility);
                        Equal(2,feed.Calls);
                        Equal(true,Field<Button>(w,"Sources").ContextMenu!=null);
                        Equal(true,TranscriptText(w).Contains("来源 2"));
                        var error=Field<TextBlock>(w,"Error");
                        Layout(w,320,298);
                        var warning=error.Foreground;
                        Equal(true,Field<RichTextBox>(w,"Output").ActualHeight>=51);
                        choice.IsChecked=true;
                        Layout(w,320,298);
                        Equal(true,error.Foreground!=warning && error.Text.Contains("新对话"));
                        input.Text="自己的草稿";
                        AttachWords(w,"旧版信息");
                        Field<CheckBox>(w,"Web").IsChecked=keepSearch;
                        Equal(4,http.Calls);
                        Click(w,"Action");
                        WaitForAnswer(w);
                        Equal(keepSearch ? 3 : 2,feed.Calls);
                        Equal(keepSearch ? 6 : 5,http.Calls);
                        foreach (string request in new[]{restartedLookup,http.Request})
                        {
                            Equal(false,request.Contains("旧版信息") || request.Contains("自己的草稿") || request.Contains("请查一下 Python 官网"));
                            Equal(true,request.Contains("查一下最新版本") && request.Contains("官网"));
                        }
                        Equal("自己的草稿",input.Text);
                        Equal("旧版信息",DraftExcerpt(w));
                        Equal(true,TranscriptText(w).Contains("来源 2") && TranscriptText(w).Contains("旧版信息"));
                        Equal(keepSearch,Field<Button>(w,"Sources").ContextMenu!=null);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void contextKeyboard()
        {
            var http=new EndpointStub { Reply=n=>n==2 ? JsonResult(ContextError,HttpStatusCode.BadRequest) : Chunks(n==1 ? "刚刚的回答" : "新回答") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.ShowNear(new Rectangle(30,30,40,26));
                    panel.Begin(new Bitmap(40,26));
                    WaitForAnswer(w);
                    var input=Field<TextBox>(w,"Question");
                    input.Text="新的问题";
                    Click(w,"Send");
                    WaitForInterruption(w);
                    var choice=HistoryChoice(w);
                    choice.Focus();
                    PumpUntil(()=>choice.IsKeyboardFocused);
                    var hwnd=new System.Windows.Interop.WindowInteropHelper(w).Handle;
                    PostMessage(hwnd,0x100,(IntPtr)32,(IntPtr)1);
                    PostMessage(hwnd,0x101,(IntPtr)32,(IntPtr)0xc0000001L);
                    PumpUntil(()=>choice.IsChecked==true);
                    Equal(2,http.Calls);
                    Equal(true,choice.IsKeyboardFocused);
                    Equal("新的问题",input.Text);
                    input.Focus();
                    PostMessage(hwnd,0x100,(IntPtr)13,(IntPtr)1);
                    PostMessage(hwnd,0x101,(IntPtr)13,(IntPtr)0xc0000001L);
                    WaitForAnswer(w);
                    Equal(3,http.Calls);
                    Equal(false,http.Request.Contains("刚刚的回答"));
                    Equal(true,http.Request.Contains("新的问题"));
                    Console.WriteLine("Same image: Space selects the recovery option, Enter sends only after returning to the input.");
                }
                finally { w.Close(); }
            }
        }
    }
}
