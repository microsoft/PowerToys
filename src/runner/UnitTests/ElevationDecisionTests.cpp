// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "CppUnitTest.h"

#include "../elevation_decision.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace RunnerUnitTests
{
    TEST_CLASS (ElevationDecisionTests)
    {
    public:
        TEST_METHOD (SettingOffRunsHereWhenNotElevated)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(false, false, false));
        }

        TEST_METHOD (SettingOffRestartsNonElevatedWhenElevated)
        {
            Assert::IsTrue(ElevationAction::RestartNonElevated == elevation_action(false, true, false));
            Assert::IsTrue(ElevationAction::RestartNonElevated == elevation_action(false, true, true));
        }

        TEST_METHOD (SettingOnRunsHereWhenElevated)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(true, true, false));
        }

        TEST_METHOD (SettingOnRestartsElevatedWhenNotElevated)
        {
            Assert::IsTrue(ElevationAction::RestartElevated == elevation_action(true, false, false));
        }

        TEST_METHOD (ElevatedRestartLoopRunsHere)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(true, false, true));
        }

        TEST_METHOD (SettingOnElevatedAndRestartedElevatedRunsHere)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(true, true, true));
        }
    };
}
