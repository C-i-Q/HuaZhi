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
        const string MathOperators = "+=<>*/×·÷±≤≥≠≈∈∞→←";
        static readonly FontFamily Code = new FontFamily("Consolas, Microsoft YaHei UI");
        static readonly Brush Highlight = MakeBrush(229, 245, 239);
        static readonly Brush Heading = MakeBrush(15, 81, 72);
        static readonly char[] BoldStops = { '*', '`' };
        static readonly char[] MathStops = { '$', '`' };
        static readonly Dictionary<string, string> MathSymbols = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "alpha", "α" }, { "beta", "β" }, { "gamma", "γ" }, { "delta", "δ" },
            { "theta", "θ" }, { "lambda", "λ" }, { "mu", "μ" }, { "pi", "π" },
            { "sigma", "σ" }, { "phi", "φ" }, { "omega", "ω" }, { "Delta", "Δ" },
            { "times", "×" }, { "cdot", "·" }, { "div", "÷" }, { "pm", "±" },
            { "le", "≤" }, { "leq", "≤" }, { "ge", "≥" }, { "geq", "≥" },
            { "ne", "≠" }, { "neq", "≠" }, { "approx", "≈" }, { "in", "∈" },
            { "infty", "∞" }, { "to", "→" }, { "rightarrow", "→" }, { "leftarrow", "←" }
        };

        public static void Render(FlowDocument document, string text)
        {
            document.Blocks.Clear();
            string[] lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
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
                        break;
                    }

                    var code = NewParagraph(document);
                    code.FontFamily = Code;
                    code.FontSize = 14;
                    code.LineHeight = 22;
                    code.Background = Highlight;
                    code.Padding = new Thickness(10, 7, 10, 7);
                    AddLiteralLines(code, lines, index + 1, close);
                    index = close;
                    continue;
                }

                if (content.TrimEnd() == "$$")
                {
                    int close = index + 1;
                    while (close < lines.Length && lines[close].Trim() != "$$" && FenceLength(lines[close].TrimStart()) == 0) close++;
                    if (close < lines.Length && lines[close].Trim() == "$$")
                    {
                        var paragraph = NewParagraph(document);
                        string formula = string.Join(" ", lines, index + 1, close - index - 1).Trim();
                        Span math = FormatMath(formula, paragraph.FontSize);
                        if (math != null) paragraph.Inlines.Add(math);
                        else AddLiteralLines(paragraph, lines, index, close + 1);
                        index = close;
                        continue;
                    }
                }

                int hashes = fence == '#' ? MarkerLength(content, 0) : 0;
                bool title = hashes > 0 && hashes <= 6 && hashes < content.TrimEnd().Length && char.IsWhiteSpace(content[hashes]);
                int bodyStart;
                string marker = ListMarker(content, out bodyStart);
                bool first = document.Blocks.Count == 0;
                Paragraph prose = NewParagraph(document);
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

        static bool Escaped(string text, int index)
        {
            int start = index;
            while (start > 0 && text[start - 1] == '\\') start--;
            return (index - start) % 2 != 0;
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
            int literal = 0;
            for (int index = 0; index < text.Length;)
            {
                char marker = text[index];
                if (marker != '`' && marker != '*' && marker != '$') { index++; continue; }
                int length = MarkerLength(text, index);
                int start = index + length;
                if (Escaped(text, index)) { index = start; continue; }

                Inline styled = null;
                int close = -1;
                if (marker == '`' && codeEnds[index] > start)
                {
                    close = codeEnds[index];
                    styled = new Run(text.Substring(start, close - start)) { Background = Highlight, FontFamily = Code };
                }
                else if (marker == '*' && length == 2)
                {
                    close = FindBoldEnd(text, start, codeEnds);
                    if (close > start && MarkerLength(text, close) == length && !Escaped(text, close))
                    {
                        var bold = new Bold();
                        AddInlines(bold.Inlines, text.Substring(start, close - start), fontSize);
                        styled = bold;
                    }
                }
                else if (marker == '$' && length <= 2 && start < text.Length &&
                    (length == 2 || (!char.IsWhiteSpace(text[start]) && (index == 0 || !IsAsciiWord(text[index - 1])))))
                {
                    close = text.IndexOfAny(MathStops, start);
                    if (close > start && text[close] == '$' && MarkerLength(text, close) == length && !Escaped(text, close) &&
                        (length == 2 || (!char.IsWhiteSpace(text[close - 1]) &&
                        (close + 1 == text.Length || !IsAsciiWord(text[close + 1])))))
                    {
                        if (close - start <= MaxFormulaLength)
                            styled = FormatMath(text.Substring(start, close - start).Trim(), fontSize);
                        // A matched but unsupported expression stays entirely literal.
                        if (styled == null) { index = close + length; continue; }
                    }
                }

                if (styled == null) { index = start; continue; }
                if (literal < index) inlines.Add(new Run(text.Substring(literal, index - literal)));
                inlines.Add(styled);
                literal = index = close + length;
            }
            if (literal < text.Length) inlines.Add(new Run(text.Substring(literal)));
        }

        static int FindBoldEnd(string text, int start, int[] codeEnds)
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
                index = !Escaped(text, index) && close > index + length ? close + length : index + length;
            }
            return -1;
        }

        // Deliberately small: construct WPF text only, and abandon the whole expression on unknown syntax.
        static Span FormatMath(string formula, double fontSize)
        {
            if (formula.Length == 0 || formula.Length > MaxFormulaLength) return null;
            var result = new Span();
            var plain = new StringBuilder();
            bool hasMath = formula.Length == 1 && char.IsLetter(formula[0]);
            bool canAttach = false;
            bool subscript = false, superscript = false;
            char closingBracket = '\0';
            for (int index = 0; index < formula.Length;)
            {
                char next = formula[index];
                if (next == '_' || next == '^')
                {
                    bool sub = next == '_';
                    if (!canAttach || (sub ? subscript : superscript)) return null;
                    index++;
                    string script = ReadScript(formula, ref index);
                    if (script == null) return null;
                    if (plain.Length > 0) result.Inlines.Add(new Run(plain.ToString()));
                    plain.Clear();
                    result.Inlines.Add(new Run(script)
                    {
                        FontSize = fontSize * 0.78,
                        BaselineAlignment = sub ? BaselineAlignment.Subscript : BaselineAlignment.Superscript
                    });
                    if (sub) subscript = true; else superscript = true;
                    hasMath = true;
                    continue;
                }

                if (next == '\\')
                {
                    string symbol = ReadSymbol(formula, ref index);
                    if (symbol == null) return null;
                    plain.Append(symbol);
                    canAttach = char.IsLetterOrDigit(symbol[0]);
                    hasMath = true;
                }
                else
                {
                    bool isOperator = MathOperators.IndexOf(next) >= 0;
                    if (!IsAsciiWord(next) && !char.IsWhiteSpace(next) && !isOperator && "-(),.[]|".IndexOf(next) < 0 &&
                        !(next >= 'Α' && next <= 'ω')) return null;

                    if (next == '(' || next == '[')
                    {
                        if (closingBracket != '\0') return null;
                        closingBracket = next == '(' ? ')' : ']';
                    }
                    else if (next == ')' || next == ']')
                    {
                        if (closingBracket != next) return null;
                        closingBracket = '\0';
                        hasMath = true;
                    }
                    plain.Append(next);
                    canAttach = IsAsciiWord(next) || next == ')' || next == ']' || (next >= 'Α' && next <= 'ω');
                    hasMath |= isOperator || (next == '-' && index > 0);
                    index++;
                }
                subscript = superscript = false;
            }
            // Bare amounts or words between dollar signs are ambiguous; keep their delimiters.
            if (closingBracket != '\0' || !hasMath) return null;
            if (plain.Length > 0) result.Inlines.Add(new Run(plain.ToString()));
            return result;
        }

        static string ReadScript(string text, ref int index)
        {
            if (index == text.Length) return null;
            if (text[index] == '\\') return ReadSymbol(text, ref index);
            if (text[index] != '{') return IsAsciiWord(text[index]) ? text[index++].ToString() : null;
            int start = ++index;
            if (index < text.Length && (text[index] == '+' || text[index] == '-')) index++;
            int atom = index;
            while (index < text.Length && IsAsciiWord(text[index])) index++;
            if (index == atom || index == text.Length || text[index] != '}') return null;
            string script = text.Substring(start, index - start);
            index++;
            return script;
        }

        static string ReadSymbol(string text, ref int index)
        {
            int start = ++index;
            while (index < text.Length && IsAsciiLetter(text[index])) index++;
            string symbol;
            return MathSymbols.TryGetValue(text.Substring(start, index - start), out symbol) ? symbol : null;
        }

        static bool IsAsciiLetter(char value)
        {
            return (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z');
        }

        static bool IsAsciiWord(char value)
        {
            return IsAsciiLetter(value) || IsDigit(value);
        }

        static bool IsDigit(char value)
        {
            return value >= '0' && value <= '9';
        }
    }
}
