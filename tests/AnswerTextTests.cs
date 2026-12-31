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
                + "保留 $\\frac{a_i}{b}$、$x^{i+1}$、$$\\begin{matrix}x\\end{matrix}$$。\n"
                + "还没写完 $x^2\n没有结尾的 `code 和 **强调\n"
                + "```js\n  const price = '$12';";
            var document = RenderAnswerText(input);
            string actual = new TextRange(document.ContentStart, document.ContentEnd).Text;
            Equal(input, actual.Replace("\r\n", "\n").TrimEnd('\n'));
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
