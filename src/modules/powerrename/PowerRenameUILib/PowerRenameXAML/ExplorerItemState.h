// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include "PowerRenameInterfaces.h"
#include <stdexcept>
#include <string>

// Require an explicit mapping for every declared status.
#pragma warning(push)
#pragma warning(error : 4061 4062)

inline std::wstring PowerRenameItemRenameStatusToString(
	PowerRenameItemRenameStatus status, bool hasRenameCandidate)
{
	switch (status)
	{
		case PowerRenameItemRenameStatus::Init:
		case PowerRenameItemRenameStatus::ItemNameAlreadyExists:
		{
			return L"Normal";
		}
		case PowerRenameItemRenameStatus::ShouldRename:
		{
			// ShouldRename also covers unchanged names with no candidate.
			return hasRenameCandidate ? L"Highlight" : L"Normal";
		}
		case PowerRenameItemRenameStatus::ItemNameInvalidChar:
		case PowerRenameItemRenameStatus::ItemNameTooLong:
		case PowerRenameItemRenameStatus::ItemUnavailable:
		{
			return L"Error";
		}
	}

	throw std::invalid_argument(
		"Unknown PowerRename item rename status: " + std::to_string(static_cast<int>(status)));
}

#pragma warning(pop)
