#pragma once

#include <atlbase.h>
#include <Shlobj.h>
#include <Shobjidl.h>
#include <Windows.h>
#include <common/utils/HDropIterator.h>

#include <cstdlib>
#include <limits>
#include <memory>
#include <string>

namespace PowerRenameInvoke
{
    struct CrtFreeDeleter
    {
        void operator()(void* ptr) const noexcept
        {
            std::free(ptr);
        }
    };

    inline constexpr HRESULT HResultFromLastErrorOrFail(DWORD error) noexcept
    {
        return error != ERROR_SUCCESS ? HRESULT_FROM_WIN32(error) : E_FAIL;
    }

    inline bool IsPowerRenameCommand(_In_opt_ LPCMINVOKECOMMANDINFO pici) noexcept
    {
        if (!pici)
        {
            return false;
        }

        if (pici->cbSize >= sizeof(CMINVOKECOMMANDINFOEX) && (pici->fMask & CMIC_MASK_UNICODE))
        {
            const auto* piciEx = reinterpret_cast<const CMINVOKECOMMANDINFOEX*>(pici);
            if (!IS_INTRESOURCE(piciEx->lpVerbW) || LOWORD(piciEx->lpVerbW) != 0)
            {
                return false;
            }
        }

        return IS_INTRESOURCE(pici->lpVerb) && LOWORD(pici->lpVerb) == 0;
    }

    inline HRESULT WriteAllToPipe(HANDLE hWritePipe, const wchar_t* data, size_t wcharCount) noexcept
    {
        if (wcharCount > (std::numeric_limits<size_t>::max)() / sizeof(wchar_t))
        {
            return E_INVALIDARG;
        }

        const auto* bytes = reinterpret_cast<const BYTE*>(data);
        size_t bytesRemaining = wcharCount * sizeof(wchar_t);
        while (bytesRemaining > 0)
        {
            const DWORD chunkSize = bytesRemaining > MAXDWORD ? MAXDWORD : static_cast<DWORD>(bytesRemaining);
            DWORD bytesWritten = 0;
            if (!WriteFile(hWritePipe, bytes, chunkSize, &bytesWritten, nullptr))
            {
                return HResultFromLastErrorOrFail(GetLastError());
            }

            if (bytesWritten == 0)
            {
                return E_FAIL;
            }

            bytes += bytesWritten;
            bytesRemaining -= bytesWritten;
        }

        return S_OK;
    }

