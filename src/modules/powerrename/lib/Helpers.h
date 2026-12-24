#pragma once

#include "PowerRenameInterfaces.h"
#include "MetadataTypes.h"
#include "MetadataPatternExtractor.h"

#include <string>
#include <string_view>
#include <vector>

namespace PowerRenameLib
{
    enum class ReplacementTokenKind
    {
        Literal,
        Date,
        Metadata,
        BraceToken, // Single-level ${...} when EnumerateItems or RandomizeItems is enabled.
        RegexCapture,
    };

    struct ReplacementToken
    {
        ReplacementTokenKind kind = ReplacementTokenKind::Literal;

        // Original source slice for this token (e.g. "$YYYY", "${padding=3}", "$1").
        std::wstring raw;

        // Meaning depends on kind:
        // - Literal: unescaped literal text to emit.
        // - Date/Metadata: token name without the leading '$'.
        // - BraceToken: inner content between "${" and "}".
        // - RegexCapture: format string safe to pass to match.format().
        std::wstring value;
    };

    // Tokenizes a raw PowerRename replacement expression in one left-to-right pass
    // without regex. Tokens are recognized greedily from the original text and never reinterpreted.
    std::vector<ReplacementToken> ParseReplacementTokens(const std::wstring& input, DWORD flags);
    std::wstring FormatDateToken(std::wstring_view token, const SYSTEMTIME& fileTime, _In_ PCWSTR localeName);
}

HRESULT GetTrimmedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source);
HRESULT GetTransformedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, DWORD flags, bool isFolder);
HRESULT GetDatedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, SYSTEMTIME fileTime);
HRESULT GetMetadataFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, const PowerRenameLib::MetadataPatternMap& patterns);
bool isFileTimeUsed(_In_ PCWSTR source, DWORD flags = 0);
bool isMetadataUsed(_In_ PCWSTR source, PowerRenameLib::MetadataType metadataType, _In_opt_ PCWSTR filePath = nullptr, bool isFolder = false, DWORD flags = 0);
bool ShellItemArrayContainsRenamableItem(_In_ IShellItemArray* shellItemArray);
bool DataObjectContainsRenamableItem(_In_ IUnknown* dataSource);
HRESULT GetShellItemArrayFromDataObject(_In_ IUnknown* dataSource, _COM_Outptr_ IShellItemArray** items);
BOOL GetEnumeratedFileName(
    __out_ecount(cchMax) PWSTR pszUniqueName,
    UINT cchMax,
    __in PCWSTR pszTemplate,
    __in_opt PCWSTR pszDir,
    unsigned long ulMinLong,
    __inout unsigned long* pulNumUsed);
HWND CreateMsgWindow(_In_ HINSTANCE hInst, _In_ WNDPROC pfnWndProc, _In_ void* p);

std::wstring GetRegString(const std::wstring& valueName, const std::wstring& subPath);
unsigned int GetRegNumber(const std::wstring& valueName, unsigned int defaultValue);
void SetRegNumber(const std::wstring& valueName, unsigned int value);
bool GetRegBoolean(const std::wstring& valueName, bool defaultValue);
void SetRegBoolean(const std::wstring& valueName, bool value);
bool LastModifiedTime(const std::wstring& filePath, FILETIME* lpFileTime);
std::wstring CreateGuidStringWithoutBrackets();