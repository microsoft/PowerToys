#pragma once

#include <common/utils/json.h>
#include <common/utils/gpo.h>
#include <functional>
#include <optional>
#include <string>
#include <utility>

class CSettings
{
public:
    CSettings();
    CSettings(const std::wstring& generalJsonPath, const std::wstring& moduleFolderPath);

    inline bool GetEnabled()
    {
        auto gpoSetting = powertoys_gpo::getConfiguredPowerRenameEnabledValue();
        if (gpoSetting == powertoys_gpo::gpo_rule_configured_enabled)
            return true;
        if (gpoSetting == powertoys_gpo::gpo_rule_configured_disabled)
            return false;
        Reload();
        RefreshEnabledState();
        return settings.enabled;
    }

    inline bool GetShowIconOnMenu() const
    {
        return settings.showIconOnMenu;
    }

    inline void SetShowIconOnMenu(bool show)
    {
        settings.showIconOnMenu = show;
    }

    inline bool GetExtendedContextMenuOnly() const
    {
        return settings.extendedContextMenuOnly;
    }

    inline void SetExtendedContextMenuOnly(bool extendedOnly)
    {
        settings.extendedContextMenuOnly = extendedOnly;
    }

    inline bool GetPersistState() const
    {
        return settings.persistState;
    }

    inline void SetPersistState(bool persistState)
    {
        settings.persistState = persistState;
    }

    inline bool GetUseBoostLib() const
    {
        return settings.useBoostLib;
    }

    inline void SetUseBoostLib(bool useBoostLib)
    {
        settings.useBoostLib = useBoostLib;
    }

    inline bool GetMRUEnabled() const
    {
        return settings.MRUEnabled;
    }

    inline void SetMRUEnabled(bool MRUEnabled)
    {
        settings.MRUEnabled = MRUEnabled;
    }

    inline unsigned int GetMaxMRUSize() const
    {
        return settings.maxMRUSize;
    }

    inline void SetMaxMRUSize(unsigned int maxMRUSize)
    {
        settings.maxMRUSize = maxMRUSize;
    }

    inline unsigned int GetFlags() const
    {
        if (!flagsLoaded)
        {
            ReadFlags();
        }
        return settings.flags;
    }

    inline std::optional<unsigned int> GetPersistedFlags() const
    {
        if (!flagsLoaded)
        {
            ReadFlags();
        }
        if (!hasPersistedFlags)
        {
            return std::nullopt;
        }
        return settings.flags;
    }

    inline void SetFlags(unsigned int flags)
    {
        settings.flags = flags;
        flagsLoaded = true;
        hasPersistedFlags = true;
        WriteFlags();
    }

    void Save();
    void Load();

private:
    struct Settings
    {
        bool enabled{ true };
        bool showIconOnMenu{ true };
        bool extendedContextMenuOnly{ false }; // Disabled by default.
        bool persistState{ true };
        bool useBoostLib{ false }; // Disabled by default.
        bool MRUEnabled{ true };
        unsigned int maxMRUSize{ 10 };
        mutable unsigned int flags{ 0 };
    };

    void Reload();
    void RefreshEnabledState();
    void MigrateFromRegistry();
    void ParseJson();

    void ReadFlags() const;
    void WriteFlags();

    Settings settings;
    mutable bool flagsLoaded{ false };
    mutable bool hasPersistedFlags{ false };
    std::wstring generalJsonFilePath;
    std::wstring moduleJsonFilePath;
    std::wstring UIFlagsFilePath;
    FILETIME lastLoadedTime{};
    FILETIME lastLoadedGeneralSettingsTime{};
};

CSettings& CSettingsInstance();

struct WindowRect
{
    int x{};
    int y{};
    int width{};
    int height{};
};

WindowRect CalculateCenteredWindowRect(int widthDip, int heightDip, unsigned int targetDpi, int workAreaX, int workAreaY, int workAreaWidth, int workAreaHeight) noexcept;
std::pair<int, int> PhysicalPixelsToDips(int widthPx, int heightPx, unsigned int windowDpi) noexcept;

struct PowerRenameUIFlagState
{
    bool caseSensitive{ false };
    bool matchAllOccurrences{ false };
    bool useRegularExpressions{ false };
    bool enumerateItems{ false };
    bool randomizeItems{ false };
    bool includeFiles{ true };
    bool includeFolders{ true };
    bool includeSubfolders{ true };
    int renamePartsIndex{ 0 };
    bool uppercase{ false };
    bool lowercase{ false };
    bool titleCase{ false };
    bool capitalized{ false };
    bool sentenceCase{ false };
    int fileTimePartsIndex{ 0 };
    int metadataSourceIndex{ 0 };
};

unsigned int ResolveInitialUIFlags(bool persistState, std::optional<unsigned int> persistedFlags) noexcept;
PowerRenameUIFlagState FlagsToUIState(unsigned int flags) noexcept;

class LastRunSettings
{
public:
    // Stored in 96-DPI device-independent pixels (DIPs).
    static constexpr inline int DEFAULT_WINDOW_WIDTH = 1400;
    static constexpr inline int DEFAULT_WINDOW_HEIGHT = 800;

    LastRunSettings();
    explicit LastRunSettings(const std::wstring& settingsFilePath);

    inline std::tuple<int, int> GetLastWindowSize() const
    {
        return std::make_tuple(lastWindowWidth, lastWindowHeight);
    }

    inline void UpdateLastWindowSize(const int width, const int height)
    {
        lastWindowWidth = std::max(width, DEFAULT_WINDOW_WIDTH);
        lastWindowHeight = std::max(height, DEFAULT_WINDOW_HEIGHT);
        Save();
    }

    inline const std::wstring& GetSearchText() const
    {
        return searchText;
    }

    inline void SetSearchText(const std::wstring& text)
    {
        searchText = text;
        Save();
    }

    inline const std::wstring& GetReplaceText() const
    {
        return replaceText;
    }

    inline void SetReplaceText(const std::wstring& text)
    {
        replaceText = text;
        Save();
    }

    void Load();
    void Save();

private:
    std::wstring lastRunSettingsFilePath{};
    int lastWindowWidth{ DEFAULT_WINDOW_WIDTH };
    int lastWindowHeight{ DEFAULT_WINDOW_HEIGHT };

    std::wstring searchText{};
    std::wstring replaceText{};
};

LastRunSettings& LastRunSettingsInstance();

bool PersistPowerRenameSettings(
    CSettings& settings,
    LastRunSettings& lastRunSettings,
    unsigned int flags,
    const std::wstring& searchTerm,
    const std::wstring& replaceTerm,
    const std::function<void(const wchar_t*)>& addSearchMRU,
    const std::function<void(const wchar_t*)>& addReplaceMRU);
