#include "pch.h"
#include <winrt/base.h>
#include <memory>
#include <mutex>
#include <optional>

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

// Validate the candidate before the formatter can interpret a separator as a path.
// Otherwise std::filesystem::path::stem() would discard part of the replacement.
static bool ContainsInvalidFilenameCharacters(_In_opt_ PCWSTR name)
{
    return name != nullptr &&
           !PowerRenameLib::FilenameRules::ValidateLeaf(name).valid();
}

bool DoRename(CComPtr<IPowerRenameRegEx>& spRenameRegEx, unsigned long& itemEnumIndex, CComPtr<IPowerRenameItem>& spItem)
{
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
        // Exclude this item from renaming.  Ensure new name is cleared.
        winrt::check_hresult(spItem->PutNewName(nullptr));

        return wouldRename;
    }

    PWSTR originalName = nullptr;
    winrt::check_hresult(spItem->GetOriginalName(&originalName));

    PWSTR currentNewName = nullptr;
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

    if (useFileTime)
    {
        winrt::check_hresult(spItem->GetTime(flags, &fileTime));
        winrt::check_hresult(spRenameRegEx->PutFileTime(fileTime));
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

    // Failure here means we didn't match anything or had nothing to match
    // Call put_newName with null in that case to reset it
    winrt::check_hresult(spRenameRegEx->Replace(sourceName, &newName, itemEnumIndex));

    if (useFileTime)
    {
        winrt::check_hresult(spRenameRegEx->ResetFileTime());
    }

    if (useMetadata)
    {
        winrt::check_hresult(spRenameRegEx->ResetMetadata());
    }
    wchar_t resultName[MAX_PATH] = { 0 };

    PWSTR newNameToUse = nullptr;

    // A formatting-only operation must not silently trim whitespace that was
    // already present in the original name (including non-ASCII whitespace).
    const bool formattingOnly = newName == nullptr && (flags & (Uppercase | Lowercase | Titlecase | Capitalized));

    // newName == nullptr likely means we have an empty search string.  We should leave newNameToUse
    // as nullptr so we clear the renamed column
    // Except string transformation is selected.

    if (formattingOnly)
    {
        winrt::check_hresult(SHStrDup(sourceName, &newName));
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
    if (newNameToUse != nullptr && !formattingOnly)
    {
        winrt::check_hresult(GetTrimmedFileName(trimmedName, ARRAYSIZE(trimmedName), newNameToUse));
        newNameToUse = trimmedName;
    }

    wchar_t transformedName[MAX_PATH] = { 0 };
    if (newNameToUse != nullptr &&
        (flags & (Uppercase | Lowercase | Titlecase | Capitalized)) &&
        !ContainsInvalidFilenameCharacters(newNameToUse))
    {
        // The original extension must not become formatting input in NameOnly mode.
        // In particular, the name ".TXT" is a dotfile to filesystem::path, not a
        // filename with a .TXT extension; transforming it changes the extension.
        // ExtensionOnly also needs explicit boundaries for empty replacements.
        auto transformCandidate = [&]() -> HRESULT {
            if (isFolder || !(flags & (NameOnly | ExtensionOnly)))
            {
                return GetTransformedFileName(transformedName, ARRAYSIZE(transformedName), newNameToUse, flags, isFolder);
            }

            if (flags & NameOnly)
            {
                const std::wstring originalExtension = fs::path(originalName).extension().wstring();
                std::wstring replacementStem(newNameToUse);
                if (replacementStem.size() < originalExtension.size())
                {
                    return E_INVALIDARG;
                }

                replacementStem.resize(replacementStem.size() - originalExtension.size());
                wchar_t formattedStem[MAX_PATH] = {};
                const HRESULT hr = GetTransformedFileName(formattedStem,
                                                          ARRAYSIZE(formattedStem),
                                                          replacementStem.c_str(),
                                                          flags & ~(NameOnly | ExtensionOnly),
                                                          true);
                if (FAILED(hr))
                {
                    return hr;
                }

                return StringCchPrintf(transformedName, ARRAYSIZE(transformedName), L"%s%s", formattedStem, originalExtension.c_str());
            }

            // Titlecase and Capitalized deliberately do not format extensions.
            // They must not unexpectedly format the stem when the replacement
            // removes the final dot (or when the file has no extension).
            if (!(flags & (Uppercase | Lowercase)))
            {
                return StringCchCopy(transformedName, ARRAYSIZE(transformedName), newNameToUse);
            }

            const std::wstring originalStem = fs::path(originalName).stem().wstring();
            const std::wstring originalExtension = fs::path(originalName).extension().wstring();
            if (originalExtension.empty() || std::wstring(newNameToUse) == originalStem)
            {
                return StringCchCopy(transformedName, ARRAYSIZE(transformedName), newNameToUse);
            }

            const std::wstring candidate(newNameToUse);
            if (candidate.size() < originalStem.size() + 1)
            {
                return E_INVALIDARG;
            }

            const std::wstring replacementExtension = candidate.substr(originalStem.size() + 1);
            wchar_t formattedExtension[MAX_PATH] = {};
            const HRESULT hr = GetTransformedFileName(formattedExtension,
                                                      ARRAYSIZE(formattedExtension),
                                                      replacementExtension.c_str(),
                                                      flags & ~(NameOnly | ExtensionOnly),
                                                      true);
            if (FAILED(hr))
            {
                return hr;
            }

            return StringCchPrintf(transformedName, ARRAYSIZE(transformedName), L"%s.%s", originalStem.c_str(), formattedExtension);
        };

        try
        {
            winrt::check_hresult(transformCandidate());
            newNameToUse = transformedName;
        }
        catch (...)
        {
            // Never substitute an uninitialized output buffer after a failed
            // conversion. Keep the original name and make this a no-op instead.
            newNameToUse = nullptr;
        }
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
        PWSTR path = nullptr;
        winrt::check_hresult(spItem->GetPath(&path));

        // Reject invalid replacement text instead of allowing case formatting
        // to interpret a separator as a directory and discard that prefix.
        if (ContainsInvalidFilenameCharacters(newNameToUse))
        {
            spItem->PutStatus(PowerRenameItemRenameStatus::ItemNameInvalidChar);
            wouldRename = false;
        }
        // Max file path is 260 and max folder path is 247.
        // Ref https://learn.microsoft.com/windows/win32/fileio/maximum-file-path-limitation?tabs=registry
        else if ((isFolder && lstrlen(path) + (lstrlen(newNameToUse) - lstrlen(originalName)) > 247) ||
                 lstrlen(path) + (lstrlen(newNameToUse) - lstrlen(originalName)) > 260)
        {
            spItem->PutStatus(PowerRenameItemRenameStatus::ItemNameTooLong);
            wouldRename = false;
        }

        CoTaskMemFree(path);
    }

    winrt::check_hresult(spItem->PutNewName(newNameToUse));

    CoTaskMemFree(newName);
    CoTaskMemFree(currentNewName);
    CoTaskMemFree(originalName);

    return wouldRename;
}
