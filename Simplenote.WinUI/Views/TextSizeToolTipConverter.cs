using System.Globalization;
using Microsoft.UI.Xaml.Data;
using Simplenote.WinUI.Models;

namespace Simplenote.WinUI.Views
{
    /// <summary>What the text size slider's thumb says: the size, not the step it is on.</summary>
    internal sealed partial class TextSizeToolTipConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            // The slider's value is an index into the offered sizes; nobody wants to be told they are
            // on step 7.
            return value is double index
                ? TextSizes.At((int)Math.Round(index)).ToString("0", CultureInfo.CurrentCulture)
                : string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }
}
