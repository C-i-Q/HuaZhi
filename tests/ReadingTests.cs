using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace HuaZhi
{
    static partial class Checks
    {
        static RichTextBox Reader(int width)
        {
            var viewer = new RichTextBox {
                IsReadOnly=true, IsUndoEnabled=false, Width=width, Height=205,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto
            };
            viewer.Document.FontFamily = new FontFamily("Microsoft YaHei UI");
            viewer.Document.PagePadding = new Thickness(0);
            viewer.Document.LineHeight = 26;
            viewer.Document.FontSize = 15;
            viewer.Document.TextAlignment = TextAlignment.Left;
            return viewer;
        }

        static void ArrangeReader(RichTextBox viewer)
        {
            viewer.Measure(new Size(viewer.Width,viewer.Height));
            viewer.Arrange(new Rect(0,0,viewer.Width,viewer.Height));
            viewer.UpdateLayout();
            viewer.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
            viewer.UpdateLayout();
        }

        static TextPointer FindReadingText(RichTextBox viewer, string text)
        {
            for (var p=viewer.Document.ContentStart; p!=null; p=p.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (p.GetPointerContext(LogicalDirection.Forward)!=TextPointerContext.Text) continue;
                int offset = p.GetTextInRun(LogicalDirection.Forward).IndexOf(text,StringComparison.Ordinal);
                if (offset >= 0) return p.GetPositionAtOffset(offset,LogicalDirection.Forward);
            }
            throw new Exception("Reading sample was lost during formatting");
        }

        static double ReadingTop(RichTextBox viewer, string text)
        {
            return FindReadingText(viewer,text).GetCharacterRect(LogicalDirection.Forward).Top;
        }

        static void CheckReadingPosition(string text, string marker, int width, bool deferred)
        {
            var viewer = Reader(width);
            var reader = new AnswerTranscript(viewer,new Button(),Brushes.SeaGreen);
            reader.Begin(null,null,null);
            reader.Append(text);
            ArrangeReader(viewer);
            var word = FindReadingText(viewer,marker);
            if (deferred) viewer.Selection.Select(word,word.GetPositionAtOffset(marker.Length));
            viewer.ScrollToVerticalOffset(ReadingTop(viewer,marker)-3);
            ArrangeReader(viewer);
            double before=ReadingTop(viewer,marker);
            Equal(true,before>=0 && before<6);
            reader.Finish(text,true);
            if (deferred)
            {
                Equal(marker,viewer.Selection.Text);
                Equal(true,new TextRange(viewer.Document.ContentStart,viewer.Document.ContentEnd).Text.Contains("**"));
                viewer.Selection.Select(word,word);
            }
            ArrangeReader(viewer);
            double after=ReadingTop(viewer,marker);
            if (Math.Abs(after-before)>=4) throw new Exception("The reader lost the top line during formatting");
            Equal(false,new TextRange(viewer.Document.ContentStart,viewer.Document.ContentEnd).Text.Contains("**"));
        }

        static void TestReadingPositionAfterFormatting()
        {
            foreach (int width in new[]{338,464})
            foreach (string sep in new[]{"\n","\r\n","\r"})
            foreach (string prefix in new[]{"","- ","### "})
            {
                string text=string.Join(sep,Enumerable.Range(1,48).Select(i=>prefix+"**任务"+i+"** $n_i^2$"));
                CheckReadingPosition(text,"任务21",width,false);
            }
        }

        static void TestReadingPositionInsideCodeAndAfterFormulaBlocks()
        {
            string intro=string.Concat(Enumerable.Repeat("**打印队列**\n\n$$\n\\frac{1}{2}\n$$\n",8));
            string code=string.Join("\n",Enumerable.Range(1,48).Select(i=>"    print(job_"+i+")"));
            string tail=string.Concat(Enumerable.Repeat("\n继续打印。",20));
            CheckReadingPosition(intro+"```py\n"+code+"\n```\n**继续处理**"+tail,"job_25",338,false);
            CheckReadingPosition(intro+"```py\n"+code+"\n```\n**继续处理**"+tail,"继续处理",464,false);
            CheckReadingPosition(intro+"```py\n"+code,"job_25",464,false);
        }

        static void TestReadingPositionAfterReleasingSelection()
        {
            string repeated=string.Concat(Enumerable.Repeat("**先入队的任务先打印。**\n",25));
            CheckReadingPosition(repeated+"**查看第三份文件**\n"+repeated,"查看第三份文件",338,true);
        }

        static void TestRetrySkipsTypesettingTheDiscardedSelectionOnly()
        {
            foreach (bool success in new[]{false,true})
            {
                var viewer=Reader(338);
                var transcript=new AnswerTranscript(viewer,new Button(),Brushes.SeaGreen);
                const string text="**先进先出**\n先提交的文件先打印。";
                transcript.Begin(null,null,null);
                transcript.Append(text);
                var word=FindReadingText(viewer,"先进先出");
                viewer.Selection.Select(word,word.GetPositionAtOffset(4));
                var section=(Section)viewer.Document.Blocks.LastBlock;
                var body=(Section)section.Blocks.LastBlock;
                var live=body.Blocks.FirstBlock;
                transcript.Finish(text,success);
                Equal(live,body.Blocks.FirstBlock);
                transcript.Begin("接下来呢？",null,null);
                ArrangeReader(viewer);
                Equal(success,viewer.Document.Blocks.Contains(section));
                Equal(!success,live==body.Blocks.FirstBlock);
                if (success) Equal(false,AnswerRangeText(section).Contains("**"));
                transcript.Append("下一项。");
                transcript.Finish("下一项。",true);
                Equal("下一项。",AnswerRangeText(((Section)viewer.Document.Blocks.LastBlock).Blocks.LastBlock).Trim());
            }
        }

        static void TestReadingPositionAfterLastBurstWithClippedLine()
        {
            // A wheel stop may leave almost half of the preceding line above the viewport.
            var viewer=Reader(338);
            var reader=new AnswerTranscript(viewer,new Button(),Brushes.SeaGreen);
            string sample=string.Concat(Enumerable.Repeat("打印任务\n",25));
            string text=sample+"**下一项**\n"+sample;
            reader.Begin(null,null,null);
            reader.Append(text);
            ArrangeReader(viewer);
            viewer.ScrollToVerticalOffset(ReadingTop(viewer,"下一项")-16);
            ArrangeReader(viewer);
            double before=ReadingTop(viewer,"下一项");
            reader.Append("已打印");
            reader.Finish(text+"已打印",true);
            ArrangeReader(viewer);
            Equal(true,Math.Abs(ReadingTop(viewer,"下一项")-before)<4);
        }

        static void TestReadingPositionInsideWrappedParagraph()
        {
            // A paragraph index alone cannot locate a reader halfway through a long wrapped line.
            var viewer=Reader(338);
            var reader=new AnswerTranscript(viewer,new Button(),Brushes.SeaGreen);
            string text=string.Concat(Enumerable.Repeat("**FIFO** `jobs` $x_i^2$ ",30))+
                new string(Enumerable.Range(0,900).Select(n=>(char)(0x4e00+n)).ToArray());
            reader.Begin(null,null,null);
            reader.Append(text);
            ArrangeReader(viewer);
            viewer.ScrollToVerticalOffset(ReadingTop(viewer,((char)0x4f00).ToString())-2);
            ArrangeReader(viewer);
            var first=viewer.GetPositionFromPoint(new Point(2,12),true);
            string expected=first.GetTextInRun(LogicalDirection.Forward).Substring(0,3);
            double before=ReadingTop(viewer,expected);
            Equal(true,before>=0 && before<5);
            reader.Finish(text,true);
            ArrangeReader(viewer);
            Equal(true,Math.Abs(ReadingTop(viewer,expected)-before)<4);
        }

        static void TestFormattingNewTurnLeavesOlderReadingPositionAlone()
        {
            var viewer=Reader(338);
            var reader=new AnswerTranscript(viewer,new Button(),Brushes.SeaGreen);
            string old=string.Join("\n",Enumerable.Range(1,40).Select(i=>"打印任务 "+i));
            string next=string.Concat(Enumerable.Repeat("**新回答**\n",35));
            reader.Begin(null,null,null);
            reader.Append(old);
            reader.Finish(old,true);
            reader.Begin("继续",null,null);
            reader.Append(next);
            ArrangeReader(viewer);
            viewer.ScrollToVerticalOffset(800);
            ArrangeReader(viewer);
            viewer.ScrollToVerticalOffset(350);
            ArrangeReader(viewer);
            double before=ReadingTop(viewer,"打印任务 11");
            reader.Finish(next,true);
            ArrangeReader(viewer);
            Equal(true,Math.Abs(ReadingTop(viewer,"打印任务 11")-before)<2);
        }

        static void TestWrappedBoldClosingMarkerLocatesLastRenderedLine()
        {
            var viewer=Reader(338);
            foreach (string end in new[]{"最后一项","`jobs[0]`","$x_i^2$"})
            {
                var input="**"+new string('队',510)+end+"**\n接着打印。";
                var mark=AnswerText.Render(viewer.Document.Blocks,input,input.IndexOf("**\n",StringComparison.Ordinal));
                ArrangeReader(viewer);
                var last=viewer.Document.Blocks.FirstBlock.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
                var line=last.GetCharacterRect(LogicalDirection.Backward);
                Equal(true,line.Top>300);
                Equal(true,mark!=null && Math.Abs(mark.GetCharacterRect(LogicalDirection.Forward).Top-line.Top)<12);
            }
        }

        static void TestFormulaReadingMarkMapsTheOriginalOperandAfterTypesetting()
        {
            var viewer=Reader(338);
            foreach (var sample in new[]{
                new[]{"说明 $a + b + c + d$。","d","d"},
                new[]{"**说明 \\(  a + b + c + d  \\)**。","d","d"},
                new[]{"$$\r\n  a + b +\r\n c + d  \r\n$$","d","d"},
                new[]{"$\\frac{a+1}{x_{23}+y}$","23","23"},
                new[]{"$\\sum^{n}_{i=1} x_i$","n","n"},
                new[]{"$\\sum^{n}_{i=1} x_i$","i=1","i=1"},
                new[]{"$a+\\alpha+z$","alpha","α"},
                new[]{"$\\sqrt{x}+z$","sqrt","√"},
                new[]{"$\\unknown{x} + z$","z","z"}})
            {
                var p=AnswerText.Render(viewer.Document.Blocks,sample[0],sample[0].IndexOf(sample[1],StringComparison.Ordinal));
                Equal(true,p!=null && p.GetTextInRun(LogicalDirection.Forward).StartsWith(sample[2],StringComparison.Ordinal));
            }
        }

        static void TestWrappedFormulaKeepsTheVisibleLineInNarrowReaders()
        {
            string paragraph=string.Concat(Enumerable.Repeat("**打印任务**\n",16));
            string expression=string.Join(" + ",Enumerable.Range(1,34).Select(i=>"a"+i));
            foreach (int width in new[]{338,464})
            foreach (string formula in new[]{"$$\n"+expression+"\n$$", "说明 $"+expression+"$。"})
            {
                var viewer=Reader(width);
                var transcript=new AnswerTranscript(viewer,new Button(),Brushes.SeaGreen);
                string text=paragraph+formula+"\n"+paragraph;
                transcript.Begin(null,null,null);
                transcript.Append(text);
                ArrangeReader(viewer);
                viewer.ScrollToVerticalOffset(ReadingTop(viewer,"a29")-3);
                ArrangeReader(viewer);
                var at=viewer.GetPositionFromPoint(new Point(2,12),true);
                var source=at.GetTextInRun(LogicalDirection.Forward);
                string word=source.Substring(0,Math.Min(8,source.Length));
                Equal(true,word.Length==8 && expression.Contains(word));
                double before=ReadingTop(viewer,word);
                Equal(true,before>=0 && before<6);
                transcript.Finish(text,true);
                ArrangeReader(viewer);
                Equal(true,Math.Abs(ReadingTop(viewer,word)-before)<4);
                Equal(true,ReadingTop(viewer,"a1 +") < -20);
            }
        }
    }
}
