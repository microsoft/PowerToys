// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Hides or takes out private data in the report's copy of the settings folder. Kept apart from Main.cpp so the
// unit tests can run it on a folder of their own.

#include "ReportPrivateData.h"

#include <cwchar>
#include <fstream>
#include <map>
#include <stdexcept>
#include <string>
#include <vector>
#include <Windows.h>
#include <winrt/Windows.Data.Json.h>
#include <winrt/Windows.Foundation.Collections.h>

#include <common/utils/json.h>

using namespace std;
using namespace std::filesystem;
using namespace winrt::Windows::Data::Json;

map<wstring, vector<wstring>> escapeInfo = {
    { L"FancyZones\\app-zone-history.json", { L"app-zone-history/app-path" } },
    { L"FancyZones\\settings.json", { L"properties/fancyzones_excluded_apps" } },
    { L"MouseWithoutBorders\\settings.json", { L"properties/SecurityKey" } }, // avoid leaking connection key
    { L"Workspaces/workspaces.json", { L"workspaces/applications/command-line-arguments" } },
    { L"AdvancedPaste/settings.json", {
        L"properties/custom-actions/value/name",
        L"properties/custom-actions/value/prompt"
        } },
};

// Before an update, the updater copies every json file of the settings folder and of each module's folder to
// ConfigBackup, in the same layout (common\updating\configBackup.h), and removes the copy after the update. If the
// update stops before that, the copy stays, and the report copies it too. So everything below is applied to the
// settings folder and to ConfigBackup alike.
const wstring configBackupFolder = L"ConfigBackup";

// Keyboard Manager files are handled by HideKeyboardManagerPrivateInfo, which takes out a file whose private data
// could not be hidden; if even that fails, the whole folder is taken out, and if that fails too, no report is
// created.
// - Every json file is cleaned, wherever it is in the folder: the profiles (one file each, named by the user), the
//   new editor's editorSettings.json, and a json file in a subfolder (a copy made by hand). The same cleaning is
//   applied to all of them, so a copy under another name is cleaned like the file it was copied from.
// - The one exception is the module's own settings.json in the folder itself (listed below), which holds the name
//   of the active profile and no mapping: it is kept as it is. A settings.json in a subfolder is cleaned.
// - Any other file in the folder itself, and any file in a subfolder that is not a log (.log), is taken out: it
//   cannot be searched for private data.
// What this does not cover:
// - A value is hidden by where it is and what it is called (the lists and members named below), not by what it
//   holds. Text written by hand in another place, or under another name, stays: a key sequence list under a
//   misspelled name or outside "remapKeys", text in the "newRemapKeys" of an ordinary remap, a member of the
//   new editor's settings in another letter case. Keyboard Manager reads none of these.
// - Only the folder with this name is handled: a copy of the whole folder next to it ("Keyboard Manager - Copy")
//   is copied to the report as it is.
// - A file in a subfolder is kept when its name ends in .log, whatever it holds.
const wstring keyboardManagerFolder = L"Keyboard Manager";
const vector<wstring> keyboardManagerFilesKeptAsIs = {
    L"settings.json",
};

// What takes the place of a value that is hidden
const wchar_t* const privateDataPlaceholder = L"<private_data>";

// The new editor's editorSettings.json keeps every mapping a second time, by id, with other member names than a
// profile has (KeyboardManagerEditorUI: EditorSettings, ShortcutSettings, ShortcutKeyMapping; written with the
// property names as they are in the code). These members hold text, a program, its arguments, a folder or a
// URI: hidden wherever they occur under exactly these names in a Keyboard Manager json file, unless empty.
// They are the kinds of value keyboardManagerProfileEscapeInfo hides in a profile. "TargetApp", the app an
// app-specific shortcut is for, is not among them: the profile keeps it too ("targetApp" of a shortcut to
// shortcut, program or URI remap), as it always did, and it is needed to diagnose such a shortcut.
// The two files do not come out alike for every mapping: of a mapping that sends text, the profile loses its
// whole section ("remapKeysToText", "remapShortcutsToText": keys and app with the text), while this file loses
// the text only and keeps the keys and the app of the same mapping.
const vector<wstring> keyboardManagerEditorPrivateMembers = {
    L"TargetText",
    L"ProgramPath",
    L"ProgramArgs",
    L"StartInDirectory",
    L"UriToOpen",
};

