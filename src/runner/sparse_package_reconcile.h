// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include "module_registration.h"

// A module's sparse package gives its exe identity and Start entry. It must exist only while the module is
// effectively enabled (settings + GPO), so the Start entry disappears when the module is off or blocked.
enum class SparsePackageState
{
    Absent,
    Current, // registered with the same version as the msix next to PowerToys
    OtherVersion,
};

enum class SparsePackageAction
{
    None,
    Register,
    Remove,
};

constexpr SparsePackageAction decide_sparse_package_action(bool effectiveEnabled, SparsePackageState state)
{
    if (effectiveEnabled)
    {
        return state == SparsePackageState::Current ? SparsePackageAction::None : SparsePackageAction::Register;
    }
    return state == SparsePackageState::Absent ? SparsePackageAction::None : SparsePackageAction::Remove;
}

// Queues a per-user register/remove for a module with a sparse package. Returns immediately; the work runs on a
// background thread and failures are logged. effectiveEnabled must already have GPO applied.
void request_sparse_package_reconcile(const ModuleRegistration& registration, bool effectiveEnabled);
