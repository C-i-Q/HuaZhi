using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Documents;

namespace HuaZhi
{
    // Snapshot a selection once. A retry must quote the same words even after the reader moves on.
    sealed class AnswerQuote
    {
        struct Part
        {
            public string Content;
            public bool Math;
        }

        readonly List<Part> parts;
        public readonly string Text;

        public AnswerQuote(TextSelection selection, int limit)
        {
            // A WPF paragraph can contribute a final CRLF. Leading spaces and tabs can
            // be meaningful (in particular on the first line of a code selection).
            string plain = selection.Text.Trim('\r','\n');
            if (string.IsNullOrWhiteSpace(plain)) { Text=""; return; }
            if (plain.Length > limit) { Text = plain; return; }
            parts = ReadParts(selection);
            Text = Source(parts).Trim('\r','\n');
        }

        // Let WPF prepare the normal rich formats. Only plain text needs the source
        // of a whole formula, and copying has neither a quote limit nor trimming.
        public static string CopyWithFormulas(TextSelection selection)
        {
            var selected=ReadParts(selection,true);
            return selected==null ? null : Source(selected);
        }

        static List<Part> ReadParts(TextSelection selection, bool onlyWithMath=false)
        {
            var parts=new List<Part>();
            // Plain WPF text loses the distinction between n_i^2 and ni2. Restore the source
            // only for complete expressions; never extend a selection to include adjacent text.
            var cursor = selection.Start;
            for (var p = cursor; p != null && p.CompareTo(selection.End)<0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
                var element = p.Parent as Inline;
                while (element != null && !(element is Span && element.Tag is string)) element = element.Parent as Inline;
                if (element == null) continue;
                if (HasText(element.ContentStart,selection.Start) || HasText(selection.End,element.ContentEnd)) continue;
                AddLiteral(parts,cursor,element.ContentStart);
                var original=onlyWithMath ? (string)element.GetValue(AnswerText.FormulaSource) : null;
                parts.Add(new Part { Content=original ?? (string)element.Tag, Math=original==null });
                cursor = p = element.ContentEnd;
            }
            if (onlyWithMath && parts.Count==0) return null;
            AddLiteral(parts,cursor,selection.End);
            return parts;
        }

        static string Source(List<Part> parts)
        {
            var source = new StringBuilder();
            foreach (var part in parts)
            {
                if (part.Math) source.Append('$').Append(part.Content).Append('$');
                else source.Append(part.Content);
            }
            return source.ToString();
        }

        static bool HasText(TextPointer start, TextPointer end)
        {
            return start.CompareTo(end)<0 && new TextRange(start,end).Text.Length!=0;
        }

        static void AddLiteral(List<Part> parts, TextPointer start, TextPointer end)
        {
            if (start.CompareTo(end)>=0) return;
            string content = new TextRange(start,end).Text;
            if (content.Length>0) parts.Add(new Part { Content=content });
        }

        public void AddCaption(Paragraph title)
        {
            title.Inlines.Add(new Run(" · “"));
            AddPreview(title.Inlines,title.FontSize);
            title.Inlines.Add(new Run("”"));
        }

        public void AddPreview(InlineCollection inlines, double size)
        {
            int remaining = 48;
            for (int i=0; i<parts.Count; i++)
            {
                var part = parts[i];
                string text = part.Content;
                if (i==0) text = text.TrimStart();
                if (i==parts.Count-1) text = text.TrimEnd();
                if (text.Length==0) continue;
                if (remaining<=0) { inlines.Add(new Run("…")); break; }
                if (part.Math)
                {
                    // Typeset only known math. Do not interpret literal Markdown selected inside code.
                    inlines.Add(FormulaText.Format(text,size));
                }
                else
                {
                    text = text.Replace("\r\n"," ").Replace('\r',' ').Replace('\n',' ');
                    if (text.Length>remaining)
                    {
                        if (char.IsHighSurrogate(text[remaining-1])) remaining--;
                        inlines.Add(new Run(text.Substring(0,remaining)+"…"));
                        break;
                    }
                    inlines.Add(new Run(text));
                }
                remaining -= text.Length;
            }
        }
    }
}