// These hold key codes (decimal, ';' between them), which are kept for diagnosis. Any other content is hidden.
// (Any run of digits and ';' counts as key codes here; its length is not checked.)
const vector<wstring> keyboardManagerEditorKeyMembers = {
    L"OriginalKeys",
    L"TargetKeys",
};

// Deeper than any file Keyboard Manager writes (editorSettings.json has 4 levels). A file that goes deeper is
// not searched further: it is handled like a file that could not be read.
constexpr int keyboardManagerMaxJsonDepth = 32;

// The key sequences of a profile ("remapKeys"."inProcessSequence", one key sends several keys one after another):
// a sequence of letter keys can spell out text. The list is written by hand, and Keyboard Manager keeps it through
// every save as it found it, entries it cannot use included. So it is cleaned by what may stay, not by what must
// go: see HideKeyboardManagerKeySequences. The list is found under its name, in any letter case, inside
// "remapKeys" (in any letter case) at the root of the file, and nowhere else.
const wchar_t* const keyboardManagerRemapKeysMember = L"remapKeys";
const wchar_t* const keyboardManagerKeySequencesMember = L"inProcessSequence";
const wchar_t* const keyboardManagerSequenceSourceMember = L"originalKeys";

// A key code has at most 10 digits (the largest is 4294967295)
constexpr uint32_t keyboardManagerMaxKeyCodeDigits = 10;

// Applied to every Keyboard Manager json file, not only default.json: avoid leaking personal information from
// text, URI or application mappings. (Key sequences: see above.)
const vector<wstring> keyboardManagerProfileEscapeInfo = {
    L"remapKeysToText",
    L"remapShortcutsToText",
    L"remapShortcuts/global/runProgramFilePath",
    L"remapShortcuts/global/runProgramArgs",
    L"remapShortcuts/global/runProgramStartInDir",
    L"remapShortcuts/global/openUri",
    L"remapShortcuts/appSpecific/runProgramFilePath",
    L"remapShortcuts/appSpecific/runProgramArgs",
    L"remapShortcuts/appSpecific/runProgramStartInDir",
    L"remapShortcuts/appSpecific/openUri",
};

vector<wstring> filesToDelete = {
    L"AdvancedPaste\\lastQuery.json",
    L"AdvancedPaste\\kernelQueryCache.json",
    L"PowerToys Run\\Cache",
    L"PowerRename\\replace-mru.json",
    L"PowerRename\\search-mru.json",
    L"PowerToys Run\\Settings\\UserSelectedRecord.json",
    L"PowerToys Run\\Settings\\QueryHistory.json",
    L"NewPlus\\Templates",
    L"etw",
};

vector<wstring> GetXpathArray(wstring xpath)
{
    vector<wstring> result;
    wstring cur = L"";
    for (auto ch : xpath)
    {
        if (ch == L'/')
        {
            result.push_back(cur);
            cur = L"";
            continue;
        }

        cur += ch;
    }

    if (!cur.empty())
    {
        result.push_back(cur);
    }

    return result;
}

void HideByXPath(IJsonValue& val, vector<wstring>& xpathArray, int p)
{
    if (val.ValueType() == JsonValueType::Array)
    {
        for (auto it : val.GetArray())
        {
            HideByXPath(it, xpathArray, p);
        }

        return;
    }

    if (p == xpathArray.size() - 1)
    {
        if (val.ValueType() == JsonValueType::Object)
        {
            auto obj = val.GetObjectW();
            if (obj.HasKey(xpathArray[p]))
            {
                auto privateDatavalue = JsonValue::CreateStringValue(L"<private_data>");
                obj.SetNamedValue(xpathArray[p], privateDatavalue);
            }
        }

        return;
    }

    if (val.ValueType() == JsonValueType::Object)
    {
        IJsonValue newVal;
        try
        {
            newVal = val.GetObjectW().GetNamedValue(xpathArray[p]);
        }
        catch (...)
        {
            return;
        }

        HideByXPath(newVal, xpathArray, p + 1);
    }
}

