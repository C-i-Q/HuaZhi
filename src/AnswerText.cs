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
        const int MaxFormulaLength = 256;
        static readonly FontFamily Code = new FontFamily("Consolas, Microsoft YaHei UI");
        static readonly Brush Highlight = MakeBrush(229, 245, 239);
        static readonly Brush Heading = MakeBrush(15, 81, 72);
        static readonly char[] BoldStops = { '*', '`' };
        static readonly char[] MathStops = { '$', '`' };

        public static void Render(FlowDocument document, string text)
        {
            document.Blocks.Clear();
            bool hasBlocks = false;
            string[] lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int[] displayEnds = FindDisplayEnds(lines);
            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                string content = line.TrimStart();
                if (string.IsNullOrWhiteSpace(content)) continue;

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
                        AddLiteralLines(NewParagraph(document), lines, index, close);
                        hasBlocks = true;
                        break;
                    }

                    var code = NewParagraph(document);
                    code.FontFamily = Code;
                    code.FontSize = 14;
                    code.LineHeight = 22;
                    code.Background = Highlight;
                    code.Padding = new Thickness(10, 7, 10, 7);
                    AddLiteralLines(code, lines, index + 1, close);
                    hasBlocks = true;
                    index = close;
                    continue;
                }

                int displayClose = displayEnds == null ? -1 : displayEnds[index];
                if (displayClose > index)
                {
                    var paragraph = NewParagraph(document);
                    string formula = string.Join(" ", lines, index + 1, displayClose - index - 1).Trim();
                    Span math = FormulaText.Format(formula, paragraph.FontSize);
                    if (math != null) paragraph.Inlines.Add(math);
                    else AddLiteralLines(paragraph, lines, index, displayClose + 1);
                    hasBlocks = true;
                    index = displayClose;
                    continue;
                }

                int hashes = fence == '#' ? MarkerLength(content, 0) : 0;
                bool title = hashes > 0 && hashes <= 6 && hashes < content.TrimEnd().Length && char.IsWhiteSpace(content[hashes]);
                int bodyStart;
                string marker = ListMarker(content, out bodyStart);
                bool first = !hasBlocks;
                Paragraph prose = NewParagraph(document);
                hasBlocks = true;
                if (title || (first && marker == null && content.Length <= 44))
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
                AddInlines(prose.Inlines, content, prose.FontSize);
            }
        }

        static Brush MakeBrush(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }

        static Paragraph NewParagraph(FlowDocument document)
        {
            var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 11), LineHeight = 26 };
            document.Blocks.Add(paragraph);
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

        static void AddLiteralLines(Paragraph paragraph, string[] lines, int start, int end)
        {
            for (int index = start; index < end; index++)
            {
                if (index > start) paragraph.Inlines.Add(new LineBreak());
                if (lines[index].Length > 0) paragraph.Inlines.Add(new Run(lines[index]));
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

        static int[] BuildBackslashRunParity(string text)
        {
            if (text.IndexOf('\\') < 0) return null;
            var oddBefore = new int[text.Length];
            int run = 0;
            for (int index = 0; index < text.Length; index++)
            {
                oddBefore[index] = run & 1;
                run = text[index] == '\\' ? run + 1 : 0;
            }
            return oddBefore;
        }

        static int[] BuildBracketCloserEnds(string text, char opener, char closer, int[] oddSlash, out bool[] hasInteriorOpener)
        {
            string closePattern = closer == ')' ? "\\)" : "\\]";
            hasInteriorOpener = null;
            if (text.IndexOf(closePattern, StringComparison.Ordinal) < 0) return null;
            var ends = new int[text.Length];
            hasInteriorOpener = new bool[text.Length];
            int nextClose = -1, nextOpen = -1;
            for (int index = text.Length - 1; index >= 0; index--)
            {
                if (text[index] == '`')
                {
                    nextClose = nextOpen = -1;
                }
                else if (index + 1 < text.Length && text[index] == '\\' && (oddSlash == null || oddSlash[index] == 0))
                {
                    if (text[index + 1] == closer) nextClose = index;
                    else if (text[index + 1] == opener) nextOpen = index;
                }
                ends[index] = nextClose;
                hasInteriorOpener[index] = nextOpen >= index && nextClose > nextOpen;
            }
            return ends;
        }

        static bool IsEscaped(int[] oddSlash, int index)
        {
            return oddSlash != null && oddSlash[index] != 0;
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

        static void AddInlines(InlineCollection inlines, string text, double fontSize)
        {
            int[] codeEnds = CodeEnds(text);
            int[] oddSlash = BuildBackslashRunParity(text);
            int[] parenEnds = null, bracketEnds = null;
            bool[] parenNested = null, bracketNested = null;
            bool checkedParen = false, checkedBracket = false;
            int literal = 0;
            for (int index = 0; index < text.Length;)
            {
                char marker = text[index];
                if (marker != '`' && marker != '*' && marker != '$' && marker != '\\') { index++; continue; }
                if (marker == '\\')
                {
                    if (index + 1 >= text.Length || IsEscaped(oddSlash, index))
                    {
                        // Skip an entire backslash run when consecutive backslashes cannot open a delimiter.
                        while (index + 1 < text.Length && text[index + 1] == '\\') index++;
                        index++;
                        continue;
                    }
                    char opener = text[index + 1];
                    if (opener != '(' && opener != '[') { index++; continue; }
                }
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
                        AddInlines(bold.Inlines, text.Substring(start, close - start), fontSize);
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
                        if (close - start <= MaxFormulaLength)
                            styled = FormulaText.Format(text.Substring(start, close - start).Trim(), fontSize);
                        // A matched but unsupported expression stays entirely literal.
                        if (styled == null) { index = close + length; continue; }
                    }
                    else if (close >= start && close - start > MaxFormulaLength)
                    {
                        // Skip over an oversized matched span so interior symbols cannot be misparsed.
                        index = close + length;
                        continue;
                    }
                }
                else if (marker == '\\' && start < text.Length)
                {
                    char opener = text[index + 1];
                    int[] ends;
                    bool[] nested;
                    if (opener == '(')
                    {
                        if (!checkedParen) { parenEnds = BuildBracketCloserEnds(text, '(', ')', oddSlash, out parenNested); checkedParen = true; }
                        ends = parenEnds;
                        nested = parenNested;
                    }
                    else
                    {
                        if (!checkedBracket) { bracketEnds = BuildBracketCloserEnds(text, '[', ']', oddSlash, out bracketNested); checkedBracket = true; }
                        ends = bracketEnds;
                        nested = bracketNested;
                    }
                    close = ends == null ? -1 : ends[start];
                    if (close > start)
                    {
                        if (nested[start])
                        {
                            // An earlier opener before the closer was unclosed; keep it literal and let the inner one match.
                            index = start;
                            continue;
                        }
                        if (close - start <= MaxFormulaLength)
                            styled = FormulaText.Format(text.Substring(start, close - start).Trim(), fontSize);
                        // A matched but unsupported or oversized expression stays entirely literal.
                        if (styled == null) { index = close + length; continue; }
                    }
                }

                if (styled == null) { index = marker == '\\' ? index + 1 : start; continue; }
                if (literal < index) inlines.Add(new Run(text.Substring(literal, index - literal)));
                inlines.Add(styled);
                literal = index = close + length;
            }
            if (literal < text.Length) inlines.Add(new Run(text.Substring(literal)));
        }

        static int FindDollarMathEnd(string text, int start, int length, int[] oddSlash)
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

        static int FindBoldEnd(string text, int start, int[] codeEnds, int[] oddSlash)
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
