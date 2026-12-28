// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

using MouseJump.Models.Drawing;

namespace MouseJump.Models.UnitTests.Drawing;

public static class PointInfoTests
{
    [TestClass]
    public sealed class StretchTests
    {
        public sealed class TestCase
        {
            public TestCase(PointInfo point, RectangleInfo source, RectangleInfo target, PointInfo expectedResult)
            {
                this.Point = point;
                this.Source = source;
                this.Target = target;
                this.ExpectedResult = expectedResult;
            }

            public PointInfo Point { get; }

            public RectangleInfo Source { get; }

            public RectangleInfo Target { get; }

            public PointInfo ExpectedResult { get; }
        }

        public static IEnumerable<object[]> GetTestCases()
        {
            // identity test
            yield return new object[] { new TestCase(new(80, 60), new(0, 0, 160, 120), new(0, 0, 160, 120), new(80, 60)), };

            // corners and midpoint with a source and target offset
            yield return new object[] { new TestCase(new(10, 20), new(10, 20, 160, 120), new(1000, 2000, 1600, 1200), new(1000, 2000)), };
            yield return new object[] { new TestCase(new(170, 140), new(10, 20, 160, 120), new(1000, 2000, 1600, 1200), new(2600, 3200)), };
            yield return new object[] { new TestCase(new(90, 80), new(10, 20, 160, 120), new(1000, 2000, 1600, 1200), new(1800, 2600)), };

            // negative target offset
            yield return new object[] { new TestCase(new(90, 80), new(10, 20, 160, 120), new(-1000, -2000, 1600, 1200), new(-200, -1400)), };

            // x and y are scaled independently if the aspect ratios are different
            yield return new object[] { new TestCase(new(80, 60), new(0, 0, 160, 120), new(0, 0, 1600, 240), new(800, 120)), };

            // multiply before dividing to avoid rounding errors
            // e.g. 500 / 1500 * 1920 gives 639.999... instead of 640
            yield return new object[] { new TestCase(new(500, 300), new(0, 0, 1500, 900), new(0, 0, 1920, 1080), new(640, 360)), };
            yield return new object[] { new TestCase(new(510, 310), new(10, 10, 1500, 900), new(1920, 0, 1920, 1080), new(2560, 360)), };
        }

        [TestMethod]
        [DynamicData(nameof(GetTestCases))]
        public void RunTestCases(TestCase data)
        {
            var actual = data.Point.Stretch(data.Source, data.Target);
            var expected = data.ExpectedResult;
            Assert.AreEqual(expected.X, actual.X);
            Assert.AreEqual(expected.Y, actual.Y);
        }
    }
}