bool IsOneOf(const winrt::hstring& name, const vector<wstring>& names)
{
    for (const auto& candidate : names)
    {
        if (name == candidate)
        {
            return true;
        }
    }

    return false;
}

// True for a string of decimal digits and ';' only (an empty one included): key codes, and nothing else
bool IsKeyCodeList(const IJsonValue& value)
{
    if (value.ValueType() != JsonValueType::String)
    {
        return false;
    }

    // Checked over the full length: the string may hold a NUL
    for (const wchar_t ch : value.GetString())
    {
        if ((ch < L'0' || ch > L'9') && ch != L';')
        {
            return false;
        }
    }

    return true;
}

bool IsEmptyString(const IJsonValue& value)
{
    return value.ValueType() == JsonValueType::String && value.GetString().empty();
}

// Hides the members of the new editor's settings that hold private data (see keyboardManagerEditorPrivateMembers),
// at any depth: the mappings are in an object with one member per mapping id, which a fixed path cannot name.
// The structure, the ids and the key codes stay. Throws when the file is nested too deeply to be searched.
void HideKeyboardManagerEditorMembers(const IJsonValue& value, const int depth)
{
    if (depth > keyboardManagerMaxJsonDepth)
    {
        throw runtime_error("the json file is nested too deeply");
    }

    if (value.ValueType() == JsonValueType::Array)
    {
        for (const auto& element : value.GetArray())
        {
            HideKeyboardManagerEditorMembers(element, depth + 1);
        }

        return;
    }

    if (value.ValueType() != JsonValueType::Object)
    {
        return;
    }

    const auto object = value.GetObjectW();

    // The names first: the members are replaced below
    vector<winrt::hstring> names;
    for (const auto& member : object)
    {
        names.push_back(member.Key());
    }

    for (const auto& name : names)
    {
        const auto member = object.GetNamedValue(name);
        if (IsOneOf(name, keyboardManagerEditorPrivateMembers))
        {
            // An empty value says only that the mapping does not use this member, which helps diagnosis
            if (!IsEmptyString(member))
            {
                object.SetNamedValue(name, JsonValue::CreateStringValue(privateDataPlaceholder));
            }
        }
        else if (IsOneOf(name, keyboardManagerEditorKeyMembers))
        {
            if (!IsKeyCodeList(member))
            {
                object.SetNamedValue(name, JsonValue::CreateStringValue(privateDataPlaceholder));
            }
        }
        else
        {
            HideKeyboardManagerEditorMembers(member, depth + 1);
        }
    }
}

// True for a key code that Keyboard Manager accepts as the source key of a key sequence
// (MappingConfiguration::ParseSequenceSourceKeys): 1-254 without 231 (VK_PACKET), 260 (either Win key), or one of
// the keys that can come from the numpad (Helpers::EncodeKeyNumpadOrigin) with the numpad bit (bit 31) set.
bool IsKeySequenceSourceKeyCode(const uint64_t code)
{
    constexpr uint64_t numpadOriginBit = 1ull << 31;
    constexpr uint64_t winBoth = 260;
    if ((code & numpadOriginBit) == 0)
    {
        return (code >= 1 && code <= 0xFE && code != VK_PACKET) || code == winBoth;
    }

    switch (code & ~numpadOriginBit)
    {
    case VK_LEFT:
    case VK_RIGHT:
    case VK_UP:
    case VK_DOWN:
    case VK_INSERT:
    case VK_DELETE:
    case VK_PRIOR:
    case VK_NEXT:
    case VK_HOME:
    case VK_END:
    case VK_RETURN:
    case VK_DIVIDE:
        return true;
    default:
        return false;
    }
}

