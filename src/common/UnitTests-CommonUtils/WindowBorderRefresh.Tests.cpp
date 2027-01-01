#include "pch.h"
#include "TestHelpers.h"
#include <WindowBorder/BorderRefresh.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using namespace PowerToysWindowBorder;

namespace UnitTestsCommonUtils
{
    namespace
    {
        // Mirrors CompositionBorder: Show() and Hide() toggle one visibility state.
        struct FakeBorder
        {
            bool visible = false;
            int updates = 0;
            RECT lastFrame{};

            void Show() noexcept { visible = true; }
            void Hide() noexcept { visible = false; }
        };

        struct FrameQuery
        {
            bool succeeds = true;
            RECT frame{ 10, 20, 410, 320 };

            bool operator()(RECT& result) const noexcept
            {
                if (succeeds)
                {
                    result = frame;
                }
                return succeeds;
            }
        };

        void Apply(FakeBorder& border, const RECT& frame) noexcept
        {
            ++border.updates;
            border.lastFrame = frame;
        }
    }

    TEST_CLASS(WindowBorderRefreshTests)
    {
    public:
        TEST_METHOD(FailedFrameQuery_ThenSuccessfulRefreshes_RestoresVisibilityOnSameHost)
        {
            // Starts visible, as a pinned window's border is.
            FakeBorder border{ .visible = true };
            FrameQuery query;

            Assert::IsTrue(RefreshTrackedBorder(border, query, Apply));
            Assert::IsTrue(border.visible);

            query.succeeds = false;
            Assert::IsFalse(RefreshTrackedBorder(border, query, Apply));
            Assert::IsFalse(border.visible, L"A failed frame query hides the border for that tick.");
            Assert::AreEqual(1, border.updates, L"A failed query must not apply stale geometry.");

            query.succeeds = true;
            query.frame = RECT{ 30, 40, 530, 440 };
            Assert::IsTrue(RefreshTrackedBorder(border, query, Apply));
            Assert::IsTrue(border.visible, L"The next successful refresh must show the border again.");
            Assert::IsTrue(RefreshTrackedBorder(border, query, Apply));
            Assert::IsTrue(border.visible);
            Assert::AreEqual(3, border.updates);
            Assert::AreEqual(30L, border.lastFrame.left);
            Assert::AreEqual(530L, border.lastFrame.right);
        }

        TEST_METHOD(FailedFirstQuery_LeavesBorderHidden)
        {
            FakeBorder border;
            FrameQuery query{ .succeeds = false };

            Assert::IsFalse(RefreshTrackedBorder(border, query, Apply));
            Assert::IsFalse(border.visible);
            Assert::AreEqual(0, border.updates);
        }

        TEST_METHOD(FirstSuccessfulRefresh_ShowsBorder)
        {
            FakeBorder border;
            FrameQuery query;

            Assert::IsTrue(RefreshTrackedBorder(border, query, Apply));
            Assert::IsTrue(border.visible);
        }
    };
}
