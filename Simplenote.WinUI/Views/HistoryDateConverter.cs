using Microsoft.UI.Xaml.Data;
using Simplenote.WinUI.ViewModels;

namespace Simplenote.WinUI.Views
{
    /// <summary>What the history slider's thumb tooltip says: when the version under it was made.</summary>
    internal sealed partial class HistoryDateConverter(NoteHistoryViewModel history) : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            // The view model owns the wording, so this converter needs no localizer of its own.
            return value is double position && history.VersionAt(position) is { } version
                ? history.WhenLabel(version)
                : string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }
}
