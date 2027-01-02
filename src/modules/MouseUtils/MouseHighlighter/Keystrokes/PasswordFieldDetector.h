// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Finds out whether the focused control is a password field.
#pragma once

#include <Windows.h>
#include <uiautomation.h>

#include <winrt/base.h>

namespace InputHighlighter
{
    // Create and use on a single thread that has initialized COM. Checking calls into
    // the focused app, so that thread must not own windows or a hook.
    class PasswordFieldDetector
    {
    public:
        PasswordFieldDetector();

        // Also returns true when the focused app doesn't answer in time.
        bool IsPasswordFieldFocused();

    private:
        winrt::com_ptr<IUIAutomation> m_automation;
        winrt::com_ptr<IUIAutomationCacheRequest> m_cacheRequest;
    };
}