// True for a string that is one key code as Keyboard Manager reads the source key of a key sequence: decimal
// digits only, not more of them than a key code can have, and a code it accepts there. Any other run of digits
// is not a key code and can be anything.
bool IsPlainKeyCode(const IJsonValue& value)
{
    if (value.ValueType() != JsonValueType::String)
    {
        return false;
    }

    const winrt::hstring text = value.GetString();
    if (text.empty() || text.size() > keyboardManagerMaxKeyCodeDigits)
    {
        return false;
    }

    // Checked over the full length: the string may hold a NUL
    uint64_t code = 0;
    for (const wchar_t ch : text)
    {
        if (ch < L'0' || ch > L'9')
        {
            return false;
        }

        code = code * 10 + static_cast<uint64_t>(ch - L'0');
    }

    return IsKeySequenceSourceKeyCode(code);
}

// The members of object whose name is name in any letter case. Keyboard Manager reads the exact name only, but
// the file keeps a member whose name differs from it in letter case only, with whatever was written there.
// (A name that differs in more than letter case is not found.)
vector<winrt::hstring> MemberNamesIgnoringCase(const JsonObject& object, const wchar_t* const name)
{
    vector<winrt::hstring> names;
    for (const auto& member : object)
    {
        if (_wcsicmp(member.Key().c_str(), name) == 0)
        {
            names.push_back(member.Key());
        }
    }

    return names;
}

// Cleans one value of "inProcessSequence". What stays is the number of entries, the member names of an entry and
// its source key ("originalKeys") when that is a plain key code (see IsPlainKeyCode): enough to tell which key has
// a sequence and whether the entry has the shape Keyboard Manager reads. Everything else is replaced by the
// placeholder: the keys that are sent, a source key that is not a plain key code (the two members swapped, a run
// of digits that is not a key code), any member under another name (a misspelled or an added one), an element
// that is not an object, and a value that is not a list.
void HideKeyboardManagerKeySequenceList(const JsonObject& remapKeys, const winrt::hstring& listName)
{
    const auto list = remapKeys.GetNamedValue(listName);
    if (list.ValueType() != JsonValueType::Array)
    {
        remapKeys.SetNamedValue(listName, JsonValue::CreateStringValue(privateDataPlaceholder));
        return;
    }

    const auto entries = list.GetArray();
    for (uint32_t i = 0; i < entries.Size(); i++)
    {
        const auto entry = entries.GetAt(i);
        if (entry.ValueType() != JsonValueType::Object)
        {
            entries.SetAt(i, JsonValue::CreateStringValue(privateDataPlaceholder));
            continue;
        }

        const auto entryObject = entry.GetObjectW();

        // The names first: the members are replaced below
        vector<winrt::hstring> names;
        for (const auto& member : entryObject)
        {
            names.push_back(member.Key());
        }

        for (const auto& name : names)
        {
            if (name == keyboardManagerSequenceSourceMember && IsPlainKeyCode(entryObject.GetNamedValue(name)))
            {
                continue;
            }

            entryObject.SetNamedValue(name, JsonValue::CreateStringValue(privateDataPlaceholder));
        }
    }
}

// Cleans the key sequences of a profile (see keyboardManagerKeySequencesMember).
void HideKeyboardManagerKeySequences(const JsonObject& root)
{
    for (const auto& remapKeysName : MemberNamesIgnoringCase(root, keyboardManagerRemapKeysMember))
    {
        const auto remapKeys = root.GetNamedValue(remapKeysName);
        if (remapKeys.ValueType() != JsonValueType::Object)
        {
            continue;
        }

        const auto remapKeysObject = remapKeys.GetObjectW();
        for (const auto& listName : MemberNamesIgnoringCase(remapKeysObject, keyboardManagerKeySequencesMember))
        {
            HideKeyboardManagerKeySequenceList(remapKeysObject, listName);
        }
    }
}

