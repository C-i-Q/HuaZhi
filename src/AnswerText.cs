using System;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace HuaZhi
{
    static class AnswerText
    {
        static readonly Regex Inline = new Regex(@"\*\*([^*\n]+)\*\*|`([^`\n]+)`");
        static readonly FontFamily Code = new FontFamily("Consolas, Microsoft YaHei UI");
        static readonly Brush Highlight = new SolidColorBrush(Color.FromRgb(229, 245, 239));

        public static void Render(FlowDocument document, string text)
        {
            document.Blocks.Clear();
            bool code = false;
            foreach (string line in text.Replace("\r", "").Split('\n'))
            {
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) { code = !code; continue; }
                if (!code && string.IsNullOrWhiteSpace(line)) continue;
                var p = new Paragraph { Margin = new Thickness(0, 0, 0, code ? 0 : 11), LineHeight = code ? 22 : 26 };
                if (code)
                {
                    p.FontFamily = Code;
                    p.FontSize = 14;
                    p.Background = Highlight;
                    p.Inlines.Add(new Run(line));
                }
                else
                {
                    string content = line.Trim();
                    if (document.Blocks.Count == 0 && content.Length <= 44)
                    {
                        p.FontWeight = FontWeights.SemiBold;
                        p.FontSize = 17;
                        p.Foreground = new SolidColorBrush(Color.FromRgb(15, 81, 72));
                    }
                    if (content.StartsWith("#", StringComparison.Ordinal) && content.TrimStart('#').StartsWith(" ", StringComparison.Ordinal))
                    {
                        p.FontWeight = FontWeights.SemiBold;
                        p.FontSize = 17;
                        content = content.TrimStart('#', ' ');
                    }
                    if (content.StartsWith("- ") || content.StartsWith("* ")) content = "•  " + content.Substring(2);
                    int position = 0;
                    foreach (Match match in Inline.Matches(content))
                    {
                        if (match.Index > position) p.Inlines.Add(new Run(content.Substring(position, match.Index - position)));
                        if (match.Groups[1].Success) p.Inlines.Add(new Bold(new Run(match.Groups[1].Value)));
                        else p.Inlines.Add(new Run(match.Groups[2].Value) { Background = Highlight, FontFamily = Code });
                        position = match.Index + match.Length;
                    }
                    if (position < content.Length) p.Inlines.Add(new Run(content.Substring(position)));
                }
                document.Blocks.Add(p);
            }
        }
    }
}
