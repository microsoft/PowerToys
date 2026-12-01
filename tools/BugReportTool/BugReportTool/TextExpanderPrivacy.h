#pragma once

#include <Windows.h>

#include <algorithm>
#include <cstdint>
#include <cwchar>
#include <cwctype>
#include <filesystem>
#include <fstream>
#include <string>
#include <string_view>
#include <system_error>
#include <vector>

#include <common/utils/json.h>

namespace TextExpanderPrivacy {
// The snippets file's name, which the engine (SnippetStore.FileName) and the
// editor (TextExpanderSnippetFileNames.Current) use.
inline constexpr wchar_t SnippetFileName[] =
    L"PowerToysTextExpanderSnippets.json";

// Matches SnippetPathResolution's encoding for literal picker paths.
inline constexpr std::wstring_view LiteralPathPrefix = L"literal:\"";

// Win32 file identity (volume serial + 64-bit file index) matching the same
// underlying file across case variants, hardlinks, and file symbolic links.
struct FileIdentity {
  DWORD volumeSerialNumber{0};
  DWORD fileIndexHigh{0};
  DWORD fileIndexLow{0};

  constexpr bool operator==(const FileIdentity &other) const noexcept = default;
};

// Transient errors on live files owned by other running modules (e.g., rotating
// logs, temporary files removed mid-walk, or exclusively locked files).
inline constexpr bool IsTransientFileError(DWORD code) noexcept {
  switch (code) {
  case ERROR_FILE_NOT_FOUND:
  case ERROR_PATH_NOT_FOUND:
  case ERROR_SHARING_VIOLATION:
  case ERROR_LOCK_VIOLATION:
    return true;
  default:
    return false;
  }
}

inline bool IsTransientFileError(const std::error_code &error) noexcept {
  return error.category() == std::system_category() &&
         IsTransientFileError(static_cast<DWORD>(error.value()));
}

// Network, disconnected-drive, device, and access errors produced when probing
// an unreachable external path (e.g., an offline UNC share or unmounted drive).
inline constexpr bool IsUnreachableExternalWin32Error(DWORD code) noexcept {
  switch (code) {
  case ERROR_FILE_NOT_FOUND:
  case ERROR_PATH_NOT_FOUND:
  case ERROR_ACCESS_DENIED:
  case ERROR_INVALID_DRIVE:
  case ERROR_NOT_READY:
  case ERROR_WRONG_DISK:
  case ERROR_REM_NOT_LIST:
  case ERROR_BAD_NETPATH:
  case ERROR_NETWORK_BUSY:
  case ERROR_DEV_NOT_EXIST:
  case ERROR_UNEXP_NET_ERR:
  case ERROR_NETNAME_DELETED:
  case ERROR_NETWORK_ACCESS_DENIED:
  case ERROR_BAD_NET_NAME:
  case ERROR_REQ_NOT_ACCEP:
  case ERROR_SEM_TIMEOUT:
  case ERROR_INVALID_NAME:
  case ERROR_BAD_PATHNAME:
  case ERROR_UNRECOGNIZED_VOLUME:
  case ERROR_NO_MEDIA_IN_DRIVE:
  case ERROR_NO_NET_OR_BAD_PATH:
  case ERROR_EXTENDED_ERROR:
  case ERROR_NO_NETWORK:
  case ERROR_CONNECTION_REFUSED:
  case ERROR_NETWORK_UNREACHABLE:
  case ERROR_HOST_UNREACHABLE:
  case ERROR_DOWNGRADE_DETECTED:
  case ERROR_LOGON_FAILURE:
  case ERROR_TRUSTED_RELATIONSHIP_FAILURE:
  case ERROR_CANT_ACCESS_FILE:
  case ERROR_BAD_USERNAME:
    return true;
  default:
    return false;
  }
}

inline bool IsUnreachableExternalError(const std::error_code &error) noexcept {
  return error.category() == std::system_category() &&
         IsUnreachableExternalWin32Error(static_cast<DWORD>(error.value()));
}

inline std::filesystem::path
StripExtendedPathPrefix(const std::filesystem::path &path) {
  const std::wstring raw = path.wstring();
  if (raw.size() >= 8 && _wcsnicmp(raw.c_str(), L"\\\\?\\UNC\\", 8) == 0) {
    return std::filesystem::path(L"\\\\" + raw.substr(8));
  }
  if (raw.size() >= 4 && (raw.compare(0, 4, L"\\\\?\\") == 0 ||
                          raw.compare(0, 4, L"\\\\.\\") == 0)) {
    return std::filesystem::path(raw.substr(4));
  }
  return path;
}

inline std::vector<std::wstring>
SplitNormalizedComponents(const std::filesystem::path &path) {
  std::vector<std::wstring> parts;
  for (const auto &part : path.lexically_normal()) {
    const std::wstring text = part.wstring();
    if (!text.empty() && text != L"." && text != L"\\" && text != L"/") {
      parts.push_back(text);
    }
  }
  return parts;
}

// Case-insensitive lexical containment check on Windows paths. Conservatively
// returns true if either path is not absolute so ambiguous errors fail closed.
inline bool IsLexicallyInside(const std::filesystem::path &candidate,
                              const std::filesystem::path &root) {
  const std::filesystem::path cleanCandidate =
      StripExtendedPathPrefix(candidate).lexically_normal();
  const std::filesystem::path cleanRoot =
      StripExtendedPathPrefix(root).lexically_normal();

  if (!cleanCandidate.is_absolute() || !cleanRoot.is_absolute()) {
    return true;
  }

  const auto candidateParts = SplitNormalizedComponents(cleanCandidate);
  const auto rootParts = SplitNormalizedComponents(cleanRoot);
  if (rootParts.empty() || candidateParts.size() < rootParts.size()) {
    return false;
  }

  for (size_t i = 0; i < rootParts.size(); ++i) {
    if (_wcsicmp(candidateParts[i].c_str(), rootParts[i].c_str()) != 0) {
      return false;
    }
  }

  return true;
}

// Checks lexical containment against both raw and weakly-canonical settingsRoot
// so 8.3 short-path vs long-path differences never misclassify a local path.
inline bool
IsLexicallyInsideSettingsRoot(const std::filesystem::path &candidate,
                              const std::filesystem::path &settingsRoot) {
  if (IsLexicallyInside(candidate, settingsRoot)) {
    return true;
  }

  std::error_code error;
  const std::filesystem::path canonicalRoot =
      std::filesystem::weakly_canonical(settingsRoot, error);
  return !error && IsLexicallyInside(candidate, canonicalRoot);
}

// Queries a regular file's Win32 identity using metadata-only access (desired
// access 0), which works even when another process holds an exclusive read/write
// lock. Follows file symlinks (matching std::filesystem::equivalent semantics).
inline bool TryGetFileIdentity(const std::filesystem::path &file,
                               FileIdentity &identity, DWORD &win32Error) {
  win32Error = ERROR_SUCCESS;
  HANDLE handle = CreateFileW(
      file.c_str(), 0,
      FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr,
      OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr);
  if (handle == INVALID_HANDLE_VALUE) {
    win32Error = GetLastError();
    return false;
  }

  BY_HANDLE_FILE_INFORMATION info{};
  const BOOL ok = GetFileInformationByHandle(handle, &info);
  if (!ok) {
    win32Error = GetLastError();
  }
  CloseHandle(handle);

  if (!ok) {
    return false;
  }

  if ((info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) {
    win32Error = ERROR_DIRECTORY;
    return false;
  }

  identity.volumeSerialNumber = info.dwVolumeSerialNumber;
  identity.fileIndexHigh = info.nFileIndexHigh;
  identity.fileIndexLow = info.nFileIndexLow;
  return true;
}

// Pre-collects Win32 file identities for any existing snippet files so copying
// and exclusion can match hardlinks and file symlinks without repeated live
// filesystem walks. Tolerates non-existent files and unreachable offline
// external paths (UNC/unmounted drives lexically outside settingsRoot).
inline bool
CollectSnippetFileIdentities(const std::filesystem::path &settingsRoot,
                             const std::vector<std::filesystem::path> &snippetFiles,
                             std::vector<FileIdentity> &identities) {
  identities.clear();
  for (const std::filesystem::path &snippetFile : snippetFiles) {
    FileIdentity id{};
    DWORD win32Error = ERROR_SUCCESS;
    if (TryGetFileIdentity(snippetFile, id, win32Error)) {
      if (std::find(identities.begin(), identities.end(), id) ==
          identities.end()) {
        identities.push_back(id);
      }
      continue;
    }

    if (win32Error == ERROR_FILE_NOT_FOUND ||
        win32Error == ERROR_PATH_NOT_FOUND || win32Error == ERROR_DIRECTORY) {
      continue;
    }

    if (IsUnreachableExternalWin32Error(win32Error) &&
        !IsLexicallyInsideSettingsRoot(snippetFile, settingsRoot)) {
      continue;
    }

    return false;
  }

  return true;
}

inline bool
ShouldExcludeByIdentity(const std::filesystem::path &filePath,
                        const std::vector<FileIdentity> *excludedFileIds) {
  if (!excludedFileIds || excludedFileIds->empty()) {
    return false;
  }

  FileIdentity id{};
  DWORD win32Error = ERROR_SUCCESS;
  if (!TryGetFileIdentity(filePath, id, win32Error)) {
    // Fail closed for privacy: do not copy a file whose identity cannot be
    // verified against the excluded snippet file IDs.
    return true;
  }

  return std::find(excludedFileIds->begin(), excludedFileIds->end(), id) !=
         excludedFileIds->end();
}

// Whether a file is a snippets file, or a copy Text Expander makes of one, for
// a snippets file named <base>.json: backups
// ("snippets.json.backup-20261029-145200"), keep-both copies
// ("snippets (LAPTOP).json") and temporary files
// ("snippets.json.tmp-1a2b3c4d", ".snippets.json.<guid>.tmp"). All start with
// the base, maybe after a dot, and the base ends there, so "snippetsmith.json"
// doesn't count. The base can start with a dot itself (".private").
inline bool IsSnippetFileFamily(const std::wstring &fileName,
                                const std::wstring &base) {
  const auto startsWithBase = [&base](std::wstring_view name) {
    return !base.empty() && name.size() >= base.size() &&
           _wcsnicmp(name.data(), base.c_str(), base.size()) == 0 &&
           (name.size() == base.size() || name[base.size()] == L'.' ||
            name[base.size()] == L' ');
  };

  return startsWithBase(fileName) ||
         (!fileName.empty() && fileName.front() == L'.' &&
          startsWithBase(std::wstring_view(fileName).substr(1)));
}

inline bool
CopyDirectoryWithoutLinks(const std::filesystem::path &source,
                          const std::filesystem::path &destination,
                          const std::vector<FileIdentity> *excludedFileIds,
                          bool isRoot) {
  namespace fs = std::filesystem;

  std::error_code error;
  fs::directory_iterator entry(source, error);
  if (error) {
    if (!isRoot && IsTransientFileError(error)) {
      return true;
    }
    return false;
  }

  fs::create_directories(destination, error);
  if (error) {
    return false;
  }

  const fs::directory_iterator end;
  for (; entry != end; entry.increment(error)) {
    if (error) {
      return false;
    }

    // Runner holds this synchronization file exclusively for its lifetime.
    if (_wcsicmp(entry->path().filename().c_str(),
                 L"settings.json.cli-lock") == 0) {
      continue;
    }

    const fs::path target = destination / entry->path().filename();
    fs::file_status link = entry->symlink_status(error);
    if (error) {
      if (IsTransientFileError(error)) {
        error.clear();
        continue;
      }
      return false;
    }

    if (fs::is_symlink(link) || link.type() == fs::file_type::junction) {
      // Only a link to a file is copied; a link to a folder, or to nothing, is
      // left out.
      std::error_code targetError;
      if (fs::is_regular_file(fs::status(entry->path(), targetError)) &&
          !targetError) {
        if (ShouldExcludeByIdentity(entry->path(), excludedFileIds)) {
          continue;
        }

        fs::copy_file(entry->path(), target,
                      fs::copy_options::overwrite_existing, error);
        if (error) {
          if (IsTransientFileError(error)) {
            std::error_code removeError;
            fs::remove(target, removeError);
            error.clear();
            continue;
          }
          return false;
        }
      }

      continue;
    }

    if (fs::is_directory(link)) {
      if (!CopyDirectoryWithoutLinks(entry->path(), target, excludedFileIds,
                                     false)) {
        return false;
      }

      continue;
    }

    if (ShouldExcludeByIdentity(entry->path(), excludedFileIds)) {
      continue;
    }

    fs::copy_file(entry->path(), target, fs::copy_options::overwrite_existing,
                  error);
    if (error) {
      if (IsTransientFileError(error)) {
        std::error_code removeError;
        fs::remove(target, removeError);
        error.clear();
        continue;
      }
      return false;
    }
  }

  return !error;
}

// Copies the settings tree for a report without going through directory links
// (symbolic links and junctions). When excludedFileIds is provided, files whose
// Win32 file identity matches (including hardlinks and file symlinks) are
// skipped during copy so no second live settingsRoot walk is needed. Tolerates
// transient missing/locked files owned by unrelated running modules.
inline bool
CopyWithoutDirectoryLinks(
    const std::filesystem::path &source,
    const std::filesystem::path &destination,
    const std::vector<FileIdentity> *excludedFileIds = nullptr) {
  return CopyDirectoryWithoutLinks(source, destination, excludedFileIds, true);
}

// Removes staged files in reportRoot whose live counterparts in settingsRoot
// match any of the given Win32 file identities. Walks the static reportRoot
// once instead of walking live settingsRoot per snippet file, and tolerates
// transient live file errors on unrelated entries.
inline bool ExcludeCopiedSnippetIdentities(
    const std::filesystem::path &settingsRoot,
    const std::filesystem::path &reportRoot,
    const std::vector<FileIdentity> &identities) {
  namespace fs = std::filesystem;

  if (identities.empty()) {
    return true;
  }

  std::error_code error;
  if (!fs::exists(reportRoot, error)) {
    return !error;
  }

  const fs::path canonicalReportRoot = fs::canonical(reportRoot, error);
  if (error) {
    return false;
  }

  std::vector<fs::path> toRemove;
  fs::recursive_directory_iterator entry(canonicalReportRoot, error);
  if (error) {
    return false;
  }

  const fs::recursive_directory_iterator end;
  for (; entry != end; entry.increment(error)) {
    if (error) {
      return false;
    }

    const bool regularFile = entry->is_regular_file(error);
    if (error) {
      return false;
    }
    if (!regularFile) {
      continue;
    }

    const fs::path relative =
        entry->path().lexically_relative(canonicalReportRoot);
    if (relative.empty() || relative.is_absolute() ||
        *relative.begin() == L"..") {
      return false;
    }

    FileIdentity liveIdentity{};
    DWORD win32Error = ERROR_SUCCESS;
    if (!TryGetFileIdentity(settingsRoot / relative, liveIdentity,
                            win32Error)) {
      if (IsTransientFileError(win32Error) || win32Error == ERROR_DIRECTORY ||
          win32Error == ERROR_ACCESS_DENIED) {
        continue;
      }
      return false;
    }

    if (std::find(identities.begin(), identities.end(), liveIdentity) !=
        identities.end()) {
      toRemove.push_back(entry->path());
    }
  }

  if (error) {
    return false;
  }

  for (const fs::path &path : toRemove) {
    fs::remove_all(path, error);
    if (error) {
      return false;
    }
  }

  return true;
}

inline bool ExcludeCopiedSnippetFile(const std::filesystem::path &settingsRoot,
                                     const std::filesystem::path &reportRoot,
                                     const std::filesystem::path &sourceFile) {
  std::vector<FileIdentity> identities;
  if (!CollectSnippetFileIdentities(settingsRoot, {sourceFile}, identities)) {
    return false;
  }

  return ExcludeCopiedSnippetIdentities(settingsRoot, reportRoot, identities);
}

// Reads a location setting the way the engine reads snippets_path: a string,
// bare or wrapped as
// {"value": ...}, trimmed of spaces and quotes, with environment variables
// expanded unless the value encodes a literal picker path. Leaves location
// empty when the setting is missing, empty or not fully qualified. Returns
// false when the value can't be read, so callers can fail closed.
inline bool
ReadLocationSetting(const winrt::Windows::Data::Json::JsonObject &properties,
                    const wchar_t *key, std::filesystem::path &location) {
  using namespace winrt::Windows::Data::Json;

  location.clear();
  if (!properties.HasKey(key)) {
    return true;
  }

  JsonValue pathValue = properties.GetNamedValue(key);
  if (pathValue.ValueType() == JsonValueType::Object) {
    JsonObject wrappedValue = pathValue.GetObjectW();
    if (!wrappedValue.HasKey(L"value")) {
      return false;
    }

    pathValue = wrappedValue.GetNamedValue(L"value");
  }

  if (pathValue.ValueType() != JsonValueType::String) {
    return false;
  }

  std::wstring configured{pathValue.GetString().c_str()};
  while (!configured.empty() && std::iswspace(configured.front())) {
    configured.erase(configured.begin());
  }
  while (!configured.empty() && std::iswspace(configured.back())) {
    configured.pop_back();
  }

  std::wstring resolved;
  if (configured.size() > LiteralPathPrefix.size() && configured.back() == L'"' &&
      configured.compare(0, LiteralPathPrefix.size(), LiteralPathPrefix) == 0) {
    resolved = configured.substr(LiteralPathPrefix.size(),
                                 configured.size() - LiteralPathPrefix.size() - 1);
  } else {
    while (!configured.empty() && configured.front() == L'"') {
      configured.erase(configured.begin());
    }
    while (!configured.empty() && configured.back() == L'"') {
      configured.pop_back();
    }

    if (configured.empty()) {
      return true;
    }

    DWORD expandedSize =
        ExpandEnvironmentStringsW(configured.c_str(), nullptr, 0);
    if (expandedSize == 0) {
      return false;
    }

    resolved.resize(expandedSize);
    DWORD written = ExpandEnvironmentStringsW(configured.c_str(), resolved.data(),
                                              expandedSize);
    if (written == 0 || written > expandedSize) {
      return false;
    }

    resolved.resize(written - 1);
  }

  std::filesystem::path candidate(resolved);

  // The engine ignores locations that are not fully qualified and uses its
  // default file.
  if (candidate.is_absolute()) {
    location = candidate;
  }

  return true;
}

// The snippets files at a configured location: as in the engine and the
// editor, the path is the snippets file, whatever its name and whether or not
// it's there, so one that was moved, renamed or deleted still has its backups
// and temporary files beside it left out; the default-named file beside it goes
// too. A folder that earlier builds kept in the setting has that file in it.
// If location points to an unreachable external path (e.g., offline UNC share
// or disconnected drive lexically outside settingsRoot), treats it as
// non-existent/external instead of aborting report generation.
inline bool SnippetFilesAt(const std::filesystem::path &location,
                           const std::filesystem::path &settingsRoot,
                           std::vector<std::filesystem::path> &snippetFiles) {
  namespace fs = std::filesystem;

  std::error_code error;
  bool exists = fs::exists(location, error);
  if (error) {
    if (IsUnreachableExternalError(error) &&
        !IsLexicallyInsideSettingsRoot(location, settingsRoot)) {
      return true;
    }
    return false;
  }

  bool isDirectory = exists && fs::is_directory(location, error);
  if (error) {
    if (IsUnreachableExternalError(error) &&
        !IsLexicallyInsideSettingsRoot(location, settingsRoot)) {
      return true;
    }
    return false;
  }

  if (isDirectory) {
    snippetFiles = {location / SnippetFileName};
  } else {
    snippetFiles = {location, location.parent_path() / SnippetFileName};
  }

  return true;
}

// Resolves the snippets files using the engine's
// SnippetStore.ResolveConfiguredPathInfo rules: the configured file, with the
// default-named file beside it, or the file in the default folder. Returns
// false when a location cannot be determined, so callers can refuse to create a
// report instead of risking that it contains the user's snippets.
inline bool
ResolveSnippetFiles(const std::filesystem::path &settingsRoot,
                    std::vector<std::filesystem::path> &snippetFiles) {
  namespace fs = std::filesystem;
  using namespace winrt::Windows::Data::Json;

  snippetFiles = {settingsRoot / L"TextExpander" / SnippetFileName};
  fs::path settingsFile = settingsRoot / L"TextExpander" / L"settings.json";

  std::error_code error;
  bool settingsFileExists = fs::exists(settingsFile, error);
  if (error) {
    return false;
  }

  if (!settingsFileExists) {
    return true;
  }

  // The engine reads this file with a different JSON parser, so a file rejected
  // here may still configure a custom snippet location for the engine.
  auto settings = json::from_file(settingsFile.wstring());
  if (!settings) {
    return false;
  }

  if (!settings->HasKey(L"properties")) {
    return true;
  }

  JsonValue propertiesValue = settings->GetNamedValue(L"properties");
  if (propertiesValue.ValueType() != JsonValueType::Object) {
    return false;
  }

  JsonObject properties = propertiesValue.GetObjectW();
  fs::path configured;
  return ReadLocationSetting(properties, L"snippets_path", configured) &&
         (configured.empty() ||
          SnippetFilesAt(configured, settingsRoot, snippetFiles));
}

// Removes from a folder of the report, if it's there, each file or folder that
// matches, without looking inside it. Only the folder's own entries are looked
// at unless recursive. Returns false on any error.
template <typename Matches>
inline bool RemoveFromReport(const std::filesystem::path &folder,
                             bool recursive, Matches matches) {
  namespace fs = std::filesystem;

  std::error_code error;
  bool exists = fs::exists(folder, error) && fs::is_directory(folder, error);
  if (error || !exists) {
    return !error;
  }

  std::vector<fs::path> removed;
  fs::recursive_directory_iterator entry(folder, error);
  const fs::recursive_directory_iterator end;
  for (; !error && entry != end; entry.increment(error)) {
    bool directory = entry->is_directory(error);
    if (error) {
      break;
    }

    if (matches(entry->path(), directory)) {
      removed.push_back(entry->path());
      entry.disable_recursion_pending();
    } else if (!recursive) {
      entry.disable_recursion_pending();
    }
  }

  for (const fs::path &path : removed) {
    if (!error) {
      fs::remove_all(path, error);
    }
  }

  return !error;
}

// Removes the copies Text Expander makes of each snippets file
// (IsSnippetFileFamily) from the report, in the file's own folder, when that
// folder is inside the copied settings.
inline bool ExcludeSnippetFileFamilies(
    const std::filesystem::path &settingsRoot,
    const std::filesystem::path &reportRoot,
    const std::vector<std::filesystem::path> &snippetFiles) {
  namespace fs = std::filesystem;

  std::error_code error;
  const fs::path root = fs::weakly_canonical(settingsRoot, error);
  if (error) {
    return false;
  }

  for (const fs::path &snippetFile : snippetFiles) {
    const fs::path parent = snippetFile.parent_path();
    fs::path folder = fs::weakly_canonical(parent, error);
    if (error) {
      if (IsUnreachableExternalError(error) &&
          !IsLexicallyInsideSettingsRoot(parent, settingsRoot)) {
        error.clear();
        continue;
      }
      return false;
    }

    fs::path relative = folder.lexically_relative(root);
    if (relative.empty() || relative.is_absolute() ||
        *relative.begin() == L"..") {
      continue;
    }

    const std::wstring base = snippetFile.stem().wstring();
    if (!RemoveFromReport(
            reportRoot / relative, false, [&base](const fs::path &path, bool) {
              return IsSnippetFileFamily(path.filename().wstring(), base);
            })) {
      return false;
    }
  }

  return true;
}

// Whether a report keeps a file or folder of the TextExpander folder, given
// relative to it. It keeps only the settings, the engine's diagnostics and the
// logs, so a snippets file of any name there, such as one that Move snippets
// database left behind, and its backups and temporary files, never get in.
inline bool IsKeptInReport(const std::wstring &relative, bool directory) {
  const auto is = [&relative](const wchar_t *name) {
    return _wcsicmp(relative.c_str(), name) == 0;
  };
  const auto isIn = [&relative](const wchar_t *folder) {
    const size_t length = wcslen(folder);
    return _wcsnicmp(relative.c_str(), folder, length) == 0 &&
           (relative.size() == length || relative[length] == L'\\');
  };

  return isIn(L"Logs") || isIn(L"Editor\\Logs") ||
         isIn(L"ModuleInterface\\Logs") ||
         (directory ? is(L"Editor") || is(L"ModuleInterface")
                    : is(L"settings.json") || is(L"diagnostics.txt"));
}

// The largest file the engine and the editor read: .NET's Array.MaxLength.
inline constexpr std::uint64_t MaxSnippetFileSize = 0x7FFFFFC7;

// "replacement" is the longest marker: each character can be six bytes as \uXXXX, plus quotes.
inline constexpr size_t MaxEncodedMarkerBytes = 2 + 6 * 11;

enum class PendingKey { None, Snippets, Entry };

inline constexpr bool IsJsonWhitespace(char ch) noexcept {
  return ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n';
}

inline constexpr char ToLowerAscii(char ch) noexcept {
  return (ch >= 'A' && ch <= 'Z') ? static_cast<char>(ch - 'A' + 'a') : ch;
}

inline constexpr int HexDigitValue(char ch) noexcept {
  if (ch >= '0' && ch <= '9') {
    return ch - '0';
  }
  if (ch >= 'a' && ch <= 'f') {
    return 10 + (ch - 'a');
  }
  if (ch >= 'A' && ch <= 'F') {
    return 10 + (ch - 'A');
  }
  return -1;
}

// Pure C++ decoder for short quoted JSON key names containing ASCII letters and
// \uXXXX escapes, avoiding WinRT JSON parsing overhead and tolerating arbitrary
// non-JSON bytes such as Windows paths ("\users\").
inline bool TryDecodeMarkerKey(std::string_view inner, std::string &decoded) {
  decoded.clear();
  for (size_t i = 0; i < inner.size(); ++i) {
    if (decoded.size() >= 11) {
      return false;
    }

    const unsigned char raw = static_cast<unsigned char>(inner[i]);
    if (raw == '\\') {
      if (i + 5 >= inner.size() || inner[i + 1] != 'u') {
        return false;
      }

      const int d0 = HexDigitValue(inner[i + 2]);
      const int d1 = HexDigitValue(inner[i + 3]);
      const int d2 = HexDigitValue(inner[i + 4]);
      const int d3 = HexDigitValue(inner[i + 5]);
      if (d0 < 0 || d1 < 0 || d2 < 0 || d3 < 0) {
        return false;
      }

      const unsigned int codeUnit =
          (static_cast<unsigned int>(d0) << 12) |
          (static_cast<unsigned int>(d1) << 8) |
          (static_cast<unsigned int>(d2) << 4) |
          static_cast<unsigned int>(d3);
      if (codeUnit > 0x7F) {
        return false;
      }

      const char ch = static_cast<char>(codeUnit);
      if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z'))) {
        return false;
      }

      decoded.push_back(ToLowerAscii(ch));
      i += 5;
    } else if ((raw >= 'a' && raw <= 'z') || (raw >= 'A' && raw <= 'Z')) {
      decoded.push_back(ToLowerAscii(static_cast<char>(raw)));
    } else {
      return false;
    }
  }

  return decoded == "snippets" || decoded == "trigger" ||
         decoded == "replacement";
}

// Decode only short escaped JSON property keys ("..."\s*:), not the surrounding
// file: snippets may have comments and trailing commas, and other report files
// need not be JSON.
inline void ObserveEscapedSnippetMarkers(std::string_view text, bool &snippets,
                                         bool &entry, PendingKey &pending) {
  if (text.find("\\u") == std::string_view::npos) {
    return;
  }

  std::string decoded;
  decoded.reserve(12);

  // Inspect each quote independently. A chunk may begin inside an unrelated
  // string, so treating its first quote as an opening must not hide a later one.
  for (size_t start = text.find('"');
       start != std::string_view::npos && !(snippets && entry);
       start = text.find('"', start + 1)) {
    bool unicodeEscape = false;
    for (size_t offset = 1;
         offset < MaxEncodedMarkerBytes && offset < text.size() - start;
         ++offset) {
      const unsigned char ch = static_cast<unsigned char>(text[start + offset]);
      if (ch == '\\') {
        if (offset + 5 >= text.size() - start ||
            text[start + offset + 1] != 'u') {
          break;
        }
        unicodeEscape = true;
        offset += 5;
      } else if (ch == '"') {
        if (unicodeEscape &&
            TryDecodeMarkerKey(text.substr(start + 1, offset - 1), decoded)) {
          const bool isSnippets = decoded == "snippets";
          if ((isSnippets && !snippets) || (!isSnippets && !entry)) {
            size_t after = start + offset + 1;
            while (after < text.size() && IsJsonWhitespace(text[after])) {
              ++after;
            }

            if (after == text.size()) {
              pending = isSnippets ? PendingKey::Snippets : PendingKey::Entry;
            } else if (text[after] == ':') {
              if (isSnippets) {
                snippets = true;
              } else {
                entry = true;
              }
            }
          }
        }
        break;
      } else if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z'))) {
        break;
      }
    }
  }
}

