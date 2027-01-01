#pragma once

#include <optional>
#include <string>
#include <vector>

namespace wsl_path
{
    // Installed distributions from the per-user WSL registry, default first. Reading them does not start WSL.
    std::vector<std::wstring> registered_distributions();

    bool start_stopped_distributions_enabled();

    // Resolves drive roots inside a distribution. Lookups are cached per drive; a stopped distribution
    // uses /mnt unless the setting allows starting it.
    class distribution_drive_roots
    {
    public:
        distribution_drive_roots(std::wstring distribution, bool start_if_stopped);
        std::optional<std::wstring> operator()(wchar_t drive);

    private:
        std::optional<std::wstring> query(wchar_t drive) const;

        std::wstring m_distribution;
        bool m_use_default = false;
        unsigned long m_timeout_ms = 5000;
        std::vector<std::pair<wchar_t, std::optional<std::wstring>>> m_cache;
    };
}
