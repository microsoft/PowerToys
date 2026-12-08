// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <atomic>
#include <string>
#include <winrt/base.h>
#include <wil/resource.h>
#include <common/logger/logger.h>

namespace settings_cli
{
    inline BOOL connect_pipe(HANDLE pipe, OVERLAPPED& operation, HANDLE stop_event)
    {
        while (WaitForSingleObject(stop_event, 0) == WAIT_TIMEOUT)
        {
            const BOOL connected = ConnectNamedPipe(pipe, &operation);
            if (connected || GetLastError() != ERROR_NO_DATA)
            {
                return connected;
            }
            // A client closed before the accept was posted. Keep the secured
            // instance alive and accept another client instead of stopping.
            DisconnectNamedPipe(pipe);
            ResetEvent(operation.hEvent);
        }
        SetLastError(ERROR_OPERATION_ABORTED);
        return FALSE;
    }

    struct Request
    {
        std::wstring message;
        std::wstring response;
        wil::unique_event completed{ CreateEventW(nullptr, TRUE, FALSE, nullptr) };
        std::atomic_bool cancelled{ false };
        ULONGLONG deadline = GetTickCount64() + 10000;
    };

    template<typename Apply, typename Notify>
    void complete_request(Request& request, Apply apply, Notify notify)
    {
        bool applied = false;
        try
        {
            apply();
            request.response = L"applied";
            applied = true;
        }
        catch (const std::exception& error)
        {
            request.response = L"error: " + std::wstring(winrt::to_hstring(error.what()).c_str());
        }
        catch (...)
        {
            request.response = L"error: Failed to apply or persist module state.";
        }

        // Only the operation controls the acknowledgement. UI refresh is best effort.
        SetEvent(request.completed.get());
        if (applied)
        {
            try
            {
                notify();
            }
            catch (...)
            {
                Logger::warn(L"Settings CLI toggle applied and saved, but its UI notification failed.");
            }
        }
    }
}