inline void ObserveLiteralKey(std::string_view lowerText,
                              std::string_view quotedKey, bool &found,
                              PendingKey &pending, PendingKey kind) {
  if (found) {
    return;
  }

  for (size_t pos = lowerText.find(quotedKey);
       pos != std::string_view::npos;
       pos = lowerText.find(quotedKey, pos + 1)) {
    size_t after = pos + quotedKey.size();
    while (after < lowerText.size() && IsJsonWhitespace(lowerText[after])) {
      ++after;
    }

    if (after == lowerText.size()) {
      pending = kind;
    } else if (lowerText[after] == ':') {
      found = true;
      return;
    }
  }
}

// Whether a file holds snippets: JSON property keys "snippets"\s*: plus
// "trigger"\s*: or "replacement"\s*:, in any case, including \uXXXX-escaped
// spellings. Requiring a trailing colon avoids false deletions of prose logs
// that merely mention those words. The editor keeps entries without a trigger
// too, and snippet files can have any name. Bytes are read a piece at a time,
// so a large log is never held in memory whole. A file that can't be read to
// the end, or is larger than the engine reads, counts.
inline bool HoldsSnippets(const std::filesystem::path &file) {
  std::error_code error;
  const std::uint64_t size = std::filesystem::file_size(file, error);
  if (error || size > MaxSnippetFileSize) {
    return true;
  }

  constexpr std::string_view snippetsKey = "\"snippets\"";
  constexpr std::string_view triggerKey = "\"trigger\"";
  constexpr std::string_view replacementKey = "\"replacement\"";
  std::ifstream stream(file, std::ios::binary);
  std::string chunk(64 * 1024, '\0');
  std::string text;
  std::string carry;
  std::uint64_t read = 0;
  bool snippets = false;
  bool entry = false;
  PendingKey pending = PendingKey::None;
  while (stream && !(snippets && entry)) {
    stream.read(chunk.data(), static_cast<std::streamsize>(chunk.size()));
    const size_t count = static_cast<size_t>(stream.gcount());
    if (count == 0) {
      break;
    }
    read += count;

    if (pending != PendingKey::None) {
      size_t index = 0;
      while (index < count && IsJsonWhitespace(chunk[index])) {
        ++index;
      }
      if (index < count) {
        if (chunk[index] == ':') {
          if (pending == PendingKey::Snippets) {
            snippets = true;
          } else {
            entry = true;
          }
        }
        pending = PendingKey::None;
      }
    }

    if (snippets && entry) {
      break;
    }

    text.assign(carry);
    text.append(chunk, 0, count);

    // Keep original bytes across reads and while decoding: folding an invalid
    // \U escape into \u would otherwise turn an unrelated string into a key.
    carry.assign(text, text.size() > MaxEncodedMarkerBytes - 1
                           ? text.size() - (MaxEncodedMarkerBytes - 1)
                           : 0,
                 std::string::npos);
    ObserveEscapedSnippetMarkers(text, snippets, entry, pending);

    if (!(snippets && entry)) {
      // The ordinary literal markers still use the byte-search fast path.
      for (char &ch : text) {
        ch = ToLowerAscii(ch);
      }

      ObserveLiteralKey(text, snippetsKey, snippets, pending,
                        PendingKey::Snippets);
      if (!entry) {
        ObserveLiteralKey(text, triggerKey, entry, pending, PendingKey::Entry);
        ObserveLiteralKey(text, replacementKey, entry, pending,
                          PendingKey::Entry);
      }
    }
  }

  return (snippets && entry) || read != size;
}

