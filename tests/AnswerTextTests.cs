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

            // Mixed CJK and ASCII inside formulas stays literal if unsupported? Wait: check behavior.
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
                "残缺 $\\frac{a}{}$、$\\frac{a}$、$\\sqrt{}$、$\\sum_{i=1}^{n}$。\n" +
                "过深 $" + deep + "$。\n" +
                "未知 $\\frac{\\unknown}{b}$ 和 $\\sqrt{\\text{x}}$。\n" +
                "超长 $" + overLimit + "$。\n" +
                "边界 $" + exactLimit + "$。";
            var document = RenderAnswerText(input);
            AssertNoUiContainers(document);
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(8, paragraphs.Length);

            var p0Spans = TopMathSpans(paragraphs[0]);
            Equal(2, p0Spans.Length);
            Equal(@"x_1^2 + \alpha", (string)p0Spans[0].Tag);
            Equal(@"\frac{a}{b}", (string)p0Spans[1].Tag);

            Equal("粗体 a⁄b 和 \\(x^2\\) 与 $\\sqrt{x}$。", AnswerRangeText(paragraphs[1]));
            var bold = (Bold)paragraphs[1].Inlines.FirstInline;
            Equal(@"\frac{a}{b}", (string)bold.Inlines.OfType<Span>().Single().Tag);

            Equal("价格 $5 和 $12-$20，未闭合 \\(\\frac{a}{b} 和 \\[x^2。", AnswerRangeText(paragraphs[2]));
            Equal("残缺 $\\frac{a}{}$、$\\frac{a}$、$\\sqrt{}$、$\\sum_{i=1}^{n}$。", AnswerRangeText(paragraphs[3]));
            Equal("过深 $" + deep + "$。", AnswerRangeText(paragraphs[4]));
            Equal("未知 $\\frac{\\unknown}{b}$ 和 $\\sqrt{\\text{x}}$。", AnswerRangeText(paragraphs[5]));
            Equal("超长 $" + overLimit + "$。", AnswerRangeText(paragraphs[6]));

            var p7Spans = TopMathSpans(paragraphs[7]);
            Equal(1, p7Spans.Length);
            Equal(exactLimit, (string)p7Spans[0].Tag);

            // Reject single-line \[...\] opening immediately followed by whitespace? No, valid math allows spaces.
            // Ensure oversized matched $...$ keeps literal text and does not crash or misparse.
            var oversizedDoc = RenderAnswerText("前 $" + new string('x', 260) + " \\frac{a}{b}$ 后");
            Equal("前 $" + new string('x', 260) + " \\frac{a}{b}$ 后", AnswerRangeText(oversizedDoc.Blocks.FirstBlock));

            // Multi-line display formula, unclosed display block, empty display block, invalid subscript, and layout check.
            var edgeDoc = RenderAnswerText("多行\n\\[\na^2 +\nb^2\n\\]\n未完成\n\\[\n\\frac{a}{b}\n\n空 $$ $$ 与 $a_{}$。");
            AssertNoUiContainers(edgeDoc);
            var edgeParagraphs = edgeDoc.Blocks.Cast<Paragraph>().ToArray();
            Equal(6, edgeParagraphs.Length);
            Equal(@"a^2 + b^2", (string)TopMathSpans(edgeParagraphs[1]).Single().Tag);
            Equal("未完成", AnswerRangeText(edgeParagraphs[2]));
            Equal("\\[", AnswerRangeText(edgeParagraphs[3]));
            Equal(@"\frac{a}{b}", AnswerRangeText(edgeParagraphs[4]));
            Equal("空 $$ $$ 与 $a_{}$。", AnswerRangeText(edgeParagraphs[5]));

            // Measure/arrange inside a narrow 340 DIP RichTextBox to verify pure text layout without exceptions or clipping errors.
            var viewer = new RichTextBox(RenderAnswerText("公式 $\\frac{a+b}{c-d} + \\sqrt{x^2+y^2} + \\sum_{i=1}^{n} \\frac{x_i}{n}$。"));
            viewer.Measure(new Size(340, 260));
            viewer.Arrange(new Rect(0, 0, 340, 260));
            viewer.UpdateLayout();
            Equal(true, viewer.ExtentHeight > 0 || viewer.Document.Blocks.Count == 1);

            // Also test old simple inline/display math gets Span.Tag without delimiters.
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
                "已带括号 $\\frac{(a+b)}{c}$ 与 $\\frac{a}{(b+c)}$。";
            var document = RenderAnswerText(input);
            AssertNoUiContainers(document);
            var paragraphs = document.Blocks.Cast<Paragraph>().ToArray();
            Equal(5, paragraphs.Length);
            Equal("负号 (-a)⁄b、√(-x)、√(x2) 与 √(a⁄b)。", AnswerRangeText(paragraphs[0]));
            Equal("空白乘法 (a b)⁄c 与 a⁄(b c)。", AnswerRangeText(paragraphs[1]));
            Equal("嵌套求和 ∑i=1n 1⁄i2 与 1⁄n∑i=1n xi。", AnswerRangeText(paragraphs[2]));
            Equal("求根公式 x = (-b ± √(b2 - 4ac))⁄2a。", AnswerRangeText(paragraphs[3]));
            Equal("已带括号 (a+b)⁄c 与 a⁄(b+c)。", AnswerRangeText(paragraphs[4]));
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
