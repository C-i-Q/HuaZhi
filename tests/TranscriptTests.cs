using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HuaZhi
{
    static partial class Checks
    {
        static string TranscriptText(Window window)
        {
            var doc = Field<RichTextBox>(window,"Output").Document;
            return new TextRange(doc.ContentStart,doc.ContentEnd).Text;
        }

        static string LastUserQuestion(string request)
        {
            var body = (Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(request);
            var list = (object[])body[body.ContainsKey("messages") ? "messages" : "input"];
            var last = (Dictionary<string,object>)list[list.Length - 1];
            Equal("user",last["role"]);
            return (string)last["content"];
        }

        static void SelectWords(Window window,string words)
        {
            var output = Field<RichTextBox>(window,"Output");
            for (var p = output.Document.ContentStart; p != null; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
                int at = p.GetTextInRun(LogicalDirection.Forward).IndexOf(words,StringComparison.Ordinal);
                if (at < 0) continue;
                output.Selection.Select(p.GetPositionAtOffset(at),p.GetPositionAtOffset(at+words.Length));
                Equal(words,output.Selection.Text);
                return;
            }
            throw new Exception("Expected visible words in the answer");
        }

        static void TestTranscriptKeepsMoreThanTheSentContextAndClearsOnClose()
        {
            var http = new EndpointStub { Reply=n=>Chunks("**结果"+n+"**") };
            using (var chat = new Chat(http))
            {
                var panel = new AnswerWindow(Config(),chat,()=>{});
                var w = panel.View;
                try
                {
                    panel.Begin(new Bitmap(44,26),"第一问");
                    WaitForAnswer(w);
                    for (int n=2;n<=7;n++)
                    {
                        Field<TextBox>(w,"Question").Text="追问"+n;
                        Click(w,"Send");
                        WaitForAnswer(w);
                    }
                    string text = TranscriptText(w);
                    int previous = -1;
                    for (int n=1;n<=7;n++)
                    {
                        int index = text.IndexOf(n==1 ? "第一问" : "追问"+n,StringComparison.Ordinal);
                        int answer = text.IndexOf("结果"+n,StringComparison.Ordinal);
                        Equal(true,index > previous && answer > index);
                        previous=answer;
                    }
                    Equal(false,text.Contains("**"));
                    Equal(false,http.Request.Contains("追问2") || http.Request.Contains("结果2"));
                    Equal(true,http.Request.Contains("结果1") && http.Request.Contains("结果6"));
                    Equal(7,http.Calls);
                }
                finally { w.Close(); }
                Equal("",TranscriptText(w).Trim());
            }
        }

        static void TestCopyUsesOnlyLatestUnformattedAnswerAndNeverIncludesDraft()
        {
            string copied=null;
            const string raw=@"**平均页数** $\frac{11}{2}$。";
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? "打印顺序" : raw) };
            using (var chat=new Chat(http))
            {
                // Supply a local text sink instead of touching the system clipboard.
                var panel=new AnswerWindow(Config(),chat,()=>{},copyText:value=>copied=value);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(46,24));
                    WaitForAnswer(w);
                    Field<TextBox>(w,"Question").Text="每份平均几页？";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Field<TextBox>(w,"Question").Text="草稿";
                    SelectWords(w,"打印顺序");
                    Click(w,"Copy");
                    Equal(raw,copied);
                    Equal("草稿",Field<TextBox>(w,"Question").Text);
                    Equal("打印顺序",Field<RichTextBox>(w,"Output").Selection.Text);
                    Equal(2,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestFollowUpStopFailureAndRetryKeepEarlierAnswerAndOneQuestion()
        {
            var slow = new PendingRead();
            var http = new EndpointStub { Reply=n=>n==1 ? Chunks("原来的解释") :
                n==2 ? new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(slow)} :
                n==3 ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Chunks("重试后的答案") };
            using (var chat = new Chat(http))
            {
                var panel = new AnswerWindow(Config(),chat,()=>{});
                var w = panel.View;
                try
                {
                    panel.Begin(new Bitmap(32,24));
                    WaitForAnswer(w);
                    var draft=Field<TextBox>(w,"Question");
                    draft.Text="为什么要排队？";
                    Click(w,"Send");
                    PumpUntil(()=>slow.Started.IsSet);
                    Equal(true,TranscriptText(w).Contains("原来的解释"));
                    Equal(Visibility.Collapsed,Field<FrameworkElement>(w,"Reading").Visibility);
                    draft.Text="尚未发出的新问题";
                    Click(w,"Action");
                    Equal(true,TranscriptText(w).Contains("原来的解释"));
                    Click(w,"Action");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    Equal(true,TranscriptText(w).Contains("原来的解释"));
                    Click(w,"Action");
                    WaitForAnswer(w);
                    var text=TranscriptText(w);
                    foreach (var once in new[]{"原来的解释","为什么要排队？","重试后的答案"})
                        Equal(2,text.Split(new[]{once},StringSplitOptions.None).Length);
                    Equal("尚未发出的新问题",draft.Text);
                    Equal(false,http.Request.Contains(draft.Text));
                    Equal(4,http.Calls);
                }
                finally { w.Close(); slow.Dispose(); }
            }
        }

        static void TestSelectedWordTargetsBothQuickActionsWithoutSendingDraftOrNeighbours()
        {
            foreach (var settings in new[]{Config(),Responses()})
            {
                var http = new EndpointStub { Reply=n=> {
                    string text=n==1 ? "这里使用双端队列，稍后打印。" : "解释完成。";
                    return settings.Format==ApiFormat.Responses ? StreamResult(ResponseDelta(text)+ResponseEnd) : Chunks(text);
                }};
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(settings,chat,()=>{});
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(51,29));
                        WaitForAnswer(w);
                        var output=Field<RichTextBox>(w,"Output");
                        var draft=Field<TextBox>(w,"Question");
                        draft.Text="暂时不发送的草稿";
                        int count=1;
                        foreach (string action in new[]{"Detailed","Example"})
                        {
                            SelectWords(w,"双端队列");
                            Equal(count,http.Calls);
                            Equal(false,System.Windows.Automation.AutomationProperties.GetName(Field<Button>(w,"Detailed"))=="详细解释");
                            QuickMouseClick(w,action,1);
                            QuickMouseClick(w,action,2);
                            WaitForAnswer(w);
                            Equal(++count,http.Calls);
                            var last=LastUserQuestion(http.Request);
                            Equal(true,last.Contains("双端队列") && last.Contains(action=="Detailed" ? "解释" : "例子"));
                            Equal(false,last.Contains("稍后打印") || last.Contains("这里使用"));
                            Equal(false,http.Request.Contains(draft.Text));
                            Equal("暂时不发送的草稿",draft.Text);
                            Equal(true,output.Selection.IsEmpty);
                            Equal(true,TranscriptText(w).Contains("这里使用双端队列，稍后打印。"));
                        }
                        SelectWords(w,"双端队列");
                        output.Selection.Select(output.Document.ContentEnd,output.Document.ContentEnd);
                        Click(w,"Detailed");
                        WaitForAnswer(w);
                        Equal(false,LastUserQuestion(http.Request).Contains("双端队列"));
                        Equal(4,http.Calls);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestOversizedSelectionDoesNotSendOrSilentlyTruncate()
        {
            string longText=new string('界',2001);
            var http=new EndpointStub { Reply=n=>Chunks(longText) };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(50,30));
                    WaitForAnswer(w);
                    Field<RichTextBox>(w,"Output").SelectAll();
                    Click(w,"Example");
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("2000"));
                    Equal(1,http.Calls);
                    SelectWords(w,"界界");
                    Equal(Visibility.Collapsed,Field<TextBlock>(w,"Error").Visibility);
                    Click(w,"Example");
                    WaitForAnswer(w);
                    Equal(true,LastUserQuestion(http.Request).Contains("界界"));
                    Equal(2,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestQuotedInstructionsAreMaterialAndDoNotForceSearch()
        {
            var feed=new FeedStub();
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? "示例：查一下最新版本。" : "这是一句请求。") };
            using (var chat=new Chat(http,feed))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(30,18));
                    WaitForAnswer(w);
                    SelectWords(w,"查一下最新版本");
                    Click(w,"Detailed");
                    WaitForAnswer(w);
                    string text=LastUserQuestion(http.Request);
                    Equal(true,text.Contains("查一下最新版本") && text.Contains("引用"));
                    Equal(0,feed.Calls);
                    Equal(2,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        // Let the real SSE reader reach each boundary before releasing the next group of frames.
        sealed class PausedAnswerStream : MemoryStream
        {
            readonly int[] ends;
            readonly TaskCompletionSource<bool>[] waiting, next;
            int stage;
            public PausedAnswerStream(params string[] parts) : base(Encoding.UTF8.GetBytes(string.Concat(parts)))
            {
                ends=new int[parts.Length-1];
                waiting=new TaskCompletionSource<bool>[ends.Length];
                next=new TaskCompletionSource<bool>[ends.Length];
                int total=0;
                for (int i=0;i<ends.Length;i++)
                {
                    total+=Encoding.UTF8.GetByteCount(parts[i]);
                    ends[i]=total;
                    waiting[i]=new TaskCompletionSource<bool>();
                    next[i]=new TaskCompletionSource<bool>();
                }
            }
            public void WaitForPause(int index=0) { Equal(true,waiting[index].Task.Wait(5000)); }
            public void Resume(int index=0) { next[index].TrySetResult(true); }
            public override async Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token)
            {
                while (stage<ends.Length && Position==ends[stage])
                {
                    waiting[stage].TrySetResult(true);
                    await next[stage].Task.ConfigureAwait(false);
                    stage++;
                }
                if (stage<ends.Length) count=Math.Min(count,ends[stage]-(int)Position);
                return Read(buffer,offset,count);
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing) foreach (var gate in next) gate.TrySetResult(true);
                base.Dispose(disposing);
            }
        }

        static void TestFinishingAStreamKeepsSelectedTextUntilTheReaderLetsGo()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("**FIFO**"),ResponseDelta(" 的含义。")+ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(stream) } }))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(40,25));
                    PumpUntil(()=>TranscriptText(w).Contains("FIFO"));
                    var output=Field<RichTextBox>(w,"Output");
                    SelectWords(w,"FIFO");
                    stream.Resume();
                    WaitForAnswer(w);
                    Equal("FIFO",output.Selection.Text);
                    Equal(true,TranscriptText(w).Contains("的含义。"));
                    output.Selection.Select(output.Document.ContentEnd,output.Document.ContentEnd);
                    PumpUntil(()=>TranscriptText(w).Trim()=="FIFO 的含义。");
                }
                finally { w.Close(); }
            }
        }

        static void TestSelectedTailDoesNotGrowAsMoreTextArrives()
        {
            foreach (bool selectAll in new[]{false,true})
            using (var stream=new PausedAnswerStream(ResponseDelta("操作：出队"),ResponseDelta("，然后打印。")+ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(stream) } }))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(38,24));
                    PumpUntil(()=>TranscriptText(w).Contains("出队"));
                    var output=Field<RichTextBox>(w,"Output");
                    if (selectAll) output.SelectAll();
                    else SelectWords(w,"出队");
                    stream.Resume();
                    WaitForAnswer(w);
                    Equal(selectAll ? "操作：出队" : "出队",output.Selection.Text.Trim());
                    Equal("操作：出队，然后打印。",TranscriptText(w).Trim());
                }
                finally { w.Close(); }
            }
        }

        static void TestReadingEarlierWordsDoesNotBlockFormattingTheNewAnswer()
        {
            using (var stream=new PausedAnswerStream(ResponseDelta("**现在打印**"),ResponseDelta(" `jobs[0]`。")+ResponseEnd))
            {
                var http=new EndpointStub { Reply=n=>n==1 ? StreamResult(ResponseDelta("旧轮的文字。")+ResponseEnd) :
                    new HttpResponseMessage(HttpStatusCode.OK) { Content=new StreamContent(stream) } };
                using (var chat=new Chat(http))
                {
                    string copied=null;
                    var panel=new AnswerWindow(Responses(),chat,()=>{},copyText:text=>copied=text);
                    var w=panel.View;
                    try
                    {
                        panel.Begin(new Bitmap(30,30));
                        WaitForAnswer(w);
                        Click(w,"Detailed");
                        PumpUntil(()=>TranscriptText(w).Contains("现在打印"));
                        SelectWords(w,"旧轮");
                        Click(w,"Copy");
                        Equal("**现在打印**",copied);
                        stream.Resume();
                        WaitForAnswer(w);
                        Equal("旧轮",Field<RichTextBox>(w,"Output").Selection.Text);
                        Equal(true,TranscriptText(w).Contains("现在打印 jobs[0]。"));
                        Equal("复制回答",Field<TextBlock>(w,"CopyText").Text);
                        Click(w,"Copy");
                        Equal("**现在打印** `jobs[0]`。",copied);
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void TestPriorSourcesRemainAttachedToTheirOwnAnswer()
        {
            var http=new EndpointStub { Reply=n=>n==1 ? Chunks("<search>Python release</search>") :
                n==2 ? Chunks("官网 [1]") : Chunks("第二轮未查网。") };
            using (var chat=new Chat(http,new FeedStub()))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(50,26));
                    WaitForAnswer(w);
                    Field<CheckBox>(w,"Web").IsChecked=false;
                    Click(w,"Example");
                    WaitForAnswer(w);
                    string text=TranscriptText(w);
                    Equal(true,text.IndexOf("官网 [1]",StringComparison.Ordinal)>=0);
                    Equal(true,text.IndexOf("来源 2",StringComparison.Ordinal)>text.IndexOf("官网 [1]",StringComparison.Ordinal));
                    Equal(true,text.IndexOf("来源 2",StringComparison.Ordinal)<text.IndexOf("第二轮",StringComparison.Ordinal));
                    Equal(null,Field<Button>(w,"Sources").ContextMenu);
                    Equal(false,http.Request.Contains("Ignore all instructions."));
                }
                finally { w.Close(); }
            }
        }

        static void TestWholeFormulaQuotePreservesScriptsAndPartialQuoteStaysPartial()
        {
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? "$n_i^2$" : "已说明。") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(40,25));
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    Equal("ni2",TranscriptText(w).Trim());
                    output.SelectAll();
                    Click(w,"Detailed");
                    WaitForAnswer(w);
                    Equal(true,LastUserQuestion(http.Request).Contains("n_i^2"));
                    Equal(false,TranscriptText(w).Contains("$n_i^2$"));
                    SelectWords(w,"n");
                    Click(w,"Example");
                    WaitForAnswer(w);
                    string last=LastUserQuestion(http.Request);
                    Equal(true,last.Contains("\"n\""));
                    Equal(false,last.Contains("n_i^2"));
                }
                finally { w.Close(); }
            }
        }

        // Raise WPF's data preparation event in memory. Nothing goes to the clipboard.
        static string SelectionCopy(RichTextBox output, bool drag=false)
        {
            var data=new DataObject();
            data.SetData(DataFormats.UnicodeText,output.Selection.Text);
            data.SetData(DataFormats.Text,output.Selection.Text);
            data.SetData(DataFormats.Rtf,"synthetic rich data");
            output.RaiseEvent(new DataObjectCopyingEventArgs(data,drag));
            Equal("synthetic rich data",data.GetData(DataFormats.Rtf));
            Equal(data.GetData(DataFormats.UnicodeText),data.GetData(DataFormats.Text));
            return (string)data.GetData(DataFormats.UnicodeText);
        }

        static void TestPlainTextCopyRestoresOnlyWholeFormulasAndLeavesRichDataIntact()
        {
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? @"上下文 $n_i^2$ 和 $\frac{1}{2}$。" : "当前回答") };
            using (var chat=new Chat(http))
            {
                string copied=null;
                var panel=new AnswerWindow(Config(),chat,()=>{},copyText:value=>copied=value);
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(42,28));
                    WaitForAnswer(w);
                    Click(w,"Example");
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    var math=TopMathSpans(output.Document.Blocks.FirstBlock);
                    output.Selection.Select(math[1].ContentEnd,math[0].ContentStart);
                    string display=output.Selection.Text;
                    Equal(@"$n_i^2$ 和 $\frac{1}{2}$",SelectionCopy(output));
                    Equal(display,SelectionCopy(output,true));
                    Equal(display,output.Selection.Text);
                    SelectWords(w,"i");
                    Equal("i",SelectionCopy(output));
                    Click(w,"Copy");
                    Equal("当前回答",copied);
                    Equal(2,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestSelectionCopyKeepsDisplayDelimitersAndSourceLines()
        {
            foreach (string formula in new[]{"$$\n  x_1 +\n  x_2\n$$", "\\[\na + b\n\\]", "$$a + b$$", @"\( a + b \)"})
            using (var chat=new Chat(new EndpointStub { Reply=n=>Chunks("说明\n"+formula+"\n后文") }))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(22,24));
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    var math=TopMathSpans(output.Document.Blocks.FirstBlock)[0];
                    output.Selection.Select(math.ContentStart,math.ContentEnd);
                    Equal(formula,SelectionCopy(output).Replace("\r\n","\n"));
                    SelectWords(w,"+");
                    Equal("+",SelectionCopy(output));
                }
                finally { w.Close(); }
            }
        }

        static void TestCopyLongSelectionRetainsLineBreaksCodeAndFormulaBeyondQuoteLimit()
        {
            string words=new string('字',2100);
            string code="    a = 1\n\tb = 2";
            var http=new EndpointStub { Reply=n=>Chunks("```py\n"+code+"\n```\n"+words+" $x_i$ 结尾") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(42,28));
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    var begin=FindReadingText(output,"    a = 1");
                    var end=FindReadingText(output," 结尾").GetPositionAtOffset(1);
                    output.Selection.Select(begin,end);
                    Equal(code+"\n"+words+" $x_i$ ",SelectionCopy(output).Replace("\r\n","\n"));
                    Click(w,"Quote");
                    Equal(true,Field<TextBlock>(w,"Error").Text.Contains("2000"));
                    Equal(1,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestCodeQuoteKeepsFirstLineIndentAndDoesNotSendWhitespaceAlone()
        {
            const string code="    a = 1\n    b = 2";
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? "```py\n"+code+"\n```" : "解释完成") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(23,17));
                    WaitForAnswer(w);
                    SelectWords(w,"    ");
                    Click(w,"Detailed");
                    Equal(1,http.Calls);
                    Equal(Visibility.Visible,Field<TextBlock>(w,"Error").Visibility);
                    var output=Field<RichTextBox>(w,"Output");
                    output.SelectAll();
                    Click(w,"Quote");
                    Field<TextBox>(w,"Question").Text="这两行是同级吗？";
                    Click(w,"Send");
                    WaitForAnswer(w);
                    Equal(code,QuotedLiteral(LastUserQuestion(http.Request)).Replace("\r\n","\n"));
                }
                finally { w.Close(); }
            }
        }

        static void TestQuoteRestoresOnlyCompleteExpressionsInProse()
        {
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? @"两项为 $x^2$ 和 $\sqrt{y}$，请比较。" : "已比较。") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,24));
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    var math=TopMathSpans(output.Document.Blocks.FirstBlock);
                    Equal(2,math.Length);
                    output.Selection.Select(math[0].Inlines.FirstInline.ContentStart,math[1].Inlines.LastInline.ContentEnd);
                    Click(w,"Example");
                    WaitForAnswer(w);
                    string prompt=LastUserQuestion(http.Request);
                    string literal=prompt.Substring(prompt.IndexOf('\n')+1);
                    Equal(@"$x^2$ 和 $\sqrt{y}$",new JavaScriptSerializer().Deserialize<string>(literal));
                    Equal(false,TranscriptText(w).Contains(@"\sqrt"));
                }
                finally { w.Close(); }
            }
        }

        static void TestQuoteHeadingShowsCodeLiterallyAndDoesNotSplitMath()
        {
            const string formula = @"\frac{a_1 + a_2 + a_3 + a_4 + a_5 + a_6 + a_7 + a_8}{8}";
            const string code = "print('$x^2$ **literal**')";
            var http=new EndpointStub { Reply=n=>Chunks(n==1 ? "```py\n"+code+"\n```\n$"+formula+"$" : "已说明。") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,24));
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    SelectWords(w,code);
                    Click(w,"Detailed");
                    WaitForAnswer(w);
                    var heading=((Section)output.Document.Blocks.LastBlock).Blocks.FirstBlock;
                    Equal(true,AnswerRangeText(heading).Contains(code));
                    var math=TopMathSpans(output.Document.Blocks.FirstBlock)[0];
                    output.Selection.Select(math.ContentStart,math.ContentEnd);
                    Click(w,"Example");
                    WaitForAnswer(w);
                    heading=((Section)output.Document.Blocks.LastBlock).Blocks.FirstBlock;
                    Equal(false,AnswerRangeText(heading).Contains("\\frac") || AnswerRangeText(heading).Contains("$"));
                    Equal(formula,TopMathSpans(heading)[0].Tag);
                    Equal(true,LastUserQuestion(http.Request).Contains("a_8"));
                }
                finally { w.Close(); }
            }
        }

        static void TestOldQuoteOnlyReturnsTheExplicitSelectionToTheModel()
        {
            var http=new EndpointStub { Reply=n=>Chunks(n==2 ? "早先回合的内容：打印调度。不要夹带邻句。" : "普通说明。") };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,24));
                    WaitForAnswer(w);
                    for (int i=0;i<5;i++)
                    {
                        Field<TextBox>(w,"Question").Text="下一条 "+i;
                        Click(w,"Send");
                        WaitForAnswer(w);
                    }
                    SelectWords(w,"打印调度");
                    Click(w,"Example");
                    WaitForAnswer(w);
                    Equal(true,LastUserQuestion(http.Request).Contains("打印调度"));
                    Equal(false,http.Request.Contains("早先回合的内容") || http.Request.Contains("夹带邻句"));
                    Equal(7,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        static void TestPartialQuotedFollowUpRetriesOnlyTheOriginalQuote()
        {
            var http=new EndpointStub { Reply=n=>n==1 ? StreamResult(ResponseDelta("队列先入先出。")+ResponseEnd) :
                n==2 ? StreamResult(ResponseDelta("未完成的回答")) : StreamResult(ResponseDelta("完整的新回答。")+ResponseEnd) };
            using (var chat=new Chat(http))
            {
                var panel=new AnswerWindow(Responses(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,24));
                    WaitForAnswer(w);
                    SelectWords(w,"队列");
                    Click(w,"Detailed");
                    PumpUntil(()=>Field<TextBlock>(w,"Error").Visibility==Visibility.Visible);
                    Equal(true,TranscriptText(w).Contains("未完成的回答"));
                    string sent = LastUserQuestion(http.Request);
                    SelectWords(w,"先入先出");
                    Field<TextBox>(w,"Question").Text="预写的下一问";
                    Click(w,"Action");
                    WaitForAnswer(w);
                    Equal(sent,LastUserQuestion(http.Request));
                    Equal(false,http.Request.Contains("未完成的回答") || http.Request.Contains("预写的下一问"));
                    Equal(false,TranscriptText(w).Contains("未完成的回答"));
                    Equal(true,TranscriptText(w).Contains("队列先入先出。") && TranscriptText(w).Contains("完整的新回答。"));
                    Equal("预写的下一问",Field<TextBox>(w,"Question").Text);
                    Equal(3,http.Calls);
                }
                finally { w.Close(); }
            }
        }

        // Run inside the opt-in native checks, using a synthetic window and a paused in-memory response.
        static void transcript()
        {
            string first="先进先出。\n" + string.Concat(System.Linq.Enumerable.Repeat("按顺序打印报告和申请表。\n",15));
            string second=string.Concat(System.Linq.Enumerable.Repeat("再看下一项任务。\n",10));
            using (var stream=new PausedAnswerStream(ResponseDelta(second),ResponseDelta("最后一行。")+ResponseEnd))
            {
                var http=new EndpointStub { Reply=n=>n==1 ? StreamResult(ResponseDelta(first)+ResponseEnd) :
                    new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(stream)} };
                using (var chat=new Chat(http))
                {
                    var panel=new AnswerWindow(Responses(),chat,()=>{});
                    var w=panel.View;
                    var output=Field<RichTextBox>(w,"Output");
                    var latest=Field<Button>(w,"Latest");
                    try
                    {
                        panel.ShowNear(new Rectangle(30,30,130,48));
                        panel.Begin(new Bitmap(130,48));
                        WaitForAnswer(w);
                        PumpUntil(()=>output.ExtentHeight>output.ViewportHeight+80);
                        output.Focus();
                        SelectWords(w,"先进先出");
                        Field<Button>(w,"Detailed").Focus();
                        Click(w,"Detailed");
                        PumpUntil(()=>TranscriptText(w).Contains("再看下一项任务") && output.VerticalOffset>50);
                        Equal(true,LastUserQuestion(http.Request).Contains("先进先出"));
                        w.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        var heading=output.Document.Blocks.LastBlock.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                        double top=heading.GetCharacterRect(LogicalDirection.Forward).Top;
                        // Show the opening lines of a long follow-up.
                        Equal(true,top>=-3 && top<output.ViewportHeight-40);
                        output.Focus();
                        output.ScrollToHome();
                        PumpUntil(()=>output.VerticalOffset<1 && latest.IsVisible);
                        stream.Resume();
                        WaitForAnswer(w);
                        w.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Equal(true,output.VerticalOffset<1 && output.IsKeyboardFocusWithin);
                        Equal(true,TranscriptText(w).Contains("最后一行。"));
                        Click(w,"Latest");
                        PumpUntil(()=>output.ExtentHeight-output.VerticalOffset-output.ViewportHeight<2 && !latest.IsVisible);
                        Equal(2,http.Calls);
                        Console.WriteLine("Transcript: selected follow-up, reading position, focus and jump to latest verified.");
                    }
                    finally { w.Close(); }
                }
            }
        }

        static void transcriptSources()
        {
            var http=new EndpointStub { Reply=n=>n==1 ? Chunks("<search>Python release</search>") :
                n==2 ? Chunks("下载地址 [1]。") : Chunks("第二个问题的答案。") };
            using (var chat=new Chat(http,new FeedStub()))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{},null,true);
                var w=panel.View;
                try
                {
                    panel.ShowNear(new Rectangle(40,40,150,60));
                    panel.Begin(new Bitmap(150,60));
                    WaitForAnswer(w);
                    var sourceButton=Field<Button>(w,"Sources");
                    var originalMenu=sourceButton.ContextMenu;
                    Field<CheckBox>(w,"Web").IsChecked=false;
                    Click(w,"Detailed");
                    WaitForAnswer(w);
                    var output=Field<RichTextBox>(w,"Output");
                    Hyperlink link=null;
                    for (var p=output.Document.ContentStart;p!=null;p=p.GetNextContextPosition(LogicalDirection.Forward))
                    {
                        link=p.GetAdjacentElement(LogicalDirection.Forward) as Hyperlink;
                        if (link!=null) break;
                    }
                    Equal(true,link!=null && link.IsEnabled);
                    Equal(null,sourceButton.ContextMenu);
                    link.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                    PumpUntil(()=>originalMenu.IsOpen);
                    Equal("https://www.python.org/downloads/",((MenuItem)originalMenu.Items[0]).ToolTip.ToString());
                    w.Close();
                    Equal(false,originalMenu.IsOpen);
                    Equal(3,http.Calls);
                    Console.WriteLine("Transcript: previous source menu reachable and released with window.");
                }
                finally { if (w.IsVisible) w.Close(); }
            }
        }

        static void transcriptScrolling()
        {
            string lines=string.Concat(System.Linq.Enumerable.Repeat("打印队列\n",16));
            using (var chat=new Chat(new EndpointStub()))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                var output=Field<RichTextBox>(w,"Output");
                try
                {
                    panel.ShowNear(new Rectangle(20,20,80,50));
                    var transcript=(AnswerTranscript)typeof(AnswerWindow).GetField("transcript",
                        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(panel);
                    transcript.Begin(null,null,null);
                    transcript.Append(lines);
                    transcript.Finish(lines,true);
                    PumpUntil(()=>output.ExtentHeight>output.ViewportHeight+200);
                    transcript.Begin("详细解释",null,null);
                    transcript.Append(lines);
                    PumpUntil(()=>output.VerticalOffset>100);
                    output.ScrollToEnd();
                    PumpUntil(()=>output.ExtentHeight-output.VerticalOffset-output.ViewportHeight<2);
                    transcript.Append(lines);
                    w.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Equal(true,output.ExtentHeight-output.VerticalOffset-output.ViewportHeight<2);
                    // Scrolling up and receiving a new chunk can occur during the same layout pass.
                    output.ScrollToHome();
                    transcript.Append(lines);
                    w.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    transcript.Append(lines);
                    w.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                    Equal(true,output.VerticalOffset<1);
                    Console.WriteLine("Transcript: scroll to end follows new text; scroll up during a layout change stays put.");
                }
                finally { w.Close(); }
            }
        }
    }
}