// What is hidden in a Keyboard Manager json file in addition to keyboardManagerProfileEscapeInfo
void HideKeyboardManagerMembers(const JsonObject& root)
{
    HideKeyboardManagerKeySequences(root);
    HideKeyboardManagerEditorMembers(root, 0);
}

// Returns false when the file was left as it is, because it could not be parsed or written. hideMore, if given,
// is applied to the parsed file after escapePaths.
bool HideForFile(const path& dir, const wstring& relativePath, const vector<wstring>& escapePaths, void (*hideMore)(const JsonObject&) = nullptr)
{
    path jsonPath = dir;
    jsonPath.append(relativePath);
    auto jObject = json::from_file(jsonPath.wstring());
    if (!jObject.has_value())
    {
        wprintf(L"Failed to parse file %s\n", jsonPath.c_str());
        return false;
    }

    JsonValue jValue = json::value(jObject.value());
    for (auto xpath : escapePaths)
    {
        vector<wstring> xpathArray = GetXpathArray(xpath);
        HideByXPath(jValue, xpathArray, 0);
    }

    if (hideMore != nullptr)
    {
        hideMore(jObject.value());
    }

    // Same output as json::to_file, which does not tell whether the file was written.
    ofstream output{ jsonPath, ios::binary };
    output << winrt::to_string(jObject.value().Stringify());
    output.flush();
    if (!output.good())
    {
        wprintf(L"Failed to write file %s\n", jsonPath.c_str());
        return false;
    }

    return true;
}

bool DeleteFolder(wstring path)
{
    error_code err;
    remove_all(path, err);
    if (err.value() != 0)
    {
        wprintf_s(L"Failed to delete %s. Error code: %d\n", path.c_str(), err.value());
        return false;
    }

    return true;
}

// The report is stopped before it is zipped: delete the working copy, which may still hold data that was not hidden
// yet. If that fails, the file that could not be cleaned is probably what stops the delete: say where the copy is.
void DeleteReportCopyOrSayWhere(const path& reportDir)
{
    if (!DeleteFolder(reportDir))
    {
        wprintf_s(L"The report's working copy was left in %s; delete it by hand\n", reportDir.c_str());
    }
}

// A json file whose private data could not be hidden (a Keyboard Manager profile, the new editor's settings, or
// a file of another module that the tool cleans) must not stay in the report as it is: either it could not be
// parsed, so it cannot be searched for private data, or the result could not be written back. Leave a short
// note in its place, worded for both cases: that the file was there and could not be processed is useful for
// diagnosis, and without the note the report would look as if the module had no such file.
// Returns false when the file could neither be replaced nor deleted, so its content is still in the report.
bool ReplaceFileContentWithNote(const path& profilePath)
{
    bool replaced = false;
    try
    {
        ofstream note{ profilePath, ios::binary | ios::trunc };
        note << R"({"bugReportToolNote":"The private data in this file could not be hidden: the file could not be read as JSON, or it could not be rewritten. Its content was removed from the report."})";
        note.flush();
        replaced = note.good();
    }
    catch (...)
    {
    }

    if (replaced)
    {
        return true;
    }

    error_code err;
    remove(profilePath, err);
    if (err.value() != 0)
    {
        wprintf_s(L"Failed to delete %s. Error code: %d\n", profilePath.c_str(), err.value());
        return false;
    }

    return true;
}

// The report holds copies, which keep the attributes of the user's files: a profile the user made read-only would
// otherwise be neither rewritten nor replaced, and a hidden or system one could not be rewritten in place either
// (creating a file over an existing one fails unless the same two attributes are asked for), so it would be
// deleted where it only had to be cleaned. Only the copy is changed.
void ClearAttributesThatBlockRewrite(const path& filePath)
{
    constexpr DWORD blocking = FILE_ATTRIBUTE_READONLY | FILE_ATTRIBUTE_HIDDEN | FILE_ATTRIBUTE_SYSTEM;
    const DWORD attributes = GetFileAttributesW(filePath.c_str());
    if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & blocking) != 0)
    {
        // A file with no attribute left is set to "normal": 0 is not a valid value on its own
        const DWORD remaining = attributes & ~blocking;
        SetFileAttributesW(filePath.c_str(), remaining != 0 ? remaining : FILE_ATTRIBUTE_NORMAL);
    }
}

