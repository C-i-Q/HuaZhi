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

        readonly List<Part> parts = new List<Part>();
        public readonly string Text;

        public AnswerQuote(TextSelection selection, int limit)
        {
            string plain = selection.Text.Trim();
            if (plain.Length == 0 || plain.Length > limit) { Text = plain; return; }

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
                AddLiteral(cursor,element.ContentStart);
                parts.Add(new Part { Content=(string)element.Tag, Math=true });
                cursor = p = element.ContentEnd;
            }
            AddLiteral(cursor,selection.End);
            var source = new StringBuilder();
            foreach (var part in parts)
            {
                if (part.Math) source.Append('$').Append(part.Content).Append('$');
                else source.Append(part.Content);
            }
            Text = source.ToString().Trim();
        }

        static bool HasText(TextPointer start, TextPointer end)
        {
            return start.CompareTo(end)<0 && new TextRange(start,end).Text.Length!=0;
        }

        void AddLiteral(TextPointer start, TextPointer end)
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
