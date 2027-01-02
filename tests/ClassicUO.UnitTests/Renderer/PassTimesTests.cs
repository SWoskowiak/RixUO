using System;
using ClassicUO.Renderer;
using Xunit;

namespace ClassicUO.UnitTests.Renderer
{
    public class PassTimesTests
    {
        private static void Frame(double interval, double snow, double waited = 0, double paused = 0)
        {
            PassTimes.Add(FramePass.Snow, snow);
            PassTimes.Finish(interval, waited, paused, waited > 0);
        }

        [Fact]
        public void FramesAreAveragedAndAHitchIsPutDownToWhatMadeIt()
        {
            PassTimes.Reset();

            for (int i = 0; i < 200; i++)
            {
                Frame(10, 1);
            }

            PassTimes.Entry snow = PassTimes.Entries[(int)FramePass.Snow];
            Assert.Equal(10, PassTimes.Average(60), 3);
            Assert.Equal(1, snow.Cpu, 3);
            Assert.Null(PassTimes.LastHitch.By);
            Assert.Equal(PassTimes.Passes.Length, Enum.GetValues<FramePass>().Length);

            // Waiting to measure the card is no hitch.
            Frame(40, 1, waited: 30);
            Assert.Null(PassTimes.LastHitch.By);
            Assert.Equal(10, PassTimes.Intervals[PassTimes.Newest], 3);

            Frame(50, 38);
            Assert.Equal(PassTimes.Passes[(int)FramePass.Snow].Name, PassTimes.LastHitch.By);
            Assert.Equal(38, PassTimes.Entries[(int)FramePass.Snow].CpuPeak, 3);

            for (int i = 0; i < 200; i++)
            {
                Frame(10, 1);
            }

            Frame(50, 1, paused: 35);
            Assert.Equal("memory clean-up", PassTimes.LastHitch.By);
            PassTimes.Reset();
        }
    }
}
