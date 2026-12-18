using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Simplenote.WinUI.Controls
{
    /// <summary>
    /// Tick marks drawn where the thumb's centre lands on each whole value. The Slider's own ticks span its full width
    /// while the thumb stops half its width short of each end, so they drift apart from the values.
    /// </summary>
    internal static class SliderTicks
    {
        private const double MinimumSpacing = 4;
        private const double TickWidth = 1;

        /// <summary>Keeps <paramref name="canvas"/> (laid over the slider, across its width) filled with its ticks.</summary>
        public static void Attach(Slider slider, Canvas canvas)
        {
            void redraw()
            {
                Draw(slider, canvas);
            }

            slider.Loaded += (_, _) => redraw();
            slider.SizeChanged += (_, _) => redraw();
            slider.ActualThemeChanged += (_, _) => redraw();
            _ = slider.RegisterPropertyChangedCallback(RangeBase.MaximumProperty, (_, _) => redraw());
            _ = slider.RegisterPropertyChangedCallback(RangeBase.MinimumProperty, (_, _) => redraw());
        }

        private static void Draw(Slider slider, Canvas canvas)
        {
            canvas.Children.Clear();
            int count = (int)Math.Round(slider.Maximum - slider.Minimum);
            // The slider's own (hidden) tick bar has the theme's tick colour.
            if (count < 1 || Find(slider, "HorizontalTemplate") is not { } track || Find(slider, "HorizontalThumb") is not { } thumb
                || Find(slider, "TopTickBar") is not TickBar { Fill: { } fill })
            {
                return;
            }

            // The thumb's centre travels from half its width into the track to half its width before the end
            Point origin = track.TransformToVisual(canvas).TransformPoint(new Point(0, 0));
            double travel = track.ActualWidth - thumb.ActualWidth;
            if (travel / count < MinimumSpacing)
            {
                return;
            }

            for (int index = 0; index <= count; index++)
            {
                Rectangle tick = new() { Width = TickWidth, Height = canvas.ActualHeight, Fill = fill };
                Canvas.SetLeft(tick, origin.X + (thumb.ActualWidth / 2) + (travel * index / count) - (TickWidth / 2));
                canvas.Children.Add(tick);
            }
        }

        internal static FrameworkElement? Find(DependencyObject parent, string name)
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, index);
                if (child is FrameworkElement { Name: { } childName } element && childName == name)
                {
                    return element;
                }

                if (Find(child, name) is { } found)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
