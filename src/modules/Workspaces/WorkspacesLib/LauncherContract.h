#pragma once

#include <algorithm>
#include <optional>
#include <string>
#include <string_view>
#include <vector>

#include <WorkspacesLib/CliCommands.h>
#include <WorkspacesLib/LaunchSession.h>
#include <workspaces-common/GuidUtils.h>
#include <workspaces-common/InvokePoint.h>

namespace WorkspacesLauncherContract
{
    inline constexpr std::wstring_view EditorDraftPrefix = L"--editor-draft=";

    struct ParsedRequest
    {
        WorkspacesSession::Request request{};
        std::optional<std::wstring> draftToken{};
    };

    inline std::optional<ParsedRequest> ParseArguments(const std::vector<std::wstring>& arguments)
    {
        const auto draftOption = std::ranges::find_if(arguments, [](const auto& arg) { return arg.starts_with(L"--editor-draft"); });
        ParsedRequest parsed{};
        if (draftOption != arguments.end())
        {
            if (arguments.size() != 3 || draftOption != arguments.begin() + 2 || !draftOption->starts_with(EditorDraftPrefix) ||
                arguments[0].empty() || arguments[1] != std::to_wstring(static_cast<int>(InvokePoint::LaunchAndEdit)))
            {
                return std::nullopt;
            }
            parsed.request.id = arguments[0];
            parsed.request.invokePoint = InvokePoint::LaunchAndEdit;
            parsed.draftToken = draftOption->substr(EditorDraftPrefix.size());
            return parsed;
        }

        // Older callers can place the optional invocation point and "restarted" marker on either side of the ID.
        for (const auto& argument : arguments)
        {
            if (argument.size() == 36 || (argument.size() == 38 && argument.front() == L'{' && argument.back() == L'}'))
            {
                if (GuidFromString(argument.size() == 36 ? L"{" + argument + L"}" : argument))
                    parsed.request.id = argument;
            }
            else if (argument == L"0")
                parsed.request.invokePoint = InvokePoint::EditorButton;
            else if (argument == L"1")
                parsed.request.invokePoint = InvokePoint::Shortcut;
            else if (argument == L"2")
                parsed.request.invokePoint = InvokePoint::LaunchAndEdit;
        }

        if (parsed.request.id.empty())
            return std::nullopt;

        return parsed;
    }

    inline std::optional<WorkspacesData::WorkspacesProject> ReadEditorDraft(
        const std::wstring& workspaceId,
        const std::wstring& token,
        const std::wstring& tempBasePath = WorkspacesData::TempWorkspacesFile())
    {
        if (token.size() != 38 || token.front() != L'{' || token.back() != L'}')
            return std::nullopt;
        const auto guid = GuidFromString(token);
        if (!guid)
            return std::nullopt;
        const auto canonicalToken = GuidToString(*guid);
        if (CompareStringOrdinal(token.c_str(), -1, canonicalToken.c_str(), -1, TRUE) != CSTR_EQUAL)
            return std::nullopt;

        const auto contents = WorkspacesCli::ReadJson(tempBasePath + L"." + canonicalToken);
        auto project = contents ? WorkspacesData::WorkspacesProjectJSON::FromJson(*contents) : std::nullopt;
        if (!project || WorkspacesCli::NormalizeId(project->id) != WorkspacesCli::NormalizeId(workspaceId))
            return std::nullopt;
        return project;
    }

    inline int ExitCodeForResult(InvokePoint invokePoint, const WorkspacesSession::Result& result) noexcept
    {
        if (invokePoint == InvokePoint::LaunchAndEdit)
        {
            return result.CanRecapture() ? 0 : 1;
        }
        return 0;
    }

    inline int ExitCodeForSessionError(InvokePoint invokePoint, const WorkspacesSession::Error& error) noexcept
    {
        if (error.code == L"busy" || error.code == L"disabledByPolicy" || error.code == L"canceled")
        {
            // The editor only starts recapture after a successful Launch and edit.
            return invokePoint == InvokePoint::LaunchAndEdit ? error.exitCode : 0;
        }
        return 1;
    }
}
