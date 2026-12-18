using System.Collections.Immutable;

namespace Simplenote.WinUI.Models
{
    /// <summary>The text sizes the editor offers.</summary>
    /// <remarks>
    /// <para>
    /// A set of sizes rather than every point between 12 and 72. The steps are close together where
    /// the difference is visible and widen as the text grows, because a point added to 14 is a
    /// noticeable change and a point added to 64 is not — on a linear slider most of the travel is
    /// spent on sizes nobody can tell apart, and the useful part is a few pixels wide.
    /// </para>
    /// <para>
    /// There are eleven of them for a reason that belongs to the slider: it only draws tick marks
    /// that are at least 20 pixels apart and quietly drops the rest, so at the width this one has,
    /// eleven is as many as can each keep a tick. Adding a size means widening the slider.
    /// </para>
    /// </remarks>
    internal static class TextSizes
    {
        /// <summary>The sizes, in points, smallest first.</summary>
        public static readonly ImmutableArray<double> All =
            [12, 13, 14, 15, 16, 18, 20, 24, 32, 48, 72];

        /// <summary>The index of the largest size.</summary>
        public static int LastIndex => All.Length - 1;

        /// <summary>Finds the step nearest to a size.</summary>
        /// <param name="size">The size in use, which may be between two steps.</param>
        /// <returns>The index of the nearest size.</returns>
        /// <remarks>
        /// Nearest rather than exact, because a setting saved before this scale existed can hold any
        /// value; the slider then snaps to the closest step the first time it is moved.
        /// </remarks>
        public static int IndexOf(double size)
        {
            int nearest = 0;

            for (int index = 1; index < All.Length; index++)
            {
                if (Math.Abs(All[index] - size) < Math.Abs(All[nearest] - size))
                {
                    nearest = index;
                }
            }

            return nearest;
        }

        /// <summary>The size at a step.</summary>
        /// <param name="index">The step, which is clamped to the scale.</param>
        /// <returns>The size in points.</returns>
        public static double At(int index)
        {
            return All[Math.Clamp(index, 0, LastIndex)];
        }

        /// <summary>Moves a size along the scale.</summary>
        /// <param name="size">The size in use.</param>
        /// <param name="steps">How many steps to move, negative to go smaller.</param>
        /// <returns>The size to use, which stops at either end.</returns>
        public static double Step(double size, int steps)
        {
            return At(IndexOf(size) + steps);
        }
    }
}
