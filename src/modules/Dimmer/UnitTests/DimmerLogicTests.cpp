#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include "..\DimmerLogic.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace DimmerUnitTests
{
    TEST_CLASS (DimmerLogicTests)
    {
    public:
        TEST_METHOD (AlphaCoversTheWholeRange)
        {
            Assert::AreEqual<int>(0, DimmerLogic::AlphaFromPercent(0));
            Assert::AreEqual<int>(128, DimmerLogic::AlphaFromPercent(50));
            Assert::AreEqual<int>(255, DimmerLogic::AlphaFromPercent(100));
        }

        TEST_METHOD (AlphaClampsOutOfRangeValues)
        {
            Assert::AreEqual<int>(0, DimmerLogic::AlphaFromPercent(-20));
            Assert::AreEqual<int>(255, DimmerLogic::AlphaFromPercent(250));
        }

        TEST_METHOD (CombinedAlphaMatchesStackedLayers)
        {
            Assert::AreEqual<int>(128, DimmerLogic::CombinedAlpha(50, 0));
            Assert::AreEqual<int>(128, DimmerLogic::CombinedAlpha(0, 50));
            Assert::AreEqual<int>(191, DimmerLogic::CombinedAlpha(50, 50));
            Assert::AreEqual<int>(255, DimmerLogic::CombinedAlpha(100, 30));
        }

        TEST_METHOD (CoversRequiresTheWholeRectangle)
        {
            const RECT monitor{ 0, 0, 1920, 1080 };

            Assert::IsTrue(DimmerLogic::Covers(monitor, monitor));
            Assert::IsTrue(DimmerLogic::Covers(RECT{ -8, -8, 1928, 1088 }, monitor));
            Assert::IsFalse(DimmerLogic::Covers(RECT{ 0, 0, 1920, 1040 }, monitor));
            Assert::IsFalse(DimmerLogic::Covers(RECT{ 1, 0, 1920, 1080 }, monitor));
        }
    };
}
