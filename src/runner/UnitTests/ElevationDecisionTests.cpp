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
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(false, false, RestartOrigin::None));
        }

        TEST_METHOD (SettingOffRestartsNonElevatedWhenElevated)
        {
            Assert::IsTrue(ElevationAction::RestartNonElevated == elevation_action(false, true, RestartOrigin::None));
            Assert::IsTrue(ElevationAction::RestartNonElevated == elevation_action(false, true, RestartOrigin::Elevated));
        }

        TEST_METHOD (SettingOnRunsHereWhenElevated)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(true, true, RestartOrigin::None));
        }

        TEST_METHOD (SettingOnRestartsElevatedWhenNotElevated)
        {
            Assert::IsTrue(ElevationAction::RestartElevated == elevation_action(true, false, RestartOrigin::None));
        }

        TEST_METHOD (ElevatedRestartLoopRunsHere)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(true, false, RestartOrigin::Elevated));
        }

        TEST_METHOD (SettingOnElevatedAndRestartedElevatedRunsHere)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(true, true, RestartOrigin::Elevated));
        }

        TEST_METHOD (NonElevatedRestartStillElevatedRunsHere)
        {
            Assert::IsTrue(ElevationAction::RunHere == elevation_action(false, true, RestartOrigin::NonElevated));
        }
    };
}
