// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.VisualStudio.TestTools.UnitTesting;

using MouseJump.Models.Drawing;

namespace MouseJump.Models.UnitTests.Drawing;

public static class SizeInfoTests
{
    [TestClass]
    public sealed class ScaleToFitTests
    {
        public sealed class TestCase
        {
            public TestCase(SizeInfo source, SizeInfo bounds, SizeInfo expectedResult, decimal scalingRatio)
            {
                this.Source = source;
                this.Bounds = bounds;
                this.ExpectedResult = expectedResult;
                this.ScalingRatio = scalingRatio;
            }

            public SizeInfo Source { get; }

            public SizeInfo Bounds { get; }

            public SizeInfo ExpectedResult { get; }

            public decimal ScalingRatio { get; }
        }

        public static IEnumerable<object[]> GetTestCases()
        {
            // identity tests
            yield return new object[] { new TestCase(new(512, 384), new(512, 384), new(512, 384), 1), };
            yield return new object[] { new TestCase(new(1024, 768), new(1024, 768), new(1024, 768), 1), };

            // general tests
            yield return new object[] { new TestCase(new(512, 384), new(2048, 1536), new(2048, 1536), 4), };
            yield return new object[] { new TestCase(new(2048, 1536), new(1024, 768), new(1024, 768), 0.5m), };

            // scale to fit width
            yield return new object[] { new TestCase(new(512, 384), new(2048, 3072), new(2048, 1536), 4), };

            // scale to fit height
            yield return new object[] { new TestCase(new(512, 384), new(4096, 1536), new(2048, 1536), 4), };

            // zero-sized bounds width or height scale to a zero size
            yield return new object[] { new TestCase(new(512, 384), new(0, 0), new(0, 0), 0), };
            yield return new object[] { new TestCase(new(512, 384), new(4096, 0), new(0, 0), 0), };
            yield return new object[] { new TestCase(new(512, 384), new(0, 1536), new(0, 0), 0), };

            // avoid scaling the limiting axis and use the literal bounds size instead
            // e.g. 7680 * (1600 / 7680) gives 1599.999... instead of 1600
            var recurringRatio = 1600m / 7680m;
            yield return new object[] { new TestCase(new(7680, 1080), new(1600, 1200), new(1600, 1080 * recurringRatio), recurringRatio), };
            yield return new object[] { new TestCase(new(1080, 7680), new(1200, 1600), new(1080 * recurringRatio, 1600), recurringRatio), };
        }

        [TestMethod]
        [DynamicData(nameof(GetTestCases))]
        public void RunTestCases(TestCase data)
        {
            var actual = data.Source.ScaleToFit(data.Bounds, out var scalingRatio);
            var expected = data.ExpectedResult;
            Assert.AreEqual(expected.Width, actual.Width);
            Assert.AreEqual(expected.Height, actual.Height);
            Assert.AreEqual(scalingRatio, data.ScalingRatio);
        }

        [TestMethod]
        public void ZeroSizedInstanceThrowsInvalidOperationException()
        {
            var bounds = new SizeInfo(1024, 768);

            Assert.ThrowsExactly<InvalidOperationException>(
                () => new SizeInfo(0, 768).ScaleToFit(bounds));
            Assert.ThrowsExactly<InvalidOperationException>(
                () => new SizeInfo(1024, 0).ScaleToFit(bounds));
            Assert.ThrowsExactly<InvalidOperationException>(
                () => SizeInfo.Empty.ScaleToFit(bounds));
        }
    }
}
