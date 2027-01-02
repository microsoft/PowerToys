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

// Only the process that becomes the runner may reconcile. main() applies general settings before deciding to
// restart elevated/non-elevated, and that short-lived launcher must not start the PackageManager worker.
// Disabling drops queued requests and joins the worker, waiting for any in-flight reconcile to finish.
void set_sparse_package_reconcile_allowed(bool allowed);

#ifdef UNIT_TEST
bool sparse_package_reconcile_worker_joinable();
#endif

// Queues a per-user register/remove for a module with a sparse package. Returns immediately; the work runs on a
// background thread and failures are logged. effectiveEnabled must already have GPO applied.
// Returns false when nothing was queued (reconcile not allowed yet, no sparse package, or not Windows 11).
bool request_sparse_package_reconcile(const ModuleRegistration& registration, bool effectiveEnabled);