    template<typename CreateProcessFn>
    inline HRESULT LaunchAndStreamInput(
        const std::wstring& executablePath,
        WORD showWindow,
        _In_opt_ IDataObject* pDataObject,
        _In_opt_ IShellItemArray* psiItemArray,
        CreateProcessFn&& createProcessFn)
    {
        // Create an anonymous pipe to stream filenames
        SECURITY_ATTRIBUTES sa{};
        HANDLE hReadPipe = nullptr;
        HANDLE hWritePipe = nullptr;
        sa.nLength = sizeof(SECURITY_ATTRIBUTES);
        sa.lpSecurityDescriptor = nullptr;
        sa.bInheritHandle = TRUE;
        if (!CreatePipe(&hReadPipe, &hWritePipe, &sa, 0))
        {
            return HResultFromLastErrorOrFail(GetLastError());
        }

        ATL::CHandle readPipe(hReadPipe);
        ATL::CHandle writePipe(hWritePipe);

        if (!SetHandleInformation(writePipe, HANDLE_FLAG_INHERIT, 0))
        {
            return HResultFromLastErrorOrFail(GetLastError());
        }

        std::wstring commandLine = L"\"" + executablePath + L"\"";

        STARTUPINFOW startupInfo{};
        startupInfo.cb = sizeof(STARTUPINFOW);
        startupInfo.hStdInput = readPipe;
        startupInfo.dwFlags = STARTF_USESHOWWINDOW | STARTF_USESTDHANDLES;
        startupInfo.wShowWindow = showWindow;

        PROCESS_INFORMATION processInformation{};

        // Start PowerRename
        const BOOL created = createProcessFn(commandLine.data(), &startupInfo, &processInformation);
        const DWORD createProcessError = created ? ERROR_SUCCESS : GetLastError();
        readPipe.Close();
        if (!created)
        {
            return HResultFromLastErrorOrFail(createProcessError);
        }

        const BOOL closedProcess = processInformation.hProcess ? CloseHandle(processInformation.hProcess) : TRUE;
        const DWORD closeProcessError = closedProcess ? ERROR_SUCCESS : GetLastError();
        const BOOL closedThread = processInformation.hThread ? CloseHandle(processInformation.hThread) : TRUE;
        const DWORD closeThreadError = closedThread ? ERROR_SUCCESS : GetLastError();
        if (!closedProcess)
        {
            return HResultFromLastErrorOrFail(closeProcessError);
        }
        if (!closedThread)
        {
            return HResultFromLastErrorOrFail(closeThreadError);
        }

        HRESULT hr = S_OK;

        // psiItemArray is NULL if called from InvokeCommand. This part is used for the MSI installer. It is not NULL if it is called from Invoke (MSIX).
        if (!psiItemArray)
        {
            if (pDataObject)
            {
                // Stream the input files
                HDropIterator i(pDataObject);
                for (i.First(); !i.IsDone(); i.Next())
                {
                    std::unique_ptr<TCHAR, CrtFreeDeleter> pathGuard(i.CurrentItem());
                    if (pathGuard)
                    {
                        std::wstring fileName(pathGuard.get());
                        // File name can't contain '?'
                        fileName.push_back(L'?');

                        hr = WriteAllToPipe(writePipe, fileName.data(), fileName.size());
                        if (FAILED(hr))
                        {
                            break;
                        }
                    }
                }
            }
        }
        else
        {
            // pDataObject will be NULL when invoked from the MSIX build as Initialize is never called (IShellExtInit functions aren't called in case of MSIX).
            DWORD fileCount = 0;
            // Gets the list of files currently selected using the IShellItemArray
            if (SUCCEEDED(psiItemArray->GetCount(&fileCount)))
            {
                // Iterate over the list of files
                for (DWORD i = 0; i < fileCount; i++)
                {
                    CComPtr<IShellItem> shellItem;
                    if (SUCCEEDED(psiItemArray->GetItemAt(i, &shellItem)) && shellItem)
                    {
                        LPWSTR itemName = nullptr;
                        // Retrieves the entire file system path of the file from its shell item
                        if (SUCCEEDED(shellItem->GetDisplayName(SIGDN_FILESYSPATH, &itemName)) && itemName)
                        {
                            std::wstring fileName(itemName);
                            CoTaskMemFree(itemName);
                            // File name can't contain '?'
                            fileName.push_back(L'?');
                            // Write the file path into the input stream for PowerRename
                            hr = WriteAllToPipe(writePipe, fileName.data(), fileName.size());
                            if (FAILED(hr))
                            {
                                break;
                            }
                        }
                    }
                }
            }
        }

        writePipe.Close();
        return hr;
    }

    inline HRESULT LaunchAndStreamInput(
        const std::wstring& executablePath,
        WORD showWindow,
        _In_opt_ IDataObject* pDataObject,
        _In_opt_ IShellItemArray* psiItemArray)
    {
        return LaunchAndStreamInput(
            executablePath,
            showWindow,
            pDataObject,
            psiItemArray,
            [](LPWSTR commandLine, LPSTARTUPINFOW startupInfo, LPPROCESS_INFORMATION processInformation) -> BOOL {
                return CreateProcessW(
                    nullptr,
                    commandLine,
                    nullptr,
                    nullptr,
                    TRUE,
                    0,
                    nullptr,
                    nullptr,
                    startupInfo,
                    processInformation);
            });
    }
}
