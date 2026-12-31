using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace HuaZhi
{
    static class FormulaText
    {
        public const int MaxLength = 256;
        const int MaxDepth = 4;
        const int MaxNodes = 96;
        const string MathOperators = "+=<>*/×·÷±≤≥≠≈∈∞→←";
        const string FractionSlash = "⁄";
        static readonly FontFamily MathFont = new FontFamily("Cambria Math, Segoe UI Symbol, Microsoft YaHei UI");
        static readonly Dictionary<string, string> Symbols = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "alpha", "α" }, { "beta", "β" }, { "gamma", "γ" }, { "delta", "δ" },
            { "theta", "θ" }, { "lambda", "λ" }, { "mu", "μ" }, { "pi", "π" },
            { "sigma", "σ" }, { "phi", "φ" }, { "omega", "ω" }, { "Delta", "Δ" },
            { "times", "×" }, { "cdot", "·" }, { "div", "÷" }, { "pm", "±" },
            { "le", "≤" }, { "leq", "≤" }, { "ge", "≥" }, { "geq", "≥" },
            { "ne", "≠" }, { "neq", "≠" }, { "approx", "≈" }, { "in", "∈" },
            { "infty", "∞" }, { "to", "→" }, { "rightarrow", "→" }, { "leftarrow", "←" }
        };

        // Produces selectable WPF text inlines only; any unsupported or malformed syntax returns null.
        public static Span Format(string formula, double fontSize)
        {
            if (string.IsNullOrEmpty(formula) || formula.Length > MaxLength) return null;
            var parser = new Parser(formula, fontSize);
            Span result = parser.ParseRoot();
            if (result == null) return null;
            result.Tag = formula;
            return result;
        }

        sealed class ParseResult
        {
            public readonly List<Inline> Inlines = new List<Inline>();
            public bool HasMath;
            public bool NeedsParensAsOperand;
            public bool ContainsFraction;
            public bool ContainsSum;
            public bool ContainsTopLevelScript;
            public bool StartsWithSign;
            public bool WrappedInParens;
            public bool CanBeUnwrappedAtom;
        }

        sealed class Parser
        {
            readonly string text;
            readonly double baseFontSize;
            int nodes;

            public Parser(string formula, double fontSize)
            {
                text = formula;
                baseFontSize = fontSize;
            }

            public Span ParseRoot()
            {
                int index = 0;
                ParseResult parsed = ParseSequence(ref index, false, 0, baseFontSize, true);
                if (parsed == null || index != text.Length || parsed.Inlines.Count == 0) return null;
                // Bare amounts or words between dollar signs are ambiguous; keep their delimiters.
                if (!parsed.HasMath) return null;
                var span = new Span { FontFamily = MathFont };
                foreach (Inline inline in parsed.Inlines) span.Inlines.Add(inline);
                return span;
            }

            bool TakeNode()
            {
                nodes++;
                return nodes <= MaxNodes;
            }

            static bool StartsAndEndsWithMatchingOuterParens(string slice)
            {
                if (slice.Length < 2) return false;
                char first = slice[0];
                char last = slice[slice.Length - 1];
                if (!((first == '(' && last == ')') || (first == '[' && last == ']'))) return false;
                int depth = 0;
                for (int i = 0; i < slice.Length; i++)
                {
                    char c = slice[i];
                    if (c == '(' || c == '[') depth++;
                    else if (c == ')' || c == ']') depth--;
                    if (depth == 0 && i < slice.Length - 1) return false;
                }
                return depth == 0;
            }

            ParseResult ParseSequence(ref int index, bool stopAtBrace, int depth, double fontSize, bool isRoot)
            {
                if (depth > MaxDepth) return null;
                int seqStart = index;
                var result = new ParseResult();
                var plain = new StringBuilder();
                var brackets = new Stack<char>();
                bool canAttach = false;
                bool subscript = false, superscript = false;
                bool hasOuterOp = false;
                bool hasWhitespaceBetweenTokens = false;
                bool pendingWhitespace = false;
                bool seenNonWhitespace = false;
                bool lastWasPrefix = false;
                int outerGroupCount = 0;
                int outerWordChars = 0;
                bool hasOuterUnarySign = false;
                bool hasTopLevelFrac = false;
                bool hasTopLevelSqrt = false;
                bool hasTopLevelSum = false;
                bool hasTopLevelScript = false;

                while (index < text.Length)
                {
                    char next = text[index];
                    if (stopAtBrace && next == '}') break;
                    if (next == '}' || next == '{') return null;

                    if (next == '_' || next == '^')
                    {
                        bool sub = next == '_';
                        if (!canAttach || (sub ? subscript : superscript)) return null;
                        index++;
                        FlushPlain(plain, result.Inlines);
                        Inline script = ReadScript(ref index, depth + 1, fontSize, sub);
                        if (script == null) return null;
                        result.Inlines.Add(script);
                        if (sub) subscript = true; else superscript = true;
                        result.HasMath = true;
                        if (brackets.Count == 0 && !sub) hasTopLevelScript = true;
                        pendingWhitespace = false;
                        lastWasPrefix = false;
                        continue;
                    }

                    if (next == '\\')
                    {
                        string command = ReadCommandName(ref index);
                        if (command.Length == 0) return null;

                        if (command == "frac")
                        {
                            if (!TakeNode()) return null;
                            if (pendingWhitespace && seenNonWhitespace && brackets.Count == 0) hasWhitespaceBetweenTokens = true;
                            FlushPlain(plain, result.Inlines);
                            ParseResult num = ReadBraceGroup(ref index, depth + 1, fontSize);
                            if (num == null) return null;
                            ParseResult den = ReadBraceGroup(ref index, depth + 1, fontSize);
                            if (den == null) return null;
                            AppendFraction(result.Inlines, num, den, fontSize);
                            result.HasMath = true;
                            result.ContainsFraction = true;
                            if (brackets.Count == 0) hasTopLevelFrac = true;
                            canAttach = false;
                            subscript = superscript = false;
                            seenNonWhitespace = true;
                            pendingWhitespace = false;
                            lastWasPrefix = false;
                            continue;
                        }
                        if (command == "sqrt")
                        {
                            if (!TakeNode()) return null;
                            if (pendingWhitespace && seenNonWhitespace && brackets.Count == 0) hasWhitespaceBetweenTokens = true;
                            FlushPlain(plain, result.Inlines);
                            ParseResult body = ReadBraceGroup(ref index, depth + 1, fontSize);
                            if (body == null) return null;
                            AppendSqrt(result.Inlines, body, fontSize);
                            result.HasMath = true;
                            result.ContainsFraction |= body.ContainsFraction;
                            result.ContainsSum |= body.ContainsSum;
                            if (brackets.Count == 0) hasTopLevelSqrt = true;
                            canAttach = false;
                            subscript = superscript = false;
                            seenNonWhitespace = true;
                            pendingWhitespace = false;
                            lastWasPrefix = false;
                            continue;
                        }
                        if (command == "sum")
                        {
                            if (!TakeNode()) return null;
                            if (pendingWhitespace && seenNonWhitespace && brackets.Count == 0) hasWhitespaceBetweenTokens = true;
                            FlushPlain(plain, result.Inlines);
                            Inline lower = null, upper = null;
                            if (!ReadSumLimits(ref index, depth + 1, fontSize, out lower, out upper)) return null;
                            // A sum must be followed by a summand so truncated "\sum_{i=1}^{n}" stays literal.
                            int look = index;
                            while (look < text.Length && char.IsWhiteSpace(text[look])) look++;
                            if (look >= text.Length || (stopAtBrace && text[look] == '}')) return null;
                            // Avoid keeping duplicate space before the summand when limits already emit one separator.
                            if (lower != null || upper != null) index = look;
                            AppendSum(result.Inlines, lower, upper, fontSize);
                            result.HasMath = true;
                            result.ContainsSum = true;
                            if (brackets.Count == 0) hasTopLevelSum = true;
                            canAttach = false;
                            subscript = superscript = false;
                            seenNonWhitespace = true;
                            pendingWhitespace = false;
                            lastWasPrefix = true;
                            continue;
                        }

                        string symbol;
                        if (!Symbols.TryGetValue(command, out symbol)) return null;
                        if (!TakeNode()) return null;
                        if (pendingWhitespace && seenNonWhitespace && brackets.Count == 0) hasWhitespaceBetweenTokens = true;
                        plain.Append(symbol);
                        bool symIsOp = IsOperatorText(symbol);
                        canAttach = char.IsLetterOrDigit(symbol[0]);
                        result.HasMath = true;
                        subscript = superscript = false;
                        if (brackets.Count == 0)
                        {
                            if (symIsOp)
                            {
                                if (!seenNonWhitespace && symbol == "±") hasOuterUnarySign = true;
                                else hasOuterOp = true;
                            }
                            else outerWordChars++;
                        }
                        seenNonWhitespace = true;
                        pendingWhitespace = false;
                        lastWasPrefix = symIsOp;
                        continue;
                    }

                    bool isOperator = MathOperators.IndexOf(next) >= 0;
                    if (!IsAsciiWord(next) && !char.IsWhiteSpace(next) && !isOperator && "-(),.[]|".IndexOf(next) < 0 &&
                        !(next >= 'Α' && next <= 'ω')) return null;

                    if (next == '(' || next == '[')
                    {
                        if (brackets.Count >= MaxDepth) return null;
                        if (pendingWhitespace && seenNonWhitespace && brackets.Count == 0) hasWhitespaceBetweenTokens = true;
                        if (brackets.Count == 0) outerGroupCount++;
                        brackets.Push(next == '(' ? ')' : ']');
                        plain.Append(next);
                        canAttach = false;
                        seenNonWhitespace = true;
                        pendingWhitespace = false;
                        lastWasPrefix = true;
                    }
                    else if (next == ')' || next == ']')
                    {
                        if (brackets.Count == 0 || brackets.Pop() != next) return null;
                        plain.Append(next);
                        canAttach = true;
                        result.HasMath = true;
                        seenNonWhitespace = true;
                        pendingWhitespace = false;
                        lastWasPrefix = false;
                    }
                    else if (char.IsWhiteSpace(next))
                    {
                        if (seenNonWhitespace) pendingWhitespace = true;
                        plain.Append(next);
                        canAttach = false;
                    }
                    else
                    {
                        if (pendingWhitespace && seenNonWhitespace && brackets.Count == 0) hasWhitespaceBetweenTokens = true;
                        plain.Append(next);
                        canAttach = IsAsciiWord(next) || (next >= 'Α' && next <= 'ω');
                        bool isSign = (next == '-' || next == '+') && (!seenNonWhitespace || lastWasPrefix);
                        if (isOperator || (next == '-' && seenNonWhitespace) || (next == '-' && !seenNonWhitespace))
                        {
                            result.HasMath = true;
                            if (brackets.Count == 0)
                            {
                                if (isSign && !seenNonWhitespace) hasOuterUnarySign = true;
                                else hasOuterOp = true;
                            }
                            lastWasPrefix = true;
                        }
                        else if (next == '|')
                        {
                            result.HasMath = true;
                            if (brackets.Count == 0) hasOuterOp = true;
                            lastWasPrefix = false;
                        }
                        else
                        {
                            if (brackets.Count == 0)
                            {
                                if (next == ',') hasOuterOp = true;
                                else if (next == '.' && !seenNonWhitespace) return null;
                                else if (IsAsciiWord(next) || (next >= 'Α' && next <= 'ω')) outerWordChars++;
                            }
                            lastWasPrefix = isSign;
                        }
                        seenNonWhitespace = true;
                        pendingWhitespace = false;
                    }
                    subscript = superscript = false;
                    index++;
                }

                if (brackets.Count != 0) return null;
                FlushPlain(plain, result.Inlines);
                if (isRoot && text.Length == 1 && IsAsciiLetter(text[0])) result.HasMath = true;
                if (!seenNonWhitespace) return null;

                // For fractions inside a sum, avoid gluing the summand to the upper limit; wrap single unary-sign atoms.
                string slice = text.Substring(seqStart, index - seqStart).Trim();
                result.StartsWithSign = hasOuterUnarySign;
                result.ContainsTopLevelScript = hasTopLevelScript;
                result.WrappedInParens = StartsAndEndsWithMatchingOuterParens(slice);

                // Treat a single monomial (e.g. x, a_i, 2a, 3b^2, c_1, \alpha) as atomic without extra parens;
                // wrap anything with operators, whitespace-separated tokens, fractions, sums, or leading signs.
                bool singleCompound = (hasTopLevelFrac ? 1 : 0) + (hasTopLevelSqrt ? 1 : 0) + (hasTopLevelSum ? 1 : 0) == 1 &&
                    outerWordChars == 0 && outerGroupCount == 0 && !hasOuterOp && !hasOuterUnarySign && !hasWhitespaceBetweenTokens;
                bool pureMonomial = !hasOuterOp && !hasOuterUnarySign && !hasWhitespaceBetweenTokens &&
                    !hasTopLevelFrac && !hasTopLevelSqrt && !hasTopLevelSum && outerGroupCount == 0 && outerWordChars > 0;
                result.NeedsParensAsOperand = !(pureMonomial || result.WrappedInParens);
                result.CanBeUnwrappedAtom = pureMonomial || (singleCompound && hasTopLevelSqrt && !hasTopLevelFrac && !hasTopLevelSum);
                // Keep "\sqrt{a_i+b}" unwrapped as a numerator in "\frac{\sqrt{a_i+b}}{c^2}"; wrap "\sqrt{x^2}" inside "\sqrt{...}".
                if (singleCompound && hasTopLevelSqrt && !hasTopLevelFrac && !hasTopLevelSum)
                    result.ContainsTopLevelScript = false;

                if (isRoot && !result.HasMath && text.Length > 1) return null;
                return result;
            }

            static bool IsOperatorText(string symbol)
            {
                return symbol == "+" || symbol == "-" || symbol == "±" || symbol == "×" || symbol == "·" ||
                    symbol == "÷" || symbol == "=" || symbol == "≤" || symbol == "≥" || symbol == "≠" ||
                    symbol == "≈" || symbol == "∈" || symbol == "→" || symbol == "←";
            }

            static void FlushPlain(StringBuilder plain, List<Inline> target)
            {
                if (plain.Length == 0) return;
                target.Add(new Run(plain.ToString()));
                plain.Clear();
            }

            string ReadCommandName(ref int index)
            {
                int start = ++index;
                while (index < text.Length && IsAsciiLetter(text[index])) index++;
                return text.Substring(start, index - start);
            }

            void SkipSpaces(ref int index)
            {
                while (index < text.Length && char.IsWhiteSpace(text[index])) index++;
            }

            ParseResult ReadBraceGroup(ref int index, int depth, double fontSize)
            {
                if (depth > MaxDepth) return null;
                SkipSpaces(ref index);
                if (index >= text.Length || text[index] != '{') return null;
                index++;
                int start = index;
                ParseResult inner = ParseSequence(ref index, true, depth, fontSize, false);
                if (inner == null || index == start || index >= text.Length || text[index] != '}') return null;
                index++;
                return inner;
            }

            Inline ReadScript(ref int index, int depth, double fontSize, bool sub)
            {
                if (depth > MaxDepth || index >= text.Length) return null;
                if (!TakeNode()) return null;
                double scriptSize = fontSize * 0.78;
                BaselineAlignment align = sub ? BaselineAlignment.Subscript : BaselineAlignment.Superscript;

                if (text[index] == '\\')
                {
                    string command = ReadCommandName(ref index);
                    string symbol;
                    if (!Symbols.TryGetValue(command, out symbol)) return null;
                    return new Run(symbol) { FontSize = scriptSize, BaselineAlignment = align };
                }

                if (text[index] != '{')
                {
                    if (!IsAsciiWord(text[index])) return null;
                    return new Run(text[index++].ToString()) { FontSize = scriptSize, BaselineAlignment = align };
                }

                index++;
                int start = index;
                var span = new Span { FontSize = scriptSize, BaselineAlignment = align };
                var content = new StringBuilder();
                int nestedBrackets = 0;
                bool allowAny = false;
                while (index < text.Length && text[index] != '}')
                {
                    char ch = text[index];
                    if (ch == '\\')
                    {
                        string cmd = ReadCommandName(ref index);
                        string symbol;
                        if (!Symbols.TryGetValue(cmd, out symbol)) return null;
                        content.Append(symbol);
                        allowAny = true;
                        continue;
                    }
                    if (ch == '{' || ch == '_' || ch == '^') return null;
                    if (ch == '(' || ch == '[') nestedBrackets++;
                    else if (ch == ')' || ch == ']') { nestedBrackets--; if (nestedBrackets < 0) return null; }
                    else if (!IsAsciiWord(ch) && "+-*/=<>.,".IndexOf(ch) < 0 && !char.IsWhiteSpace(ch) && !(ch >= 'Α' && ch <= 'ω'))
                    {
                        return null;
                    }
                    content.Append(ch);
                    if (!char.IsWhiteSpace(ch)) allowAny = true;
                    index++;
                }
                if (nestedBrackets != 0 || !allowAny || index == start || index >= text.Length || text[index] != '}') return null;
                index++;
                span.Inlines.Add(new Run(content.ToString()));
                return span;
            }

            bool ReadSumLimits(ref int index, int depth, double fontSize, out Inline lower, out Inline upper)
            {
                lower = upper = null;
                bool seenSub = false, seenSup = false;
                while (true)
                {
                    SkipSpaces(ref index);
                    if (index >= text.Length) break;
                    char marker = text[index];
                    if (marker != '_' && marker != '^') break;
                    bool sub = marker == '_';
                    if (sub ? seenSub : seenSup) return false;
                    index++;
                    Inline script = ReadScript(ref index, depth, fontSize, sub);
                    if (script == null) return false;
                    if (sub) { lower = script; seenSub = true; }
                    else { upper = script; seenSup = true; }
                }
                return true;
            }

            static void AppendFraction(List<Inline> target, ParseResult numerator, ParseResult denominator, double fontSize)
            {
                bool wrapNum = numerator.NeedsParensAsOperand && !numerator.CanBeUnwrappedAtom;
                bool wrapDen = denominator.NeedsParensAsOperand && !denominator.CanBeUnwrappedAtom;
                if (denominator.ContainsFraction || denominator.ContainsSum) wrapDen = true;
                if (numerator.ContainsFraction || numerator.ContainsSum) wrapNum = true;
                // Wrap compound fractions/sums and signed terms; keep monomials and simple radicals unwrapped.
                if (numerator.ContainsFraction || numerator.ContainsSum) wrapNum = true;
                if (denominator.ContainsFraction || denominator.ContainsSum) wrapDen = true;
                if (numerator.StartsWithSign) wrapNum = true;
                if (denominator.StartsWithSign) wrapDen = true;
                if (numerator.WrappedInParens) wrapNum = false;
                if (denominator.WrappedInParens) wrapDen = false;

                if (wrapNum) target.Add(new Run("("));
                foreach (Inline inline in numerator.Inlines) target.Add(inline);
                if (wrapNum) target.Add(new Run(")"));
                target.Add(new Run(FractionSlash) { FontSize = fontSize });
                if (wrapDen) target.Add(new Run("("));
                foreach (Inline inline in denominator.Inlines) target.Add(inline);
                if (wrapDen) target.Add(new Run(")"));
            }

            static void AppendSqrt(List<Inline> target, ParseResult body, double fontSize)
            {
                target.Add(new Run("√") { FontSize = fontSize });
                bool wrap = body.NeedsParensAsOperand || body.ContainsFraction || body.ContainsSum || body.ContainsTopLevelScript || body.StartsWithSign;
                if (body.WrappedInParens) wrap = false;
                if (wrap) target.Add(new Run("("));
                foreach (Inline inline in body.Inlines) target.Add(inline);
                if (wrap) target.Add(new Run(")"));
            }

            static void AppendSum(List<Inline> target, Inline lower, Inline upper, double fontSize)
            {
                target.Add(new Run("∑") { FontSize = fontSize * 1.12 });
                if (lower != null) target.Add(lower);
                if (upper != null) target.Add(upper);
                if (lower != null || upper != null) target.Add(new Run(" "));
            }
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