bool IsKeyboardManagerFileKeptAsIs(const path& filename)
{
    for (const auto& name : keyboardManagerFilesKeptAsIs)
    {
        if (_wcsicmp(filename.c_str(), name.c_str()) == 0)
        {
            return true;
        }
    }

    return false;
}

// Hides the private data of every Keyboard Manager file under folder (dir is the root it is relative to). Returns
// false when some of it could still be in the report.
bool HideKeyboardManagerFiles(const path& dir, const path& folder)
{
    // Keyboard Manager keeps one file per profile, named by the user, and the new editor its settings. The json
    // files are all cleaned in the same way ("profiles" below). List the files first: they are rewritten below.
    vector<path> profiles;
    vector<path> otherFiles;
    error_code err;
    for (directory_iterator it{ folder, err }; !err && it != directory_iterator{}; it.increment(err))
    {
        error_code entryErr;
        const bool regularFile = it->is_regular_file(entryErr);
        if (entryErr)
        {
            // What the entry is cannot be told, so it cannot be skipped as "not a file" either
            wprintf(L"Failed to check the Keyboard Manager file %s\n", it->path().c_str());
            return false;
        }

        if (!regularFile)
        {
            continue;
        }

        const auto filename = it->path().filename();
        if (_wcsicmp(filename.extension().c_str(), L".json") != 0)
        {
            // Not a file Keyboard Manager reads: a temporary file left behind when a save was interrupted, or a
            // copy made by hand ("Work.json.bak"). Either can hold a whole profile.
            otherFiles.push_back(it->path());
        }
        else if (!IsKeyboardManagerFileKeptAsIs(filename))
        {
            profiles.push_back(it->path());
        }
    }

    if (err)
    {
        wprintf(L"Failed to list the Keyboard Manager files\n");
        return false;
    }

    // The files in subfolders. Keyboard Manager writes only logs (.log) there, so any other file is a copy made by
    // hand (a folder of backups: "Work.json", "Work.json.bak") or left behind: a json file is cleaned like a
    // profile, and a file of another kind is taken out.
    for (recursive_directory_iterator it{ folder, err }; !err && it != recursive_directory_iterator{}; it.increment(err))
    {
        error_code entryErr;
        const bool regularFile = it->is_regular_file(entryErr);
        if (entryErr)
        {
            wprintf(L"Failed to check the Keyboard Manager file %s\n", it->path().c_str());
            return false;
        }

        // The files of the folder itself (depth 0) were handled above
        if (it.depth() == 0 || !regularFile)
        {
            continue;
        }

        const auto extension = it->path().extension();
        if (_wcsicmp(extension.c_str(), L".json") == 0)
        {
            profiles.push_back(it->path());
        }
        else if (_wcsicmp(extension.c_str(), L".log") != 0)
        {
            otherFiles.push_back(it->path());
        }
    }

    if (err)
    {
        wprintf(L"Failed to list the Keyboard Manager files\n");
        return false;
    }

    // One profile at a time, so that a failure does not leave the other profiles as they are.
    bool allHidden = true;
    for (const auto& profile : profiles)
    {
        ClearAttributesThatBlockRewrite(profile);
        bool hidden = false;
        try
        {
            hidden = HideForFile(dir, profile.lexically_relative(dir).wstring(), keyboardManagerProfileEscapeInfo, HideKeyboardManagerMembers);
        }
        catch (...)
        {
            wprintf(L"Failed to hide private data in %s\n", profile.c_str());
        }

        if (!hidden && !ReplaceFileContentWithNote(profile))
        {
            allHidden = false;
        }
    }

    for (const auto& otherFile : otherFiles)
    {
        ClearAttributesThatBlockRewrite(otherFile);
        if (!DeleteFolder(otherFile.wstring()))
        {
            allHidden = false;
        }
    }

    return allHidden;
}

