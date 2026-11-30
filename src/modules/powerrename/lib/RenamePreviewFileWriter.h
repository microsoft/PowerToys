// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.
#pragma once

#include <cstddef>
#include <string_view>
#include <string>

namespace PowerRenameLib::PreviewExport
{
    enum class WriteResult
    {
        Success,
        InvalidDestination,
        TooLarge,
        CannotCreateTemporaryFile,
        CannotWrite,
        CannotCommit,
    };

    // Extract the destination's directory, retaining the trailing separator
    // of a drive root (C:\\) so temporary files stay on the target volume.
    [[nodiscard]] std::wstring ParentDirectory(std::wstring_view path);

    // Must be called only after a user explicitly selects a destination.
    // Writes to a new temporary file beside the destination and replaces the
    // selected output only after all bytes have been written and flushed.
    // This never renames any of the PowerRename inputs.
    [[nodiscard]] WriteResult WriteToSelectedPath(std::wstring_view path,
                                                    std::string_view content) noexcept;
}
