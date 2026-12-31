using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace HuaZhi
{
    static partial class Checks
    {
        static FlowDocument RenderAnswerText(string input)
        {
            var document = new FlowDocument
            {
                PagePadding = new Thickness(0), FontSize = 15,
                FontFamily = new FontFamily("Microsoft YaHei UI"), TextAlignment = TextAlignment.Left
            };
            AnswerText.Render(document, input);
            return document;
        }

        static string AnswerRangeText(TextElement element)
        {
            return new TextRange(element.ContentStart, element.ContentEnd).Text;
        }

        static void TestAnswerTextHeadingAndWrappedListItems()
        {
            string body = string.Join(" ", Enumerable.Repeat("换行文字", 12));
            var document = RenderAnswerText("### 小标题\n+ " + body + "\n7) " + body + "\n- " + body);
            var viewer = new RichTextBox(document);
            viewer.Measure(new Size(340, 460));
            viewer.Arrange(new Rect(0, 0, 340, 460));
            viewer.UpdateLayout();

            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(4, paragraphs.Length);
            Equal("小标题", AnswerRangeText(paragraphs[0]));
            Equal(true, paragraphs[0].FontSize > paragraphs[1].FontSize);
            var markers = new[] { "•", "7)", "•" };
            for (int index = 1; index < paragraphs.Length; index++)
            {
                Paragraph item = paragraphs[index];
                string text = AnswerRangeText(item);
                Equal(true, text.StartsWith(markers[index - 1], StringComparison.Ordinal));
                Equal(body, text.Substring(text.IndexOf('换')));
                TextPointer start = item.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                Rect marker = start.GetCharacterRect(LogicalDirection.Forward);
                TextPointer firstBody = start;
                for (int offset = 0; offset < text.IndexOf('换'); offset++)
                    firstBody = firstBody.GetNextInsertionPosition(LogicalDirection.Forward);
                Rect indent = firstBody.GetCharacterRect(LogicalDirection.Forward);
                TextPointer continuation = firstBody.GetLineStartPosition(1);
                Equal(true, continuation != null && continuation.CompareTo(item.ContentEnd) < 0);
                Rect wrapped = continuation.GetCharacterRect(LogicalDirection.Forward);
                Equal(true, indent.X > marker.X && wrapped.Y > indent.Y && Math.Abs(wrapped.X - indent.X) < 3);
            }
        }

        static void TestAnswerTextFencePreservesCodeUnderOneBackground()
        {
            const string code = "  echo '$x^2$'\r\n\r\n\t```notClosing\r\n    print(<Tag>)";
            var document = RenderAnswerText("上文\r\n```python\r\n" + code + "\r\n```\r\n下文");
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(3, paragraphs.Length);
            Equal(code, AnswerRangeText(paragraphs[1]));
            Equal(true, paragraphs[1].FontFamily.Source.Contains("Consolas"));
            var background = (SolidColorBrush)paragraphs[1].Background;
            Equal(true, background.Color.G > background.Color.R && background.Color.G > background.Color.B);
            Equal(true, paragraphs[1].Padding.Left > 0 && paragraphs[1].Padding.Top > 0);
            Equal("下文", AnswerRangeText(paragraphs[2]));
        }

        static void TestAnswerTextKeepsListCodeIndentationAndNestedFenceText()
        {
            const string code="    if ready:\r\n        print('go')\r\n        ```\r\n    done()";
            var document=RenderAnswerText("10. 运行示例\n    ```python\n"+code+"\n    ```\n11. 检查结果");
            var paragraphs=document.Blocks.Cast<Paragraph>().ToArray();
            Equal(3,paragraphs.Length);
            Equal(true,paragraphs[1].FontFamily.Source.Contains("Consolas"));
            Equal(code,AnswerRangeText(paragraphs[1]));
            string unfinished="    ```python\r\n    if ready:\r\n        print('go')";
            var incomplete=RenderAnswerText("10. 运行示例\n"+unfinished);
            Equal(unfinished,AnswerRangeText(incomplete.Blocks.LastBlock));
        }

        static void TestAnswerTextMultiplicationKeepsBoldFormulaIntact()
        {
            var doc=RenderAnswerText("**乘积 $a*b_i$**，然后运行 `a**2`。");
            var p=(Paragraph)doc.Blocks.FirstBlock;
            Equal("乘积 a*bi，然后运行 a**2。",AnswerRangeText(p));
            Equal(true,p.Inlines.FirstInline is Bold);
            var math=((Bold)p.Inlines.FirstInline).Inlines.OfType<Span>().Single();
            Equal(BaselineAlignment.Subscript,math.Inlines.LastInline.BaselineAlignment);
        }

        static void TestAnswerTextRendersInlineAndDisplayMath()
        {
            var document = RenderAnswerText("公式 $x_i^2 \\le \\alpha$。\n$$\na_{12} \\times b^3\n$$\n也可写成 $$E=mc^2$$。");
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(3, paragraphs.Length);
            Equal("公式 xi2 ≤ α。", AnswerRangeText(paragraphs[0]));
            Equal("a12 × b3", AnswerRangeText(paragraphs[1]));
            Equal("也可写成 E=mc2。", AnswerRangeText(paragraphs[2]));
            var scripts = paragraphs[0].Inlines.OfType<Span>().SelectMany(span => span.Inlines.OfType<Run>()).ToArray();
            Equal(true, scripts.Any(run => run.Text == "i" && run.BaselineAlignment == BaselineAlignment.Subscript));
            Equal(true, scripts.Any(run => run.Text == "2" && run.BaselineAlignment == BaselineAlignment.Superscript));
        }

        static void TestAnswerTextKeepsCurrencyComplexMathAndUnmatchedMarkersLiteral()
        {
            const string input = "价格 $5 或 $12.99，预算 US$30；范围 $2-$4。\n"
                + "也保留 $12 USD$、$1,200.00$、$$12 USD$$ 和 $HOME$。\n"
                + "保留 $$\\begin{matrix}x\\end{matrix}$$、$\\int_0^1 x\\,dx$ 和 $\\unknown{x}$。\n"
                + "还没写完 $x^2\n没有结尾的 `code 和 **强调\n"
                + "```js\n  const price = '$12';";
            var document = RenderAnswerText(input);
            string actual = new TextRange(document.ContentStart, document.ContentEnd).Text;
            Equal(input, actual.Replace("\r\n", "\n").TrimEnd('\n'));

            // An unmatched '$' followed by long prose must not swallow a later valid formula.
            string proseWithPrice = "$5 " + new string('中', 300) + " 价格与 $\\frac{a}{b}$";
            var priceDoc = RenderAnswerText(proseWithPrice);
            var priceSpans = TopMathSpans(priceDoc.Blocks.FirstBlock);
            Equal(1, priceSpans.Length);
            Equal(@"\frac{a}{b}", (string)priceSpans[0].Tag);
            Equal("$5 " + new string('中', 300) + " 价格与 a⁄b", AnswerRangeText(priceDoc.Blocks.FirstBlock));
        }

        static Span[] TopMathSpans(TextElement element)
        {
            var list = new System.Collections.Generic.List<Span>();
            var depth = 0;
            TextPointer end = element.ContentEnd;
            for (TextPointer p = element.ContentStart; p != null && p.CompareTo(end) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                var ctx = p.GetPointerContext(LogicalDirection.Forward);
                if (ctx == TextPointerContext.ElementStart)
                {
                    var span = p.GetAdjacentElement(LogicalDirection.Forward) as Span;
                    if (depth == 0 && span != null && span.Tag is string)
                    {
                        list.Add(span);
                        depth = 1;
                    }
                    else if (depth > 0) depth++;
                }
                else if (ctx == TextPointerContext.ElementEnd && depth > 0)
                {
                    depth--;
                }
            }
            return list.ToArray();
        }

        static void AssertNoUiContainers(FlowDocument document)
        {
            for (TextPointer position = document.ContentStart; position != null; position = position.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (position.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.ElementStart) continue;
                object element = position.GetAdjacentElement(LogicalDirection.Forward);
                Equal(false, element is Hyperlink || element is InlineUIContainer || element is BlockUIContainer);
            }
        }

        static void TestCommonFormulaNotation()
        {
            // Common fractions, roots, sums, multi-char scripts, nesting, and all four delimiter forms.
            string input =
                "分数 $\\frac{a_i}{b}$ 与 $\\frac{a+b}{c-d}$。\n" +
                "根号 $\\sqrt{x^2+y^2}$ 与嵌套 $\\frac{\\sqrt{a_i+b}}{c^2}$。\n" +
                "求和 $\\sum_{i=1}^{n} x_i$ 与复合 $x^{i+1}$、$a_{ij}^{k-1}$。\n" +
                "括号 \\( \\frac{1}{2} + \\sqrt{x} \\) 与 \\sum_{k=0}^{n} \\text{bad} 保持原文。\n" +
                "\\[\n\\frac{a_{i+1}}{b^2} = \\sum_{i=1}^{n} x_i\n\\]\n" +
                "$$\n\\sqrt{\\frac{x+1}{y-1}}\n$$\n" +
                "混合中文 $\\frac{页数}{效率}$ 与英文 speed = $\\frac{d}{t}$。";
            var document = RenderAnswerText(input);
            AssertNoUiContainers(document);
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(7, paragraphs.Length);

            // Span.Tag holds the raw formula without delimiters for selection quoting.
            var p0Spans = TopMathSpans(paragraphs[0]);
            Equal(2, p0Spans.Length);
            Equal(@"\frac{a_i}{b}", (string)p0Spans[0].Tag);
            Equal(@"\frac{a+b}{c-d}", (string)p0Spans[1].Tag);
            Equal("分数 ai⁄b 与 (a+b)⁄(c-d)。", AnswerRangeText(paragraphs[0]));

            var p1Spans = TopMathSpans(paragraphs[1]);
            Equal(2, p1Spans.Length);
            Equal(@"\sqrt{x^2+y^2}", (string)p1Spans[0].Tag);
            Equal(@"\frac{\sqrt{a_i+b}}{c^2}", (string)p1Spans[1].Tag);
            Equal("根号 √(x2+y2) 与嵌套 √(ai+b)⁄c2。", AnswerRangeText(paragraphs[1]));

            var p2Spans = TopMathSpans(paragraphs[2]);
            Equal(3, p2Spans.Length);
            Equal(@"\sum_{i=1}^{n} x_i", (string)p2Spans[0].Tag);
            Equal(@"x^{i+1}", (string)p2Spans[1].Tag);
            Equal(@"a_{ij}^{k-1}", (string)p2Spans[2].Tag);
            Equal(true, AnswerRangeText(paragraphs[2]).Contains("∑"));
            Equal(true, AnswerRangeText(paragraphs[2]).Contains("i=1"));
            Equal(true, AnswerRangeText(paragraphs[2]).Contains("n"));

            // Subscripts / superscripts still use proper baseline alignment inside rendered spans.
            var sumRuns = p2Spans[0].Inlines.OfType<Run>()
                .Concat(p2Spans[0].Inlines.OfType<Span>().SelectMany(s => s.Inlines.OfType<Run>().Select(r => new Run(r.Text) { BaselineAlignment = s.BaselineAlignment })))
                .ToArray();
            Equal(true, sumRuns.Any(r => r.Text.Contains("i=1") && r.BaselineAlignment == BaselineAlignment.Subscript));
            Equal(true, sumRuns.Any(r => r.Text == "n" && r.BaselineAlignment == BaselineAlignment.Superscript));
            var p2Scripts = p2Spans[1].Inlines.OfType<Span>().ToArray();
            Equal(true, p2Scripts.Any(s => AnswerRangeText(s) == "i+1" && s.BaselineAlignment == BaselineAlignment.Superscript));

            // \(...\) delimiter renders; bare \sum without delimiters stays literal.
            var p3Spans = TopMathSpans(paragraphs[3]);
            Equal(1, p3Spans.Length);
            Equal(@"\frac{1}{2} + \sqrt{x}", (string)p3Spans[0].Tag);
            Equal(true, AnswerRangeText(paragraphs[3]).Contains("1⁄2 + √x"));
            Equal(true, AnswerRangeText(paragraphs[3]).Contains(@"\sum_{k=0}^{n} \text{bad}"));

            // Multi-line \[...\] and $$...$$ display blocks.
            var p4Spans = TopMathSpans(paragraphs[4]);
            Equal(1, p4Spans.Length);
            Equal(@"\frac{a_{i+1}}{b^2} = \sum_{i=1}^{n} x_i", (string)p4Spans[0].Tag);
            Equal(true, AnswerRangeText(paragraphs[4]).Contains("∑"));

            var p5Spans = TopMathSpans(paragraphs[5]);
            Equal(1, p5Spans.Length);
            Equal(@"\sqrt{\frac{x+1}{y-1}}", (string)p5Spans[0].Tag);
            Equal("√((x+1)⁄(y-1))", AnswerRangeText(paragraphs[5]));

            // Mixed CJK and ASCII inside formulas stay literal while supported ASCII formulas render.
            var p6Spans = TopMathSpans(paragraphs[6]);
            Equal(1, p6Spans.Length);
            Equal(@"\frac{d}{t}", (string)p6Spans[0].Tag);
            Equal(true, AnswerRangeText(paragraphs[6]).Contains(@"$\frac{页数}{效率}$"));
            Equal(true, AnswerRangeText(paragraphs[6]).Contains("speed = d⁄t"));
        }

        static void TestFormulaDelimitersAndFallbackSafety()
        {
            // Single-line \[...\] and \(...\), precedence with code/bold, and malformed/deep/oversized fallbacks.
            string deep = @"\frac{\frac{\frac{\frac{\frac{a}{b}}{c}}{d}}{e}}{f}";
            string overLimit = new string('x', 257);
            string exactLimit = "a+" + new string('b', 254); // length 256
            string input =
                "行内 \\(x_1^2 + \\alpha\\)，独立 \\[\\frac{a}{b}\\]。\n" +
                "**粗体 $\\frac{a}{b}$** 和 `\\(x^2\\)` 与 `$\\sqrt{x}$`。\n" +
                "价格 $5 和 $12-$20，未闭合 \\(\\frac{a}{b} 和 \\[x^2。\n" +
                "残缺 $\\frac{a}{}$、$\\frac{a}$、$\\sqrt{}$、$\\sum_{i=1}^{n}$、$\\sum^n+,$、$\\sum_{i=1}^n + x$、$\\sum_{i=1}^n )$、$\\sum_{i=1}^n \\times x$、$\\sum ()$、$\\sum ( )$、$\\sum []$、$\\sum (())$、$\\sum ([])$、$\\sum (,)$、$\\sum (+)$、$\\sum (-)$、$\\sum (-())$。\n" +
                "错配 $x^{(i+1]}$、$x^{[i+1)}$、$x^{i+1]}$、$\\frac{1}{2} + \\unknown{x}$。\n" +
                "过深 $" + deep + "$。\n" +
                "未知 $\\frac{\\unknown}{b}$ 和 $\\sqrt{\\text{x}}$。\n" +
                "超长 $" + overLimit + "$。\n" +
                "边界 $" + exactLimit + "$。";
            var document = RenderAnswerText(input);
            AssertNoUiContainers(document);
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(9, paragraphs.Length);

            var p0Spans = TopMathSpans(paragraphs[0]);
            Equal(2, p0Spans.Length);
            Equal(@"x_1^2 + \alpha", (string)p0Spans[0].Tag);
            Equal(@"\frac{a}{b}", (string)p0Spans[1].Tag);

            Equal("粗体 a⁄b 和 \\(x^2\\) 与 $\\sqrt{x}$。", AnswerRangeText(paragraphs[1]));
            var bold = (Bold)paragraphs[1].Inlines.FirstInline;
            Equal(@"\frac{a}{b}", (string)bold.Inlines.OfType<Span>().Single().Tag);

            Equal("价格 $5 和 $12-$20，未闭合 \\(\\frac{a}{b} 和 \\[x^2。", AnswerRangeText(paragraphs[2]));
            Equal("残缺 $\\frac{a}{}$、$\\frac{a}$、$\\sqrt{}$、$\\sum_{i=1}^{n}$、$\\sum^n+,$、$\\sum_{i=1}^n + x$、$\\sum_{i=1}^n )$、$\\sum_{i=1}^n \\times x$、$\\sum ()$、$\\sum ( )$、$\\sum []$、$\\sum (())$、$\\sum ([])$、$\\sum (,)$、$\\sum (+)$、$\\sum (-)$、$\\sum (-())$。", AnswerRangeText(paragraphs[3]));
            Equal("错配 $x^{(i+1]}$、$x^{[i+1)}$、$x^{i+1]}$、$\\frac{1}{2} + \\unknown{x}$。", AnswerRangeText(paragraphs[4]));
            Equal("过深 $" + deep + "$。", AnswerRangeText(paragraphs[5]));
            Equal("未知 $\\frac{\\unknown}{b}$ 和 $\\sqrt{\\text{x}}$。", AnswerRangeText(paragraphs[6]));
            Equal("超长 $" + overLimit + "$。", AnswerRangeText(paragraphs[7]));

            var p8Spans = TopMathSpans(paragraphs[8]);
            Equal(1, p8Spans.Length);
            Equal(exactLimit, (string)p8Spans[0].Tag);

            // Oversized matched $...$ keeps literal text without misparsing interior commands.
            var oversizedDoc = RenderAnswerText("前 $" + new string('x', 260) + " \\frac{a}{b}$ 后");
            Equal("前 $" + new string('x', 260) + " \\frac{a}{b}$ 后", AnswerRangeText(oversizedDoc.Blocks.FirstBlock));

            // Multi-line display formula, unclosed display block, empty display block, and narrow layout check.
            var edgeDoc = RenderAnswerText("多行\n\\[\na^2 +\nb^2\n\\]\n未完成\n\\[\n\\frac{a}{b}\n\n空 $$ $$ 与 $a_{}$。");
            AssertNoUiContainers(edgeDoc);
            var edgeParagraphs = edgeDoc.Blocks.Cast<Paragraph>().ToArray();
            Equal(6, edgeParagraphs.Length);
            Equal(@"a^2 + b^2", (string)TopMathSpans(edgeParagraphs[1]).Single().Tag);
            Equal("未完成", AnswerRangeText(edgeParagraphs[2]));
            Equal("\\[", AnswerRangeText(edgeParagraphs[3]));
            Equal(@"\frac{a}{b}", AnswerRangeText(edgeParagraphs[4]));
            Equal("空 $$ $$ 与 $a_{}$。", AnswerRangeText(edgeParagraphs[5]));

            // Measure/arrange inside a narrow 340 DIP RichTextBox and confirm real character bounds and wrapping.
            var layoutDoc = RenderAnswerText("公式 $\\frac{a+b}{c-d} + \\sqrt{x^2+y^2} + \\sum_{i=1}^{n} \\frac{x_i}{n} + \\frac{1}{2x} + \\frac{1}{2}x + \\frac{1}{2}\\frac{1}{3}$。");
            AssertNoUiContainers(layoutDoc);
            var viewer = new RichTextBox(layoutDoc) { Width = 340, Height = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            viewer.Measure(new Size(340, 260));
            viewer.Arrange(new Rect(0, 0, 340, 260));
            viewer.UpdateLayout();
            var layoutParagraph = (Paragraph)layoutDoc.Blocks.FirstBlock;
            Equal(true, viewer.ExtentHeight > 26);
            TextPointer firstChar = layoutParagraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            TextPointer nextLine = firstChar.GetLineStartPosition(1);
            Equal(true, nextLine != null && nextLine.CompareTo(layoutParagraph.ContentEnd) < 0);
            Rect firstRect = firstChar.GetCharacterRect(LogicalDirection.Forward);
            Rect secondRect = nextLine.GetCharacterRect(LogicalDirection.Forward);
            Equal(true, firstRect.Height > 0 && secondRect.Y > firstRect.Y && secondRect.Right <= 340);

            // Simple inline and display math preserve Span.Tag without delimiters.
            var simpleDoc = RenderAnswerText("公式 $x_i^2 \\le \\alpha$。\n$$\na_{12} \\times b^3\n$$");
            var simpleSpans = TopMathSpans(simpleDoc.Blocks.FirstBlock);
            Equal(1, simpleSpans.Length);
            Equal(@"x_i^2 \le \alpha", (string)simpleSpans[0].Tag);
            var displaySpans = TopMathSpans(simpleDoc.Blocks.LastBlock);
            Equal(1, displaySpans.Length);
            Equal(@"a_{12} \times b^3", (string)displaySpans[0].Tag);
        }

        static void TestFormulaGroupingPreservesPrecedenceAndReadability()
        {
            string input =
                "负号 $\\frac{-a}{b}$、$\\sqrt{-x}$、$\\sqrt{x^2}$ 与 $\\sqrt{\\frac{a}{b}}$。\n" +
                "空白乘法 $\\frac{a b}{c}$ 与 $\\frac{a}{b c}$。\n" +
                "嵌套求和 $\\sum_{i=1}^{n} \\frac{1}{i^2}$ 与 $\\frac{1}{n}\\sum_{i=1}^{n} x_i$。\n" +
                "求根公式 $x = \\frac{-b \\pm \\sqrt{b^2 - 4ac}}{2a}$。\n" +
                "已带括号 $\\frac{(a+b)}{c}$ 与 $\\frac{a}{(b+c)}$。\n" +
                "歧义区分 $\\frac{1}{2x}$ 与 $\\frac{1}{2}x$；$\\sqrt{xy}$ 与 $\\sqrt{x}y$；$\\frac{1}{2}\\frac{1}{3}$。\n" +
                "数字防粘连 $\\frac{1}{2}2$、$\\sqrt{2}3$、$2\\frac{1}{3}$、$\\frac{12}{34}$、$\\sqrt{12}$、$2\\sqrt{x}$、$x\\frac{1}{2}$、$2\\cdot\\frac{1}{3}$、$2\\frac{a}{b}$、$2\\frac{1.5}{3}$、$2\\frac{1_23}{4}$。\n" +
                "无空格紧邻 $x=\\frac{a}{b}$、$a+\\sqrt{x}$、$x=\\sum_{i=1}^n \\frac{1}{i}$、$x\\cdot\\sqrt{a}$、$a(\\frac{1}{2}+x)$。\n" +
                "分隔与对称 $a-\\sum_{i=1}^n x_i$、$a,\\frac{1}{2}$、$a \\frac{1}{2}$、$\\frac{1}{2} a$、$2 \\frac{1}{3}$、$2+2\\frac{1}{3}$。\n" +
                "运算符与除法 $x/\\frac{a}{b}$、$a\\div\\frac{b}{c}$、$a\\times\\frac{b}{c}$、$a\\pm\\sqrt{x}$、$-\\frac{a}{b}$、$x=\\frac{-b\\pm\\sqrt{b^2-4ac}}{2a}$、$(\\sum_{i=1}^n x_i)$、$\\sum (-x_i)$、$\\sum (-(x_i+1))$。\n" +
                "等价写法 $\\dfrac{a}{b}$、$\\tfrac{c}{2d}$ 与 $\\frac{a}{b} c$、$\\frac{a}{b}^2$、$\\sqrt{a}^2$。";
            var document = RenderAnswerText(input);
            AssertNoUiContainers(document);
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(11, paragraphs.Length);
            Equal("负号 (-a)⁄b、√(-x)、√(x2) 与 √(a⁄b)。", AnswerRangeText(paragraphs[0]));
            Equal("空白乘法 (a b)⁄c 与 a⁄(b c)。", AnswerRangeText(paragraphs[1]));
            // Guard against confusing adjacent factors: \frac{1}{2x} vs \frac{1}{2}x, \sqrt{xy} vs \sqrt{x}y.
            Equal("嵌套求和 ∑i=1n 1⁄i2 与 1⁄n·∑i=1n xi。", AnswerRangeText(paragraphs[2]));
            Equal("求根公式 x = (-b ± √(b2 - 4ac))⁄(2a)。", AnswerRangeText(paragraphs[3]));
            Equal("已带括号 (a+b)⁄c 与 a⁄(b+c)。", AnswerRangeText(paragraphs[4]));
            Equal("歧义区分 1⁄(2x) 与 1⁄2·x；√(xy) 与 √x·y；1⁄2·1⁄3。", AnswerRangeText(paragraphs[5]));
            // Keep bare integer directly before a numeric fraction literal to avoid misreading mixed numbers as products.
            Equal("数字防粘连 1⁄2·2、√2·3、$2\\frac{1}{3}$、12⁄34、√12、2·√x、x·1⁄2、2·1⁄3、2·a⁄b、2·1.5⁄3、2·123⁄4。", AnswerRangeText(paragraphs[6]));
            Equal("无空格紧邻 x=a⁄b、a+√x、x=∑i=1n 1⁄i、x·√a、a(1⁄2+x)。", AnswerRangeText(paragraphs[7]));
            Equal("分隔与对称 a-∑i=1n xi、a,1⁄2、a·1⁄2、1⁄2·a、$2 \\frac{1}{3}$、$2+2\\frac{1}{3}$。", AnswerRangeText(paragraphs[8]));
            Equal("运算符与除法 x/(a⁄b)、a÷(b⁄c)、a×b⁄c、a±√x、-a⁄b、x=(-b±√(b2-4ac))⁄(2a)、(∑i=1n xi)、∑(-xi)、∑(-(xi+1))。", AnswerRangeText(paragraphs[9]));
            Equal("等价写法 a⁄b、c⁄(2d) 与 a⁄b·c、$\\frac{a}{b}^2$、$\\sqrt{a}^2$。", AnswerRangeText(paragraphs[10]));
        }

        static void TestEscapedBracketPairsKeepOnlyTheUnescapedFormulaSelectable()
        {
            foreach (var delimiter in new[]{"()","[]"})
            foreach (int count in new[]{1,2,3,4,5,4001})
            {
                string slashes=new string('\\',count);
                string input=slashes+delimiter[0]+"x_i\\"+delimiter[1];
                var doc=RenderAnswerText(input);
                var math=TopMathSpans(doc.Blocks.FirstBlock);
                Equal(count%2,math.Length);
                Equal(count%2==0 ? input : slashes.Substring(1)+"xi",AnswerRangeText(doc.Blocks.FirstBlock));
                if (math.Length>0) Equal("x_i",math[0].Tag);
            }
        }

        static void TestAnswerTextScansLongUnclosedDelimitersAndBackslashesLinearly()
        {
            // Confirm consecutive unclosed \[ lines do not stall parsing and still render a later valid block.
            string unclosedBlocks = string.Concat(Enumerable.Repeat("\\[\n", 8000)) + "```\ncode\n```\n\\[\n\\frac{a}{b}\n\\]";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var blockDoc = RenderAnswerText(unclosedBlocks);
            watch.Stop();
            Equal(true, watch.ElapsedMilliseconds < 2500);
            Equal(@"\frac{a}{b}", (string)TopMathSpans(blockDoc.Blocks.LastBlock).Single().Tag);

            // Skip consecutive unmatched bracket openers cleanly while still rendering a later valid formula.
            string unclosedInline = string.Concat(Enumerable.Repeat("\\(x ", 6000)) + "\\(x^2\\)";
            watch.Restart();
            var inlineDoc = RenderAnswerText(unclosedInline);
            watch.Stop();
            Equal(true, watch.ElapsedMilliseconds < 1500);
            var inlineSpans = TopMathSpans(inlineDoc.Blocks.FirstBlock);
            Equal(1, inlineSpans.Length);
            Equal("x^2", (string)inlineSpans[0].Tag);

            // An oversized matched \(...\) must still stay literal without misparsing an interior valid formula.
            string oversizedBracket = "前 \\(" + new string('x', 260) + " \\frac{a}{b}\\) 后";
            var oversizedBracketDoc = RenderAnswerText(oversizedBracket);
            Equal(0, TopMathSpans(oversizedBracketDoc.Blocks.FirstBlock).Length);
            Equal(oversizedBracket, AnswerRangeText(oversizedBracketDoc.Blocks.FirstBlock));

            // Odd trailing backslash escapes the following '$'; even backslashes leave it active.
            string evenSlashes = new string('\\', 40000) + "$x^2$";
            watch.Restart();
            var slashDoc = RenderAnswerText(evenSlashes);
            watch.Stop();
            Equal(true, watch.ElapsedMilliseconds < 1500);
            Equal("x^2", (string)TopMathSpans(slashDoc.Blocks.FirstBlock).Single().Tag);
            Equal(40002, AnswerRangeText(slashDoc.Blocks.FirstBlock).Length);

            string oddSlashes = new string('\\', 40001) + "$x^2$";
            watch.Restart();
            var oddDoc = RenderAnswerText(oddSlashes);
            watch.Stop();
            Equal(true, watch.ElapsedMilliseconds < 1500);
            Equal(0, TopMathSpans(oddDoc.Blocks.FirstBlock).Length);
            Equal(oddSlashes, AnswerRangeText(oddDoc.Blocks.FirstBlock));
        }

        static void TestAnswerTextGivesCodePrecedenceInsideBold()
        {
            var document = RenderAnswerText("**执行 `a**b $x^2$` 后继续**");
            var paragraph = (Paragraph)document.Blocks.FirstBlock;
            Equal("执行 a**b $x^2$ 后继续", AnswerRangeText(paragraph));
            var bold = (Bold)paragraph.Inlines.FirstInline;
            Equal(true, bold.Inlines.OfType<Run>().Any(run => run.Text == "a**b $x^2$" && run.FontFamily.Source.Contains("Consolas")));
        }

        static void TestAnswerTextKeepsInlineCodeAndLinkMarkupAsTexts()
        {
            var document = RenderAnswerText("**示例** ``a`b $x^2$``、`$HOME` [文本](https://invalid/) <Button/> \\" + "\n`未闭合");
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal("示例 a`b $x^2$、$HOME [文本](https://invalid/) <Button/> \\", AnswerRangeText(paragraphs[0]));
            Equal("`未闭合", AnswerRangeText(paragraphs[1]));
            Equal(2, paragraphs[0].Inlines.OfType<Run>().Count(run => run.FontFamily.Source.Contains("Consolas")));
            for (TextPointer position = document.ContentStart; position != null; position = position.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (position.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.ElementStart) continue;
                object element = position.GetAdjacentElement(LogicalDirection.Forward);
                Equal(false, element is Hyperlink || element is InlineUIContainer || element is BlockUIContainer);
            }
        }

        static void TestAnswerTextPreservesFortyThousandCharactersOfLiteralInput()
        {
            const string fragment = "$5 *oops ### <Run/> ";
            string input = string.Concat(Enumerable.Repeat(fragment, 1999)) + new string('界', 40000 - fragment.Length * 1999);
            var document = RenderAnswerText(input);
            Equal(input, AnswerRangeText(document.Blocks.FirstBlock));
        }
    }
}