// Leaves the user's snippets out of a report: the snippets files and the copies
// Text Expander makes of them, wherever they are in the copied settings,
// everything in its TextExpander folder that IsKeptInReport doesn't keep, and
// any other file that HoldsSnippets. When alreadyExcludedIds is provided by a
// caller that passed the same IDs to CopyWithoutDirectoryLinks, only newly
// discovered file identities (if settings.json changed mid-run) are checked.
inline bool ExcludeConfiguredSnippetFile(
    const std::filesystem::path &settingsRoot,
    const std::filesystem::path &reportRoot,
    const std::vector<FileIdentity> *alreadyExcludedIds = nullptr) {
  std::vector<std::filesystem::path> snippetFiles;
  if (!ResolveSnippetFiles(settingsRoot, snippetFiles)) {
    return false;
  }

  std::vector<FileIdentity> currentIds;
  if (!CollectSnippetFileIdentities(settingsRoot, snippetFiles, currentIds)) {
    return false;
  }

  std::vector<FileIdentity> remainingIds;
  for (const FileIdentity &id : currentIds) {
    if (!alreadyExcludedIds ||
        std::find(alreadyExcludedIds->begin(), alreadyExcludedIds->end(), id) ==
            alreadyExcludedIds->end()) {
      remainingIds.push_back(id);
    }
  }

  if (!ExcludeCopiedSnippetIdentities(settingsRoot, reportRoot, remainingIds)) {
    return false;
  }

  // Move snippets database and Sync from another PC leave the file they used
  // where it was, and a report can't know every place one was kept or what it
  // was called, so the last step finds the rest by their content.
  const std::filesystem::path moduleFolder = reportRoot / L"TextExpander";
  return ExcludeSnippetFileFamilies(settingsRoot, reportRoot, snippetFiles) &&
         RemoveFromReport(moduleFolder, true,
                          [&moduleFolder](const std::filesystem::path &path,
                                          bool directory) {
                            return !IsKeptInReport(
                                path.lexically_relative(moduleFolder).wstring(),
                                directory);
                          }) &&
         RemoveFromReport(
             reportRoot, true,
             [](const std::filesystem::path &path, bool directory) {
               return !directory && HoldsSnippets(path);
             });
}
} // namespace TextExpanderPrivacy