// Returns false when private Keyboard Manager data could still be in the report.
bool HideKeyboardManagerPrivateInfo(const path& dir)
{
    const path folder = dir / keyboardManagerFolder;
    error_code err;
    if (!exists(folder, err))
    {
        if (!err)
        {
            return true;
        }

        wprintf(L"Failed to check the Keyboard Manager folder %s\n", folder.c_str());
        return false;
    }

    if (HideKeyboardManagerFiles(dir, folder))
    {
        return true;
    }

    // Something could not be cleaned (the files that were not listed cannot be handled one by one): take the whole
    // folder out of the report instead.
    wprintf(L"Removing the Keyboard Manager folder %s from the report\n", folder.c_str());
    return DeleteFolder(folder.wstring());
}

// Hides the private data in one file of another module (see escapeInfo), with the same policy as for a Keyboard
// Manager file: a file whose private data could not be hidden (it cannot be parsed, or the result cannot be
// written back) is replaced by a note or, failing that, taken out of the report, and if that fails too, the
// report is not created. Returns false when the private data could still be in the report.
bool HideOtherModuleFile(const path& dir, const wstring& relativePath, const vector<wstring>& escapePaths)
{
    path filePath = dir;
    filePath.append(relativePath);

    error_code err;
    if (!exists(filePath, err) && !err)
    {
        // The module has no such file (it was never used): nothing to hide
        return true;
    }

    // The copy keeps the attributes of the user's file (see ClearAttributesThatBlockRewrite)
    ClearAttributesThatBlockRewrite(filePath);

    bool hidden = false;
    try
    {
        hidden = HideForFile(dir, relativePath, escapePaths);
    }
    catch (...)
    {
        wprintf(L"Failed to hide private data in %s\n", filePath.c_str());
    }

    if (hidden)
    {
        return true;
    }

    // A note in its place (see ReplaceFileContentWithNote), or the file is deleted
    wprintf(L"Removing the content of %s from the report\n", filePath.c_str());
    if (ReplaceFileContentWithNote(filePath))
    {
        return true;
    }

    // Whatever is at this path instead of a file that can be replaced or deleted
    return DeleteFolder(filePath.wstring());
}

// Hides the private data in one copy of the settings folder: the report's, or the updater's (ConfigBackup), which
// has the same layout. Returns false when private data could still be in it.
bool HideUserPrivateInfoInSettingsCopy(const filesystem::path& dir)
{
    bool allHidden = true;

    // Replace data in json files
    for (auto& it : escapeInfo)
    {
        allHidden = HideOtherModuleFile(dir, it.first, it.second) && allHidden;
    }

    allHidden = HideKeyboardManagerPrivateInfo(dir) && allHidden;

    // Delete files. A path that is not there is not a failure; one that is there and cannot be deleted is.
    for (auto it : filesToDelete)
    {
        auto path = dir;
        path = path.append(it);
        allHidden = DeleteFolder(path) && allHidden;
    }

    return allHidden;
}

// Returns false when private data could still be in the report.
bool HideUserPrivateInfo(const filesystem::path& dir)
{
    bool hidden = HideUserPrivateInfoInSettingsCopy(dir);

    // The updater's copy, if an update stopped before removing it.
    const path configBackup = dir / configBackupFolder;
    error_code err;
    if (exists(configBackup, err))
    {
        hidden = HideUserPrivateInfoInSettingsCopy(configBackup) && hidden;
    }
    else if (err)
    {
        wprintf(L"Failed to check the folder %s\n", configBackup.c_str());
        hidden = DeleteFolder(configBackup.wstring()) && hidden;
    }

    return hidden;
}
