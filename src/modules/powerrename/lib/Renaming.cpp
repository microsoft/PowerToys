#include "pch.h"
#include <winrt/base.h>
#include <memory>
#include <mutex>
#include <optional>
#include <boost/scope/scope_exit.hpp>

#include "Renaming.h"
#include <Helpers.h>
#include "MetadataPatternExtractor.h"
#include "PowerRenameRegEx.h"
namespace fs = std::filesystem;

// Names that differ only in Unicode normalization form (NFD vs. NFC) are the same name.
// Unlike lstrcmp, linguistically equal names such as U+00DF (sharp s) and "ss" are different.
static bool IsSameName(_In_ PCWSTR first, _In_ PCWSTR second)
{
    auto normalize = [](PCWSTR name) {
        std::wstring normalized(name);
        int size = NormalizeString(NormalizationC, name, -1, nullptr, 0);
        if (size > 0)
        {
            std::wstring buffer(size, L'\0');
            size = NormalizeString(NormalizationC, name, -1, buffer.data(), size);
            if (size > 0)
            {
                buffer.resize(static_cast<size_t>(size) - 1);
                normalized = std::move(buffer);
            }
        }
        return normalized;
    };
    return normalize(first) == normalize(second);
}

bool DoRename(CComPtr<IPowerRenameRegEx>& spRenameRegEx, unsigned long& itemEnumIndex, CComPtr<IPowerRenameItem>& spItem)
{
    constexpr DWORD casingFlags = Uppercase | Lowercase | TitleCase | SentenceCase | Capitalized;
    bool searchTermValid = false;
    winrt::check_hresult(spRenameRegEx->GetSearchTermValid(&searchTermValid));
    if (!searchTermValid)
    {
        // Invalid input is not an empty search: discard old candidates without
        // entering the formatting-only fallback or extracting per-file metadata.
        winrt::check_hresult(spItem->PutStatus(PowerRenameItemRenameStatus::Init));
        winrt::check_hresult(spItem->PutNewName(nullptr));
        return false;
    }

    bool wouldRename = false;
    DWORD flags = 0;
    winrt::check_hresult(spRenameRegEx->GetFlags(&flags));

    PWSTR replaceTerm = nullptr;
    bool useFileTime = false;
    bool useMetadata = false;

    winrt::check_hresult(spRenameRegEx->GetReplaceTerm(&replaceTerm));

    if (isFileTimeUsed(replaceTerm))
    {
        useFileTime = true;
    }

    int id = -1;
    winrt::check_hresult(spItem->GetId(&id));

    bool isFolder = false;
    bool isSubFolderContent = false;
    winrt::check_hresult(spItem->GetIsFolder(&isFolder));
    winrt::check_hresult(spItem->GetIsSubFolderContent(&isSubFolderContent));

    // Get metadata type to check if metadata patterns are used
    PowerRenameLib::MetadataType metadataType;
    HRESULT hr = spRenameRegEx->GetMetadataType(&metadataType);
    if (FAILED(hr))
    {
        // Fallback to default metadata type if call fails
        metadataType = PowerRenameLib::MetadataType::EXIF;
    }

    // Check if metadata is used AND if this file type supports metadata
    // Get file path early for metadata type checking and reuse later
    PWSTR filePath = nullptr;
    winrt::check_hresult(spItem->GetPath(&filePath));
    std::wstring filePathStr(filePath);  // Copy once for reuse
    CoTaskMemFree(filePath);  // Free immediately after copying

    if (isMetadataUsed(replaceTerm, metadataType, filePathStr.c_str(), isFolder))
    {
        useMetadata = true;
    }

    CoTaskMemFree(replaceTerm);
    if ((isFolder && (flags & PowerRenameFlags::ExcludeFolders)) ||
        (!isFolder && (flags & PowerRenameFlags::ExcludeFiles)) ||
        (isSubFolderContent && (flags & PowerRenameFlags::ExcludeSubfolders)) ||
        (isFolder && (flags & PowerRenameFlags::ExtensionOnly)))
    {
        // Exclude this item from renaming. Clear any stale preview and reset the
        // visual state so excluded errored rows no longer remain red.
        winrt::check_hresult(spItem->PutNewName(nullptr));
        winrt::check_hresult(spItem->PutStatus(PowerRenameItemRenameStatus::Init));

        return wouldRename;
    }

    PWSTR originalName = nullptr;
    auto freeOriginalName = boost::scope::make_scope_exit([&] { CoTaskMemFree(originalName); });
    winrt::check_hresult(spItem->GetOriginalName(&originalName));

    PWSTR currentNewName = nullptr;
    auto freeCurrentNewName = boost::scope::make_scope_exit([&] { CoTaskMemFree(currentNewName); });
    winrt::check_hresult(spItem->GetNewName(&currentNewName));

    wchar_t sourceName[MAX_PATH] = { 0 };

    if (isFolder)
    {
        StringCchCopy(sourceName, ARRAYSIZE(sourceName), originalName);
    }
    else
    {
        if (flags & NameOnly)
        {
            StringCchCopy(sourceName, ARRAYSIZE(sourceName), fs::path(originalName).stem().c_str());
        }
        else if (flags & ExtensionOnly)
        {
            std::wstring extension = fs::path(originalName).extension().wstring();
            if (!extension.empty() && extension.front() == '.')
            {
                extension = extension.erase(0, 1);
            }
            StringCchCopy(sourceName, ARRAYSIZE(sourceName), extension.c_str());
        }
        else
        {
            StringCchCopy(sourceName, ARRAYSIZE(sourceName), originalName);
        }
    }

    SYSTEMTIME fileTime = { 0 };
    FILETIME utcFileTime = { 0 };

    if (useFileTime)
    {
        winrt::check_hresult(spItem->GetTime(flags, &fileTime, &utcFileTime));
        winrt::check_hresult(spRenameRegEx->PutFileTime(fileTime, utcFileTime));
    }

    if (useMetadata)
    {
        // Extract metadata patterns from the file
        // Note: filePathStr was already obtained and saved earlier for reuse

        // Get metadata type using the interface method
        PowerRenameLib::MetadataType metadataType;
        HRESULT hr = spRenameRegEx->GetMetadataType(&metadataType);
        if (FAILED(hr))
        {
            // Fallback to default metadata type if call fails
            metadataType = PowerRenameLib::MetadataType::EXIF;
        }
        // Extract all patterns for the selected metadata type
        // At this point we know the file is a supported image format (jpg/jpeg/png/tif/tiff)
        static std::mutex s_metadataMutex; // Mutex to protect static variables
        static std::once_flag s_metadataExtractorInitFlag;
        static std::shared_ptr<PowerRenameLib::MetadataPatternExtractor> s_metadataExtractor;
        static std::optional<PowerRenameLib::MetadataType> s_activeMetadataType;

        // Initialize the extractor only once
        std::call_once(s_metadataExtractorInitFlag, []() {
            s_metadataExtractor = std::make_shared<PowerRenameLib::MetadataPatternExtractor>();
        });

        // Protect access to shared state
        {
            std::lock_guard<std::mutex> lock(s_metadataMutex);

            // Clear cache if metadata type has changed
            if (s_activeMetadataType.has_value() && s_activeMetadataType.value() != metadataType)
            {
                s_metadataExtractor->ClearCache();
            }

            // Update the active metadata type
            s_activeMetadataType = metadataType;
        }

        // Extract patterns (this can be done outside the lock if ExtractPatterns is thread-safe)
        PowerRenameLib::MetadataPatternMap patterns = s_metadataExtractor->ExtractPatterns(filePathStr, metadataType);
        
        // Always call PutMetadataPatterns to ensure all patterns get replaced
        // Even if empty, this keeps metadata placeholders consistent when no values are extracted
        winrt::check_hresult(spRenameRegEx->PutMetadataPatterns(patterns));
    }

    PWSTR newName = nullptr;
    auto freeNewName = boost::scope::make_scope_exit([&] { CoTaskMemFree(newName); });

    const HRESULT replaceResult = spRenameRegEx->Replace(sourceName, &newName, itemEnumIndex);

    if (useFileTime)
    {
        winrt::check_hresult(spRenameRegEx->ResetFileTime());
    }

    if (useMetadata)
    {
        winrt::check_hresult(spRenameRegEx->ResetMetadata());
    }

    // The expression may have changed since the validity check above.
    if (replaceResult == PowerRenameInvalidRegularExpression)
    {
        winrt::check_hresult(spItem->PutStatus(PowerRenameItemRenameStatus::Init));
        winrt::check_hresult(spItem->PutNewName(nullptr));
        return false;
    }

    winrt::check_hresult(replaceResult);
    wchar_t resultName[MAX_PATH] = { 0 };

    PWSTR newNameToUse = nullptr;

    // newName == nullptr likely means we have an empty search string.  We should leave newNameToUse
    // as nullptr so we clear the renamed column
    // Except string transformation is selected.

    if (newName == nullptr && (flags & casingFlags))
    {
        SHStrDup(sourceName, &newName);
    }

    if (newName != nullptr)
    {
        newNameToUse = resultName;

        if (isFolder)
        {
            StringCchCopy(resultName, ARRAYSIZE(resultName), newName);
        }
        else
        {
            if (flags & NameOnly)
            {
                StringCchPrintf(resultName, ARRAYSIZE(resultName), L"%s%s", newName, fs::path(originalName).extension().c_str());
            }
            else if (flags & ExtensionOnly)
            {
                std::wstring extension = fs::path(originalName).extension().wstring();
                if (!extension.empty())
                {
                    StringCchPrintf(resultName, ARRAYSIZE(resultName), L"%s.%s", fs::path(originalName).stem().c_str(), newName);
                }
                else
                {
                    StringCchCopy(resultName, ARRAYSIZE(resultName), originalName);
                }
            }
            else
            {
                StringCchCopy(resultName, ARRAYSIZE(resultName), newName);
            }
        }
    }

    wchar_t trimmedName[MAX_PATH] = { 0 };
    if (newNameToUse != nullptr)
    {
        winrt::check_hresult(GetTrimmedFileName(trimmedName, ARRAYSIZE(trimmedName), newNameToUse));
        newNameToUse = trimmedName;
    }

    wchar_t transformedName[MAX_PATH] = { 0 };
    if (newNameToUse != nullptr && (flags & casingFlags))
    {
        try
        {
            winrt::check_hresult(GetTransformedFileName(transformedName, ARRAYSIZE(transformedName), newNameToUse, flags, isFolder));
        }
        catch (...)
        {
        }
        newNameToUse = transformedName;
    }

    // No change from originalName so set newName to
    // null so we clear it from our UI as well.
    if (newNameToUse != nullptr && IsSameName(originalName, newNameToUse))
    {
        newNameToUse = nullptr;
    }

    spItem->PutStatus(PowerRenameItemRenameStatus::ShouldRename);
    if (newNameToUse != nullptr)
    {
        wouldRename = true;
        std::wstring newNameToUseWstr{ newNameToUse };

        // Following characters cannot be used for file names.
        // Ref https://learn.microsoft.com/windows/win32/fileio/naming-a-file#naming-conventions
        if (newNameToUseWstr.contains('<') ||
            newNameToUseWstr.contains('>') ||
            newNameToUseWstr.contains(':') ||
            newNameToUseWstr.contains('"') ||
            newNameToUseWstr.contains('\\') ||
            newNameToUseWstr.contains('/') ||
            newNameToUseWstr.contains('|') ||
            newNameToUseWstr.contains('?') ||
            newNameToUseWstr.contains('*'))
        {
            spItem->PutStatus(PowerRenameItemRenameStatus::ItemNameInvalidChar);
            wouldRename = false;
        }
        // Max file path is 260 and max folder path is 247.
        // Ref https://learn.microsoft.com/windows/win32/fileio/maximum-file-path-limitation?tabs=registry
        else if ((isFolder && filePathStr.size() - wcslen(originalName) + newNameToUseWstr.size() > 247) ||
                 filePathStr.size() - wcslen(originalName) + newNameToUseWstr.size() > 260)
        {
            spItem->PutStatus(PowerRenameItemRenameStatus::ItemNameTooLong);
            wouldRename = false;
        }
        else
        {
            // A target path can fit while its filename exceeds the filesystem's component
            // limit, especially after Unicode casing expands a previously valid name.
            wchar_t volumePath[MAX_PATH] = { 0 };

            // Resolve the volume from the existing parent, not the proposed name. This
            // also handles mounted volumes rather than assuming the drive root's limit.
            const auto parentPath = fs::path(filePathStr).parent_path();
            DWORD maximumComponentLength = 0;

            // A disconnected drive or share affects only this item. Do not exit out of
            // the preview loop or retain a candidate from an earlier preview.
            if (!GetVolumePathNameW(parentPath.c_str(), volumePath, ARRAYSIZE(volumePath)) ||
                !GetVolumeInformationW(volumePath, nullptr, 0, nullptr, &maximumComponentLength, nullptr, nullptr, 0))
            {
                winrt::check_hresult(spItem->PutStatus(PowerRenameItemRenameStatus::ItemUnavailable));
                newNameToUse = nullptr;
                wouldRename = false;
            }
            else if (newNameToUseWstr.size() > maximumComponentLength)
            {
                spItem->PutStatus(PowerRenameItemRenameStatus::ItemNameTooLong);
                wouldRename = false;
            }
        }
    }

    winrt::check_hresult(spItem->PutNewName(newNameToUse));

    return wouldRename;
}
