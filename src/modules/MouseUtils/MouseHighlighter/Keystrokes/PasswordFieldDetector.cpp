// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "PasswordFieldDetector.h"

#include <array>
#include <string_view>

namespace InputHighlighter
{
    namespace
    {
        constexpr DWORD TimeoutMs = 300;

        // Avoids a UI Automation call for classic edit controls.
        bool IsPasswordEditControl()
        {
            GUITHREADINFO info{ .cbSize = sizeof(info) };
            if (!GetGUIThreadInfo(0, &info) || !info.hwndFocus)
            {
                return false;
            }

            std::array<wchar_t, 128> buffer{};
            const int length = GetClassNameW(info.hwndFocus, buffer.data(), static_cast<int>(buffer.size()));
            const std::wstring_view className(buffer.data(), length);
            const bool isEdit = className == L"Edit" || className.find(L".EDIT.") != std::wstring_view::npos;
            return isEdit && (GetWindowLongW(info.hwndFocus, GWL_STYLE) & ES_PASSWORD) != 0;
        }
    }

    PasswordFieldDetector::PasswordFieldDetector()
    {
        m_automation = winrt::try_create_instance<IUIAutomation>(__uuidof(CUIAutomation8));
        if (!m_automation)
        {
            return;
        }

        if (const auto automation2 = m_automation.try_as<IUIAutomation2>())
        {
            automation2->put_ConnectionTimeout(TimeoutMs);
            automation2->put_TransactionTimeout(TimeoutMs);
        }

        // One round trip to the app: the element arrives with the property we need.
        if (SUCCEEDED(m_automation->CreateCacheRequest(m_cacheRequest.put())))
        {
            m_cacheRequest->AddProperty(UIA_IsPasswordPropertyId);
            m_cacheRequest->put_AutomationElementMode(AutomationElementMode_None);
        }
    }

    bool PasswordFieldDetector::IsPasswordFieldFocused()
    {
        if (IsPasswordEditControl())
        {
            return true;
        }

        if (!m_automation || !m_cacheRequest)
        {
            return false;
        }

        winrt::com_ptr<IUIAutomationElement> element;
        const HRESULT hr = m_automation->GetFocusedElementBuildCache(m_cacheRequest.get(), element.put());
        if (hr == static_cast<HRESULT>(UIA_E_TIMEOUT))
        {
            return true;
        }

        BOOL isPassword = FALSE;
        return SUCCEEDED(hr) && element && SUCCEEDED(element->get_CachedIsPassword(&isPassword)) && isPassword;
    }
}