using TradosAIMonitor.Services;
using Xunit;

namespace TradosAIMonitor.Tests
{
    public class WindowPlacementTests
    {
        // The main window's size in MainWindow.xaml
        private static WindowFit FitMainWindow(PixelRect workArea, double scale) =>
            WindowPlacement.Fit(workArea, scale, width: 1000, height: 700, minWidth: 900, minHeight: 600);

        [Fact]
        public void The_window_is_centred_at_its_normal_size_where_it_fits()
        {
            var fit = FitMainWindow(new PixelRect(0, 0, 1920, 1032), scale: 1);

            Assert.Equal(new PixelRect(460, 166, 1000, 700), fit.Bounds);
            Assert.Equal(900, fit.MinWidth);
            Assert.Equal(600, fit.MinHeight);
        }

        [Fact]
        public void The_window_uses_the_scaling_of_its_own_monitor()
        {
            var fit = FitMainWindow(new PixelRect(0, 0, 3456, 2052), scale: 2.25);

            Assert.Equal(new PixelRect(603, 238, 2250, 1575), fit.Bounds);
        }

        [Theory]
        [InlineData(-246, -1080, 214, -914)]
        [InlineData(1674, -1080, 2134, -914)]
        [InlineData(-1920, 0, -1460, 166)]
        public void The_window_stays_on_a_monitor_above_or_beside_the_main_one(int left, int top, int expectedLeft, int expectedTop)
        {
            var fit = FitMainWindow(new PixelRect(left, top, 1920, 1032), scale: 1);

            Assert.Equal(new PixelRect(expectedLeft, expectedTop, 1000, 700), fit.Bounds);
        }

        [Fact]
        public void The_window_and_its_minimum_size_shrink_on_a_monitor_that_is_too_small()
        {
            var workArea = new PixelRect(0, 0, 1600, 900);

            var fit = FitMainWindow(workArea, scale: 2);

            Assert.Equal(workArea, fit.Bounds);
            Assert.Equal(800, fit.MinWidth);
            Assert.Equal(450, fit.MinHeight);
        }

        [Fact]
        public void Only_the_side_that_does_not_fit_shrinks()
        {
            var fit = FitMainWindow(new PixelRect(0, 0, 1920, 1000), scale: 1.5);

            Assert.Equal(new PixelRect(210, 0, 1500, 1000), fit.Bounds);
            Assert.Equal(900, fit.MinWidth);
            Assert.Equal(600, fit.MinHeight);
        }

        [Fact]
        public void A_window_over_its_owner_has_its_normal_size_on_a_monitor_with_less_scaling()
        {
            // Settings, over the main window on a monitor above a main one at 225%
            var fit = WindowPlacement.FitOver(new PixelRect(2134, -914, 1000, 700), new PixelRect(1674, -1080, 1920, 1032), scale: 1,
                width: 1000, height: 820, minWidth: 820, minHeight: 560);

            Assert.Equal(new PixelRect(2134, -974, 1000, 820), fit.Bounds);
        }

        [Theory]
        [InlineData(-900, -1080, -246, -1080)]
        [InlineData(1400, -300, 674, -868)]
        public void A_window_over_its_owner_stays_inside_the_monitor(int ownerLeft, int ownerTop, int expectedLeft, int expectedTop)
        {
            var fit = WindowPlacement.FitOver(new PixelRect(ownerLeft, ownerTop, 1000, 700), new PixelRect(-246, -1080, 1920, 1032), scale: 1,
                width: 1000, height: 820, minWidth: 820, minHeight: 560);

            Assert.Equal(new PixelRect(expectedLeft, expectedTop, 1000, 820), fit.Bounds);
        }

        [Fact]
        public void A_window_over_its_owner_shrinks_on_a_monitor_that_is_too_small()
        {
            var workArea = new PixelRect(0, 0, 1600, 900);

            var fit = WindowPlacement.FitOver(new PixelRect(100, 100, 1400, 700), workArea, scale: 2, width: 1000, height: 820, minWidth: 820, minHeight: 560);

            Assert.Equal(workArea, fit.Bounds);
            Assert.Equal(800, fit.MinWidth);
            Assert.Equal(450, fit.MinHeight);
        }
    }
}
