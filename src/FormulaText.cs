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
            public bool IsSimpleAtom;
            public bool IsSimpleRadical;
            public bool IsPureInteger;
            public bool HasTopLevelSuperscript;
            public bool WrappedInParens;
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
                if (parsed == null || index != text.Length || parsed.Inlines.Count == 0 || !parsed.HasMath) return null;
                var span = new Span { FontFamily = MathFont };
                foreach (Inline inline in parsed.Inlines) span.Inlines.Add(inline);
                return span;
            }

            bool TakeNode()
            {
                nodes++;
                return nodes <= MaxNodes;
            }

            static bool IsWrappedByOuterBrackets(string slice)
            {
                if (slice.Length < 2) return false;
                char open = slice[0], close = slice[slice.Length - 1];
                if (!((open == '(' && close == ')') || (open == '[' && close == ']'))) return false;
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

            bool FollowedByFactor(int index, bool stopAtBrace)
            {
                int look = index;
                while (look < text.Length && char.IsWhiteSpace(text[look])) look++;
                if (look >= text.Length) return false;
                char next = text[look];
                if (stopAtBrace && next == '}') return false;
                if (IsAtomChar(next) || next == '(' || next == '[') return true;
                return IsOperandCommandAt(look);
            }

            bool IsOperandCommandAt(int look)
            {
                if (text[look] != '\\') return false;
                int end = look + 1;
                while (end < text.Length && IsAsciiLetter(text[end])) end++;
                string cmd = text.Substring(look + 1, end - look - 1);
                if (IsFractionCommand(cmd) || cmd == "sqrt" || cmd == "sum") return true;
                string symbol;
                return Symbols.TryGetValue(cmd, out symbol) && !IsOperatorText(symbol);
            }

            // Require an actual operand (allowing unary '-' and nested brackets), rejecting "(())", "(,)", "(+)", etc.
            bool HasValidSummand(int index, bool stopAtBrace)
            {
                int look = index;
                int depth = 0;
                bool seenMinus = false;
                while (look < text.Length)
                {
                    while (look < text.Length && char.IsWhiteSpace(text[look])) look++;
                    if (look >= text.Length) return false;
                    char next = text[look];
                    if (stopAtBrace && next == '}') return false;
                    if (next == '-')
                    {
                        if (seenMinus) return false;
                        seenMinus = true;
                        look++;
                        continue;
                    }
                    if (next == '(' || next == '[')
                    {
                        if (++depth > MaxDepth) return false;
                        seenMinus = false;
                        look++;
                        continue;
                    }
                    return IsAtomChar(next) || IsOperandCommandAt(look);
                }
                return false;
            }

            void TrimTrailingPlainSpace(StringBuilder plain)
            {
                while (plain.Length > 0 && char.IsWhiteSpace(plain[plain.Length - 1])) plain.Length--;
            }

            static bool IsFractionCommand(string command)
            {
                return command == "frac" || command == "dfrac" || command == "tfrac";
            }

            static bool IsDivisionChar(char ch)
            {
                return ch == '/' || ch == '÷';
            }

            // Track strictly the immediately preceding token; trim space only when inserting explicit multiplication dot.
            ParseResult ParseSequence(ref int index, bool stopAtBrace, int depth, double fontSize, bool isRoot)
            {
                if (depth > MaxDepth) return null;
                int seqStart = index;
                var result = new ParseResult();
                var plain = new StringBuilder();
                var brackets = new Stack<char>();
                // Track whether the immediately preceding non-space token was a factor, bare integer, or division sign.
                bool canAttach = false, prevNonSpaceCanEndFactor = false, prevNonSpaceIsPureInt = false;
                bool prevWasDot = false, prevWasDivision = false, prevHadWhitespace = false;
                bool hasSub = false, hasSup = false;
                bool seenContent = false, hasSpace = false;
                bool hasOuterOp = false, hasOuterFactorBreak = false;
                bool hasOuterFrac = false, hasOuterSqrt = false, hasOuterSum = false;
                bool hasOuterGroup = false, hasOuterSup = false;
                int outerAtomKind = 0; // 0 = none, 1 = digit run, 2 = single letter/symbol, 3 = multiple factors

                while (index < text.Length)
                {
                    char next = text[index];
                    if (stopAtBrace && next == '}') break;
                    if (next == '}' || next == '{') return null;

                    if (next == '_' || next == '^')
                    {
                        bool sub = next == '_';
                        if (!canAttach || (sub ? hasSub : hasSup)) return null;
                        index++;
                        FlushPlain(plain, result.Inlines);
                        Inline script = ReadScript(ref index, depth + 1, fontSize, sub);
                        if (script == null) return null;
                        result.Inlines.Add(script);
                        if (sub) hasSub = true; else { hasSup = true; if (brackets.Count == 0) hasOuterSup = true; }
                        result.HasMath = true;
                        prevNonSpaceCanEndFactor = true;
                        prevNonSpaceIsPureInt = prevWasDot = prevWasDivision = prevHadWhitespace = false;
                        continue;
                    }

                    if (next == '\\')
                    {
                        string command = ReadCommandName(ref index);
                        if (command.Length == 0) return null;

                        if (IsFractionCommand(command) || command == "sqrt" || command == "sum")
                        {
                            if (!TakeNode()) return null;
                            bool isFrac = IsFractionCommand(command);
                            bool precededByBareDigits = prevNonSpaceIsPureInt;
                            bool precededByFactor = prevNonSpaceCanEndFactor;
                            bool wrapAfterDivision = isFrac && prevWasDivision;
                            if (brackets.Count == 0 && seenContent)
                            {
                                if (prevHadWhitespace) hasSpace = true;
                                else if (outerAtomKind > 0 || hasOuterFrac || hasOuterSqrt) hasOuterFactorBreak = true;
                            }
                            if (isFrac || command == "sqrt")
                            {
                                if (isFrac)
                                {
                                    ParseResult num = ReadBraceGroup(ref index, depth + 1, fontSize);
                                    ParseResult den = num == null ? null : ReadBraceGroup(ref index, depth + 1, fontSize);
                                    if (den == null) return null;
                                    // Preserve literal text when a bare integer precedes a numeric fraction (mixed number).
                                    if (precededByBareDigits && num.IsPureInteger && den.IsPureInteger) return null;
                                    if (precededByFactor) TrimTrailingPlainSpace(plain);
                                    FlushPlain(plain, result.Inlines);
                                    if (precededByFactor) result.Inlines.Add(new Run("·"));
                                    AppendWrapped(result.Inlines, FormatFraction(num, den, fontSize), wrapAfterDivision);
                                    if (brackets.Count == 0) hasOuterFrac = true;
                                }
                                else
                                {
                                    ParseResult body = ReadBraceGroup(ref index, depth + 1, fontSize);
                                    if (body == null) return null;
                                    if (precededByFactor) TrimTrailingPlainSpace(plain);
                                    FlushPlain(plain, result.Inlines);
                                    if (precededByFactor) result.Inlines.Add(new Run("·"));
                                    AppendSqrt(result.Inlines, body, fontSize);
                                    if (brackets.Count == 0) hasOuterSqrt = true;
                                }
                                if (FollowedByFactor(index, stopAtBrace))
                                {
                                    SkipSpaces(ref index);
                                    result.Inlines.Add(new Run("·"));
                                    prevNonSpaceCanEndFactor = false;
                                }
                                else
                                {
                                    prevNonSpaceCanEndFactor = true;
                                }
                            }
                            else
                            {
                                Inline lower, upper;
                                if (!ReadSumLimits(ref index, depth + 1, fontSize, out lower, out upper)) return null;
                                if (!HasValidSummand(index, stopAtBrace)) return null;
                                if (lower != null || upper != null) SkipSpaces(ref index);
                                if (precededByFactor) TrimTrailingPlainSpace(plain);
                                FlushPlain(plain, result.Inlines);
                                if (precededByFactor) result.Inlines.Add(new Run("·"));
                                AppendSum(result.Inlines, lower, upper, fontSize);
                                if (brackets.Count == 0) hasOuterSum = true;
                                prevNonSpaceCanEndFactor = false;
                            }

                            result.HasMath = true;
                            canAttach = false;
                            hasSub = hasSup = false;
                            seenContent = true;
                            prevNonSpaceIsPureInt = prevWasDot = prevWasDivision = prevHadWhitespace = false;
                            continue;
                        }

                        string symbol;
                        if (!Symbols.TryGetValue(command, out symbol)) return null;
                        if (!TakeNode()) return null;
                        bool symIsOp = IsOperatorText(symbol);
                        if (brackets.Count == 0 && seenContent && prevHadWhitespace) hasSpace = true;
                        plain.Append(symbol);
                        if (brackets.Count == 0)
                        {
                            if (symIsOp) hasOuterOp = true;
                            else outerAtomKind = outerAtomKind == 0 ? 2 : 3;
                        }
                        canAttach = char.IsLetterOrDigit(symbol[0]);
                        prevNonSpaceCanEndFactor = !symIsOp;
                        prevNonSpaceIsPureInt = prevWasDot = prevHadWhitespace = false;
                        prevWasDivision = symbol == "÷";
                        result.HasMath = true;
                        hasSub = hasSup = false;
                        seenContent = true;
                        continue;
                    }

                    bool isOperator = MathOperators.IndexOf(next) >= 0;
                    if (!IsAtomChar(next) && !char.IsWhiteSpace(next) && !isOperator && "-(),.[]|".IndexOf(next) < 0)
                        return null;

                    if (next == '(' || next == '[')
                    {
                        if (brackets.Count >= MaxDepth) return null;
                        if (brackets.Count == 0)
                        {
                            if (seenContent && prevHadWhitespace) hasSpace = true;
                            hasOuterGroup = true;
                        }
                        brackets.Push(next == '(' ? ')' : ']');
                        plain.Append(next);
                        canAttach = prevNonSpaceCanEndFactor = prevNonSpaceIsPureInt = prevWasDot = prevWasDivision = prevHadWhitespace = false;
                        seenContent = true;
                    }
                    else if (next == ')' || next == ']')
                    {
                        if (brackets.Count == 0 || brackets.Pop() != next) return null;
                        plain.Append(next);
                        canAttach = prevNonSpaceCanEndFactor = true;
                        prevNonSpaceIsPureInt = prevWasDot = prevWasDivision = prevHadWhitespace = false;
                        result.HasMath = true;
                        seenContent = true;
                    }
                    else if (char.IsWhiteSpace(next))
                    {
                        if (seenContent) prevHadWhitespace = true;
                        plain.Append(next);
                        canAttach = false;
                    }
                    else
                    {
                        if (brackets.Count == 0 && seenContent && prevHadWhitespace) hasSpace = true;
                        if (brackets.Count == 0 && next == '.' && !seenContent) return null;
                        bool isAtom = IsAtomChar(next);
                        bool isDigit = IsDigit(next);
                        bool prevTokenWasInt = prevNonSpaceIsPureInt && !prevHadWhitespace;
                        // Keep track of whether the current token is strictly a bare integer (e.g. 2 or 12, not 2a or 1.2).
                        bool startsPureInt = isDigit && ((!prevNonSpaceCanEndFactor && !prevWasDot) || prevHadWhitespace || prevTokenWasInt);
                        plain.Append(next);
                        canAttach = prevNonSpaceCanEndFactor = isAtom;
                        prevNonSpaceIsPureInt = startsPureInt;
                        prevWasDot = next == '.';
                        prevWasDivision = IsDivisionChar(next);
                        if (isOperator || next == '-' || next == '|')
                        {
                            result.HasMath = true;
                            if (brackets.Count == 0) hasOuterOp = true;
                            prevNonSpaceCanEndFactor = false;
                            prevNonSpaceIsPureInt = false;
                        }
                        else if (next == ',')
                        {
                            if (brackets.Count == 0) hasOuterOp = true;
                            prevNonSpaceCanEndFactor = false;
                            prevNonSpaceIsPureInt = false;
                        }
                        else if (next == '.')
                        {
                            prevNonSpaceCanEndFactor = false;
                            prevNonSpaceIsPureInt = false;
                        }
                        else if (brackets.Count == 0)
                        {
                            if (isDigit) outerAtomKind = (outerAtomKind == 0 || outerAtomKind == 1) ? 1 : 3;
                            else if (isAtom) outerAtomKind = outerAtomKind == 0 ? 2 : 3;
                        }
                        seenContent = true;
                        prevHadWhitespace = false;
                    }
                    hasSub = hasSup = false;
                    index++;
                }

                if (brackets.Count != 0 || !seenContent) return null;
                FlushPlain(plain, result.Inlines);
                if (isRoot && text.Length == 1 && IsAsciiLetter(text[0])) result.HasMath = true;
                if (isRoot && !result.HasMath) return null;

                string slice = text.Substring(seqStart, index - seqStart).Trim();
                result.WrappedInParens = IsWrappedByOuterBrackets(slice);
                result.HasTopLevelSuperscript = hasOuterSup;
                bool cleanSequence = !hasOuterOp && !hasSpace && !hasOuterFactorBreak && !hasOuterGroup;
                bool pureAtomSequence = cleanSequence && !hasOuterFrac && !hasOuterSqrt && !hasOuterSum;
                result.IsPureInteger = IsPureIntegerText(slice);
                // Only a multi-digit number or a single variable/Greek symbol stays unparenthesized as an operand.
                result.IsSimpleAtom = pureAtomSequence && (outerAtomKind == 1 || outerAtomKind == 2);
                result.IsSimpleRadical = cleanSequence && hasOuterSqrt && !hasOuterFrac && !hasOuterSum && outerAtomKind == 0;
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
                if (depth > MaxDepth || index >= text.Length || !TakeNode()) return null;
                double scriptSize = fontSize * 0.78;
                BaselineAlignment align = sub ? BaselineAlignment.Subscript : BaselineAlignment.Superscript;

                if (text[index] == '\\')
                {
                    string symbol;
                    if (!Symbols.TryGetValue(ReadCommandName(ref index), out symbol)) return null;
                    return new Run(symbol) { FontSize = scriptSize, BaselineAlignment = align };
                }
                if (text[index] != '{')
                {
                    if (!IsAsciiWord(text[index])) return null;
                    return new Run(text[index++].ToString()) { FontSize = scriptSize, BaselineAlignment = align };
                }

                index++;
                int start = index;
                var content = new StringBuilder();
                var brackets = new Stack<char>();
                bool hasToken = false;
                while (index < text.Length && text[index] != '}')
                {
                    char ch = text[index];
                    if (ch == '\\')
                    {
                        string symbol;
                        if (!Symbols.TryGetValue(ReadCommandName(ref index), out symbol)) return null;
                        content.Append(symbol);
                        hasToken = true;
                        continue;
                    }
                    if (ch == '{' || ch == '_' || ch == '^') return null;
                    if (ch == '(' || ch == '[') brackets.Push(ch == '(' ? ')' : ']');
                    else if (ch == ')' || ch == ']') { if (brackets.Count == 0 || brackets.Pop() != ch) return null; }
                    else if (!IsAtomChar(ch) && "+-*/=<>.,".IndexOf(ch) < 0 && !char.IsWhiteSpace(ch)) return null;
                    content.Append(ch);
                    if (!char.IsWhiteSpace(ch)) hasToken = true;
                    index++;
                }
                if (brackets.Count != 0 || !hasToken || index == start || index >= text.Length || text[index] != '}') return null;
                index++;
                var span = new Span { FontSize = scriptSize, BaselineAlignment = align };
                span.Inlines.Add(new Run(content.ToString()));
                return span;
            }

            bool ReadSumLimits(ref int index, int depth, double fontSize, out Inline lower, out Inline upper)
            {
                lower = upper = null;
                while (true)
                {
                    SkipSpaces(ref index);
                    if (index >= text.Length || (text[index] != '_' && text[index] != '^')) break;
                    bool sub = text[index++] == '_';
                    if (sub ? lower != null : upper != null) return false;
                    Inline script = ReadScript(ref index, depth, fontSize, sub);
                    if (script == null) return false;
                    if (sub) lower = script; else upper = script;
                }
                return true;
            }

            static void AppendWrapped(List<Inline> target, IEnumerable<Inline> inlines, bool wrap)
            {
                if (wrap) target.Add(new Run("("));
                foreach (Inline inline in inlines) target.Add(inline);
                if (wrap) target.Add(new Run(")"));
            }

            static List<Inline> FormatFraction(ParseResult numerator, ParseResult denominator, double fontSize)
            {
                var target = new List<Inline>();
                bool wrapNum = !numerator.WrappedInParens && !numerator.IsSimpleAtom && !numerator.IsSimpleRadical;
                bool wrapDen = !denominator.WrappedInParens && !denominator.IsSimpleAtom;
                AppendWrapped(target, numerator.Inlines, wrapNum);
                target.Add(new Run(FractionSlash) { FontSize = fontSize });
                AppendWrapped(target, denominator.Inlines, wrapDen);
                return target;
            }

            static void AppendSqrt(List<Inline> target, ParseResult body, double fontSize)
            {
                target.Add(new Run("√") { FontSize = fontSize });
                bool wrap = !body.WrappedInParens && (!body.IsSimpleAtom || body.HasTopLevelSuperscript);
                AppendWrapped(target, body.Inlines, wrap);
            }

            static void AppendSum(List<Inline> target, Inline lower, Inline upper, double fontSize)
            {
                target.Add(new Run("∑") { FontSize = fontSize * 1.12 });
                if (lower != null) target.Add(lower);
                if (upper != null) target.Add(upper);
                if (lower != null || upper != null) target.Add(new Run(" "));
            }
        }

        static bool IsAtomChar(char value)
        {
            return IsAsciiWord(value) || (value >= 'Α' && value <= 'ω');
        }

        static bool IsAsciiLetter(char value)
        {
            return (value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z');
        }

        static bool IsAsciiWord(char value)
        {
            return IsAsciiLetter(value) || IsDigit(value);
        }

        static bool IsPureIntegerText(string value)
        {
            if (value.Length == 0) return false;
            for (int i = 0; i < value.Length; i++)
                if (!IsDigit(value[i])) return false;
            return true;
        }

        static bool IsDigit(char value)
        {
            return value >= '0' && value <= '9';
        }
    }
}
