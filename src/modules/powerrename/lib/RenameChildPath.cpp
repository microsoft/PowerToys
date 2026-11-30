// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#ifdef _WIN32
#include "pch.h"
#endif
#include "RenameChildPath.h"
#include <algorithm>
#include <limits>
#include <string>
#include <string_view>

namespace PowerRenameLib::ChildPaths
{
    namespace
    {
        constexpr bool IsSeparator(wchar_t ch) noexcept
        {
            return ch == L'\\' || ch == L'/';
        }

        bool HasEmbeddedNul(std::wstring_view text) noexcept
        {
            return text.find(L'\0') != std::wstring_view::npos;
        }

        bool IsRootLike(std::wstring_view parent) noexcept
        {
            // Root paths should retain their separator: C:\\ or \\\\server\\share\\.
            return (parent.size() == 3 && parent[1] == L':' && IsSeparator(parent[2])) ||
                   (parent.size() > 2 && IsSeparator(parent.front()) &&
                    IsSeparator(parent[1]) && IsSeparator(parent.back()));
        }

        bool HasTraversalComponent(std::wstring_view input) noexcept
        {
            size_t start = 0;
            while (start < input.size())
            {
                size_t end = start;
                while (end < input.size() && !IsSeparator(input[end]))
                {
                    ++end;
                }
                if (input.substr(start, end - start) == L"..")
                {
                    return true;
                }
                start = end + 1;
            }
            return false;
        }

        bool ContainsForbidden(wchar_t ch) noexcept
        {
            return ch == L'"' || ch == L'<' || ch == L'>' || ch == L'|' ||
                   ch == L'?' || ch == L'*' || ch < L' ';
        }

        bool ValidParent(std::wstring_view parent)
        {
            if (parent.empty() || HasEmbeddedNul(parent) || HasTraversalComponent(parent))
            {
                return false;
            }
            for (wchar_t ch : parent)
            {
                if (ContainsForbidden(ch))
                {
                    return false;
                }
            }
            return true;
        }
    }

    RebaseResult TryRebase(std::wstring_view child,
                            size_t oldParentPathLength,
                            std::wstring_view newParentPath,
                            std::wstring& result,
                            size_t maximumUnits)
    {
        if (oldParentPathLength == 0 || maximumUnits == 0 ||
            oldParentPathLength > maximumUnits || HasEmbeddedNul(child))
        {
            return RebaseResult::InvalidPrefix;
        }
        if (!ValidParent(newParentPath))
        {
            return RebaseResult::InvalidDestination;
        }
        if (child.size() <= oldParentPathLength ||
            !IsSeparator(child[oldParentPathLength]))
        {
            return RebaseResult::NotDescendant;
        }

        // Reject paths with traversal components to prevent a dependent item
        // from silently escaping the parent when the user renamed a folder.
        if (HasTraversalComponent(child.substr(oldParentPathLength)))
        {
            return RebaseResult::InvalidPrefix;
        }

        std::wstring_view suffix = child.substr(oldParentPathLength);
        if (IsRootLike(newParentPath) && IsSeparator(newParentPath.back()))
        {
            // Avoid doubling the root separator if the new parent is C:\\.
            suffix.remove_prefix(1);
        }
        if (newParentPath.size() > maximumUnits || suffix.size() > maximumUnits - newParentPath.size())
        {
            return RebaseResult::TooLong;
        }

        std::wstring proposed;
        proposed.reserve(newParentPath.size() + suffix.size());
        proposed.append(newParentPath);
        proposed.append(suffix);
        if (proposed == child)
        {
            return RebaseResult::NotDescendant;
        }
        result.swap(proposed);
        return RebaseResult::Rebased;
    }

    std::vector<ChildUpdate> Preflight(std::span<const ChildRecord> children,
                                       std::wstring_view newParentPath,
                                       size_t maximumUnits)
    {
        std::vector<ChildUpdate> output;
        output.reserve(children.size());
        for (size_t i = 0; i < children.size(); ++i)
        {
            const auto& child = children[i];
            ChildUpdate update;
            update.originalIndex = i;
            if (child.selected)
            {
                update.result = TryRebase(child.path, child.parentPrefixLength,
                                           newParentPath, update.proposedPath, maximumUnits);
            }
            output.push_back(std::move(update));
        }
        return output;
    }
}
