using Simplenote.Core.Models;

namespace Simplenote.WinUI.Models
{
    /// <summary>
    /// What each writing tool is called, on screen.
    /// </summary>
    /// <remarks>
    /// The name belongs here rather than beside the prompts in Simplenote.Core, for the same reason
    /// the find status moved: the Core project has no business knowing which language the window is
    /// in. The prompts themselves stay English — they are addressed to the model, not to the reader.
    /// </remarks>
    public static class WritingToolNames
    {
        /// <summary>The resource key naming a tool.</summary>
        /// <param name="tool">The tool.</param>
        /// <returns>The key, to resolve through the localizer.</returns>
        public static string Key(WritingTool tool)
        {
            return tool switch
            {
                WritingTool.Write => LocalizationKeys.WritingTools.Write,
                WritingTool.Rewrite => LocalizationKeys.WritingTools.Rewrite,
                WritingTool.Summarize => LocalizationKeys.WritingTools.Summarize,
                WritingTool.MakeShorter => LocalizationKeys.WritingTools.MakeShorter,
                WritingTool.MakeLonger => LocalizationKeys.WritingTools.MakeLonger,
                WritingTool.ToneFormal => LocalizationKeys.WritingTools.ToneFormal,
                WritingTool.ToneCasual => LocalizationKeys.WritingTools.ToneCasual,
                WritingTool.ToneInspirational => LocalizationKeys.WritingTools.ToneInspirational,
                WritingTool.ToneHumorous => LocalizationKeys.WritingTools.ToneHumorous,
                WritingTool.FormatParagraph => LocalizationKeys.WritingTools.FormatParagraph,
                WritingTool.FormatList => LocalizationKeys.WritingTools.FormatList,
                WritingTool.FormatBusiness => LocalizationKeys.WritingTools.FormatBusiness,
                WritingTool.FormatAcademic => LocalizationKeys.WritingTools.FormatAcademic,
                WritingTool.FormatMarketing => LocalizationKeys.WritingTools.FormatMarketing,
                WritingTool.FormatPoetry => LocalizationKeys.WritingTools.FormatPoetry,
                _ => throw new ArgumentOutOfRangeException(nameof(tool), tool, null),
            };
        }

        /// <summary>A tool's name in the language in use.</summary>
        /// <param name="tool">The tool.</param>
        /// <returns>The name.</returns>
        public static string Name(WritingTool tool)
        {
            return App.Localizer[Key(tool)];
        }
    }
}
