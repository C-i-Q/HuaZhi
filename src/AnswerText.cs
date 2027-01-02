using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace HuaZhi
{
    static class AnswerText
    {
        static readonly FontFamily Code = new FontFamily("Consolas, Microsoft YaHei UI");
        static readonly Brush Highlight = MakeBrush(232, 245, 239);
        static readonly Brush CodePaper = MakeBrush(241, 248, 245);
        static readonly Brush CodeEdge = MakeBrush(210, 232, 222);
        static readonly Brush Heading = MakeBrush(12, 76, 65);
        static readonly char[] SentenceStops = { '。','！','？','!','?' };
        static readonly char[] BoldStops = { '*', '`' };
        static readonly char[] MathStops = { '$', '`' };
        // Keep the original delimiter and line breaks only where the normalized math
        // stored on Span.Tag cannot reproduce the source for a plain-text copy.
        internal static readonly DependencyProperty FormulaSource = DependencyProperty.RegisterAttached(
            "FormulaSource",typeof(string),typeof(AnswerText));

        public static void Render(FlowDocument document, string text)
        {
            Render(document.Blocks,text);
        }

        public static void Render(BlockCollection blocks, string text)
        {
            Render(blocks,text,-1);
        }

        // Resolve just the reader's current character, not a per-character map of the whole answer.
        // Keep the element until it is attached: a pointer inside a detached Bold is not stable.
        sealed class ReadingMark
        {
            public int Line, Column;
            TextElement target;
            int offset;

            public ReadingMark(string source, int position)
            {
                for (int i=0; i<position && i<source.Length; i++)
                {
                    if (source[i]!='\r' && source[i]!='\n') { Column++; continue; }
                    if (source[i]!='\n' || i==0 || source[i-1]!='\r') Line++;
                    Column=0;
                }
            }

            public void Locate(TextElement element, int index=0, bool closingMarker=false)
            {
                if (target!=null) return;
                // A closing delimiter can start a wrapped line. Stay at the last rendered
                // character even when the bold span ends in code or typeset math.
                if (closingMarker)
                {
                    while (element is Span && ((Span)element).Inlines.LastInline!=null)
                        element=((Span)element).Inlines.LastInline;
                    index=int.MaxValue;
                }
                target=element;
                var run=element as Run;
                if (run!=null)
                {
                    offset=Math.Max(0,Math.Min(index,run.Text.Length-1));
                    if (offset>0 && char.IsLowSurrogate(run.Text[offset])) offset--;
                }
            }

            public TextPointer Position()
            {
                return target==null ? null : target.ContentStart.GetPositionAtOffset(offset,LogicalDirection.Forward);
            }
        }

        public static TextPointer Render(BlockCollection blocks, string text, int sourceOffset)
        {
            blocks.Clear();
            bool hasBlocks = false;
            text = text ?? "";
            var mark = sourceOffset<0 ? null : new ReadingMark(text,sourceOffset);
            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int[] displayEnds = FindDisplayEnds(lines);
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                string content = line.TrimStart();
                if (string.IsNullOrWhiteSpace(content))
                {
                    // Empty source lines collapse into paragraph spacing. Prefer the next real line.
                    if (mark!=null && mark.Line==index) { mark.Line++; mark.Column=0; }
                    continue;
                }

                char fence = content[0];
                int fenceLength = FenceLength(content);
                if (fenceLength > 0)
                {
                    int close = index + 1;
                    // A list item's fence may be indented further than an ordinary top-level fence.
                    int indent = Math.Max(3, line.Length - content.Length);
                    while (close < lines.Length && !ClosesFence(lines[close], fence, fenceLength, indent)) close++;
                    if (close == lines.Length)
                    {
                        AddLiteralLines(NewParagraph(blocks), lines, index, close,mark);
                        break;
                    }

                    var code = NewParagraph(blocks);
                    code.FontFamily = Code;
                    code.FontSize = 14;
                    code.LineHeight = 22;
                    code.Background = CodePaper;
                    code.BorderBrush = CodeEdge;
                    code.BorderThickness = new Thickness(1);
                    code.Padding = new Thickness(10, 7, 10, 7);
                    AddLiteralLines(code, lines, index + 1, close,mark);
                    if (mark!=null && (mark.Line==index || mark.Line==close))
                        mark.Locate(mark.Line==close && code.Inlines.LastInline!=null ? (TextElement)code.Inlines.LastInline : code);
                    hasBlocks = true;
                    index = close;
                    continue;
                }

                int displayClose = displayEnds == null ? -1 : displayEnds[index];
                if (displayClose > index)
                {
                    var paragraph = NewParagraph(blocks);
                    string formula = string.Join(" ", lines, index + 1, displayClose - index - 1);
                    int position=-1;
                    if (mark!=null && mark.Line>index && mark.Line<displayClose)
                    {
                        position=mark.Column;
                        for (int row=index+1;row<mark.Line;row++) position+=lines[row].Length+1;
                    }
                    Span math = FormatFormula(formula,paragraph.FontSize,mark,position);
                    if (math != null)
                    {
                        math.SetValue(FormulaSource,string.Join("\r\n",lines,index,displayClose-index+1).Trim());
                        paragraph.Inlines.Add(math);
                        if (mark!=null && mark.Line>=index && mark.Line<=displayClose)
                            mark.Locate(math,0,mark.Line==displayClose);
                    }
                    else AddLiteralLines(paragraph, lines, index, displayClose + 1,mark);
                    hasBlocks = true;
                    index = displayClose;
                    continue;
                }

                int hashes = fence == '#' ? MarkerLength(content, 0) : 0;
                bool title = hashes > 0 && hashes <= 6 && hashes < content.TrimEnd().Length && char.IsWhiteSpace(content[hashes]);
                int bodyStart;
                string marker = ListMarker(content, out bodyStart);
                bool first = !hasBlocks;
                Paragraph prose = NewParagraph(blocks);
                hasBlocks = true;
                if (title || (first && marker == null && IsLeadSentence(content)))
                {
                    prose.FontWeight = FontWeights.SemiBold;
                    prose.FontSize = 17;
                    prose.Foreground = Heading;
                }
                if (title) content = content.Substring(hashes).TrimStart();
                else if (marker != null)
                {
                    SetListIndent(prose, marker, line.Length - content.Length);
                    content = content.Substring(bodyStart);
                }
                var here=mark!=null && mark.Line==index ? mark : null;
                if (here!=null) here.Column=Math.Max(0,here.Column-(line.Length-content.Length));
                AddInlines(prose.Inlines, content, prose.FontSize,here);
                if (here!=null) here.Locate(prose);
            }
            return mark==null ? null : mark.Position();
        }

        static bool IsLeadSentence(string content)
        {
            if (content.Length>36) return false;
            int end = content.IndexOfAny(SentenceStops);
            return end<0 || end==content.TrimEnd('*',' ').Length-1;
        }

        static Brush MakeBrush(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }

        static Paragraph NewParagraph(BlockCollection blocks)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 11), LineHeight = 26 };
            blocks.Add(paragraph);
            return paragraph;
        }

        static int FenceLength(string content)
        {
            if (content.Length == 0 || (content[0] != '`' && content[0] != '~')) return 0;
            int count = MarkerLength(content, 0);
            if (count < 3 || (content[0] == '`' && content.IndexOf('`', count) >= 0)) return 0;
            return count;
        }

        static bool ClosesFence(string line, char fence, int count, int indent)
        {
            int start = 0;
            while (start < indent && start < line.Length && char.IsWhiteSpace(line[start])) start++;
            if (line.Length - start < count || line[start] != fence) return false;
            int length = MarkerLength(line, start);
            return length >= count && string.IsNullOrWhiteSpace(line.Substring(start + length));
        }

        static void AddLiteralLines(Paragraph paragraph, string[] lines, int start, int end, ReadingMark mark)
        {
            for (int index = start; index < end; index++)
            {
                if (index > start) paragraph.Inlines.Add(new LineBreak());
                if (lines[index].Length > 0) paragraph.Inlines.Add(new Run(lines[index]));
                if (mark!=null && mark.Line==index)
                    mark.Locate((TextElement)paragraph.Inlines.LastInline ?? paragraph,mark.Column);
            }
        }

        static string ListMarker(string text, out int bodyStart)
        {
            int end = 1;
            string marker = "•";
            if (text[0] != '-' && text[0] != '*' && text[0] != '+')
            {
                int digit = 0;
                while (digit < text.Length && digit < 9 && IsDigit(text[digit])) digit++;
                end = digit + 1;
                marker = digit > 0 && end < text.Length && (text[digit] == '.' || text[digit] == ')')
                    ? text.Substring(0, end) : null;
            }
            bodyStart = end;
            if (marker == null || end >= text.Length || !char.IsWhiteSpace(text[end])) return null;
            while (bodyStart < text.Length && char.IsWhiteSpace(text[bodyStart])) bodyStart++;
            return bodyStart < text.Length ? marker : null;
        }

        static void SetListIndent(Paragraph paragraph, string marker, int leadingSpaces)
        {
            string prefix = marker + "  ";
            var typeface = new Typeface(paragraph.FontFamily, paragraph.FontStyle, paragraph.FontWeight, paragraph.FontStretch);
            var label = new FormattedText(prefix, CultureInfo.CurrentUICulture, paragraph.FlowDirection,
                typeface, paragraph.FontSize, Brushes.Black, 1.0);
            double width = label.WidthIncludingTrailingWhitespace;
            paragraph.Margin = new Thickness(width + Math.Min(leadingSpaces * 4.0, 24), 0, 0, 5);
            paragraph.TextIndent = -width;
            paragraph.Inlines.Add(new Run(prefix));
        }

        static int MarkerLength(string text, int start)
        {
            int end = start + 1;
            while (end < text.Length && text[end] == text[start]) end++;
            return end - start;
        }

        // Precompute matching display math closers in one backward pass so unclosed blocks stay linear.
        static int[] FindDisplayEnds(string[] lines)
        {
            int[] ends = null;
            int nextDollar = -1, nextBracket = -1;
            for (int index = lines.Length - 1; index >= 0; index--)
            {
                string trimmed = lines[index].Trim();
                if (FenceLength(trimmed) > 0)
                {
                    nextDollar = nextBracket = -1;
                    continue;
                }
                if (trimmed == "$$")
                {
                    if (nextDollar > index)
                    {
                        if (ends == null) ends = new int[lines.Length];
                        ends[index] = nextDollar;
                    }
                    nextDollar = index;
                }
                else if (trimmed == "\\[")
                {
                    if (nextBracket > index)
                    {
                        if (ends == null) ends = new int[lines.Length];
                        ends[index] = nextBracket;
                    }
                    nextBracket = -1;
                }
                else if (trimmed == "\\]")
                {
                    nextBracket = index;
                }
            }
            return ends;
        }

        static bool[] BuildBackslashRunParity(string text)
        {
            if (text.IndexOf('\\') < 0) return null;
            var oddBefore = new bool[text.Length];
            for (int i=1; i<text.Length; i++) oddBefore[i] = text[i-1]=='\\' && !oddBefore[i-1];
            return oddBefore;
        }

        // Match only the nearest unescaped opener of each kind. An unclosed opener stays literal
        // and cannot consume a later formula. Never pair delimiters across inline code.
        static int[] BracketMathEnds(string text, bool[] oddSlash)
        {
            if (oddSlash == null) return null;
            int[] ends = null;
            int paren = -1, bracket = -1;
            for (int i=0; i+1<text.Length; i++)
            {
                if (text[i]=='`') paren = bracket = -1;
                if (text[i]!='\\' || oddSlash[i]) continue;
                char marker = text[i+1];
                if (marker=='(') { paren=i; continue; }
                if (marker=='[') { bracket=i; continue; }
                int open = marker==')' ? paren : marker==']' ? bracket : -1;
                if (open<0) continue;
                if (ends==null) ends=new int[text.Length];
                ends[open]=i;
                if (marker==')') paren=-1; else bracket=-1;
            }
            return ends;
        }

        static bool IsEscaped(bool[] oddSlash, int index)
        {
            return oddSlash != null && oddSlash[index];
        }

        // Index matching backtick runs once, so even unequal/unclosed runs take linear time.
        static int[] CodeEnds(string text)
        {
            if (text.IndexOf('`') < 0) return null;
            var ends = new int[text.Length];
            var nextByLength = new Dictionary<int, int>();
            for (int end = text.Length - 1; end >= 0; end--)
            {
                if (text[end] != '`') continue;
                int start = end;
                while (start > 0 && text[start - 1] == '`') start--;
                int length = end - start + 1;
                nextByLength.TryGetValue(length, out ends[start]);
                nextByLength[length] = start;
                end = start;
            }
            return ends;
        }

        static Span FormatFormula(string source, double fontSize, ReadingMark mark, int position)
        {
            if (position<0 || position>=source.Length) return FormulaText.Format(source.Trim(),fontSize);
            string body=source.TrimStart();
            var anchor=new FormulaText.SourceMark(position-(source.Length-body.Length));
            var math=FormulaText.Format(body.TrimEnd(),fontSize,anchor);
            if (math!=null && anchor.Target!=null) mark.Locate(anchor.Target,anchor.Offset);
            return math;
        }

        static void AddInlines(InlineCollection inlines, string text, double fontSize, ReadingMark mark, int origin=0)
        {
            int column=mark==null ? -1 : mark.Column-origin;
            int[] codeEnds = CodeEnds(text);
            bool[] oddSlash = BuildBackslashRunParity(text);
            int[] brackets = BracketMathEnds(text,oddSlash);
            int literal = 0;
            for (int index = 0; index < text.Length;)
            {
                char marker = text[index];
                if (marker != '`' && marker != '*' && marker != '$' && marker != '\\') { index++; continue; }
                if (marker == '\\' && (brackets==null || brackets[index]==0)) { index++; continue; }
                int length = marker == '\\' ? 2 : MarkerLength(text, index);
                int start = index + length;
                if (marker != '\\' && IsEscaped(oddSlash, index)) { index = start; continue; }

                Inline styled = null;
                int close = -1;
                if (marker == '`' && codeEnds[index] > start)
                {
                    close = codeEnds[index];
                    styled = new Run(text.Substring(start, close - start)) { Background = Highlight, FontFamily = Code };
                }
                else if (marker == '*' && length == 2)
                {
                    close = FindBoldEnd(text, start, codeEnds, oddSlash);
                    if (close > start && MarkerLength(text, close) == length && !IsEscaped(oddSlash, close))
                    {
                        var bold = new Bold();
                        AddInlines(bold.Inlines, text.Substring(start, close - start), fontSize,mark,origin+start);
                        styled = bold;
                    }
                }
                else if (marker == '$' && length <= 2 && start < text.Length &&
                    (length == 2 || (!char.IsWhiteSpace(text[start]) && (index == 0 || !IsAsciiWord(text[index - 1])))))
                {
                    close = FindDollarMathEnd(text, start, length, oddSlash);
                    if (close > start &&
                        (length == 2 || (!char.IsWhiteSpace(text[close - 1]) &&
                        (close + 1 == text.Length || !IsAsciiWord(text[close + 1])))))
                    {
                        if (close - start <= FormulaText.MaxLength)
                            styled = FormatFormula(text.Substring(start,close-start),fontSize,mark,column-start);
                        // A matched but unsupported expression stays entirely literal.
                        if (styled == null) { index = close + length; continue; }
                    }
                }
                else if (marker == '\\')
                {
                    close = brackets[index];
                    if (close > start && close - start <= FormulaText.MaxLength)
                        styled = FormatFormula(text.Substring(start,close-start),fontSize,mark,column-start);
                    if (styled == null) { index = close + length; continue; }
                }

                if (styled == null) { index = start; continue; }
                if (marker=='\\' || (marker=='$' && length==2))
                    styled.SetValue(FormulaSource,text.Substring(index,close+length-index));
                if (literal < index)
                {
                    inlines.Add(new Run(text.Substring(literal, index - literal)));
                    if (column>=literal && column<index) mark.Locate(inlines.LastInline,column-literal);
                }
                inlines.Add(styled);
                if (column>=index && column<close+length) mark.Locate(styled,column-start,column>=close);
                literal = index = close + length;
            }
            if (literal < text.Length)
            {
                inlines.Add(new Run(text.Substring(literal)));
                if (column>=literal && column<text.Length) mark.Locate(inlines.LastInline,column-literal);
            }
        }

        static int FindDollarMathEnd(string text, int start, int length, bool[] oddSlash)
        {
            for (int close = text.IndexOfAny(MathStops, start); close >= 0;)
            {
                if (text[close] == '`') return -1;
                if (!IsEscaped(oddSlash, close))
                {
                    int run = MarkerLength(text, close);
                    if (run == length) return close;
                    close += run;
                }
                else close++;
                if (close >= text.Length) break;
                close = text.IndexOfAny(MathStops, close);
            }
            return -1;
        }

        static int FindBoldEnd(string text, int start, int[] codeEnds, bool[] oddSlash)
        {
            for (int index = text.IndexOfAny(BoldStops, start); index >= 0; index = text.IndexOfAny(BoldStops, index))
            {
                if (text[index] == '*')
                {
                    // A lone multiplication sign in a formula cannot end a bold span.
                    if (index + 1 < text.Length && text[index + 1] == '*') return index;
                    index++;
                    continue;
                }
                int length = MarkerLength(text, index);
                int close = codeEnds[index];
                index = !IsEscaped(oddSlash, index) && close > index + length ? close + length : index + length;
            }
            return -1;
        }

        static bool IsAsciiWord(char value)
        {
            return IsAsciiLetter(value) || IsDigit(value);
        }

        static bool IsAsciiLetter(char value)
        {
            return (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z');
        }

        static bool IsDigit(char value)
        {
            return value >= '0' && value <= '9';
        }
    }
}
