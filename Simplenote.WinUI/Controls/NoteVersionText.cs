using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Simplenote.Core.Editing;

namespace Simplenote.WinUI.Controls
{
    /// <summary>
    /// Shows a version of a note in a RichTextBlock, looking like the editor (larger title, Markdown headings,
    /// checkboxes) but read-only by nature, so nothing has to be kept from being edited.
    /// </summary>
    internal static class NoteVersionText
    {
        // As in NoteEditor: the title, then heading levels 1 to 6
        private const double TitleScale = 1.6;
        private static readonly double[] _headingScales = [1.4, 1.25, 1.15, 1.05, 1.05, 1.05];
        private static readonly FontFamily _checkboxFont = new("Segoe Fluent Icons");

        public static void Show(RichTextBlock block, string content, bool markdown)
        {
            block.Blocks.Clear();
            string[] lines = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            bool checkboxes = EditorDisplay.CanShowCheckboxes(content);
            double size = block.FontSize;

            for (int index = 0; index < lines.Length; index++)
            {
                string line = lines[index];
                int level = markdown && index > 0 ? MarkdownLines.HeadingLevel(line) : 0;
                double scale = index == 0 ? TitleScale : level > 0 ? _headingScales[level - 1] : 1;
                Paragraph paragraph = new()
                {
                    FontSize = size * scale,
                    FontWeight = index == 0 || level > 0 ? FontWeights.SemiBold : FontWeights.Normal,
                    Margin = new Thickness(0, 0, 0, index == 0 ? size * 0.5 : 0),
                };

                AddRuns(paragraph, checkboxes ? EditorDisplay.ToDisplay(line, checkboxes: true) : line);
                block.Blocks.Add(paragraph);
            }
        }

        private static void AddRuns(Paragraph paragraph, string text)
        {
            if (text.Length == 0)
            {
                // An empty paragraph would take no height, unlike an empty line in the editor
                paragraph.Inlines.Add(new Run { Text = "​" });
                return;
            }

            int start = 0;
            for (int index = 0; index <= text.Length; index++)
            {
                bool isCheckbox = index < text.Length && EditorDisplay.IsCheckbox(text[index]);
                if (index == text.Length || isCheckbox)
                {
                    if (index > start)
                    {
                        paragraph.Inlines.Add(new Run { Text = text[start..index] });
                    }

                    if (isCheckbox)
                    {
                        paragraph.Inlines.Add(new Run { Text = text[index].ToString(), FontFamily = _checkboxFont });
                    }

                    start = index + 1;
                }
            }
        }
    }
}
