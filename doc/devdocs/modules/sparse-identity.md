# Giving a module package identity

Two options. Both keep the module's exe in `WinUI3Apps` on the shared runtime, so the installer grows by about 0 MB. Both are Windows 11 only (build 22000+); on Windows 10 the exe runs without identity and must still work.

| Need | Use |
|---|---|
| Identity only (Windows AI APIs, notifications, no Start entry) | Shared package `Microsoft.PowerToys.SparseApp` |
| A Start entry that exists only while the module is enabled and not blocked by GPO | A per-module package `Microsoft.PowerToys.<Module>` |

## Option A: shared `SparseApp`

1. Add an `<Application>` with `AppListEntry="none"` to `src/PackageIdentity/AppxManifest.xml`. `Executable` is relative to `WinUI3Apps`.
2. Bind the exe with embedded manifests (`packageName="Microsoft.PowerToys.SparseApp"`); see [Embedded manifests](#embedded-manifests).

Build, ESRP signing, install (`InstallPackageIdentityMSIXCA`) and uninstall (`UninstallPackageIdentityMSIXCA`) already exist.

## Option B: per-module package

The runner owns registration. The installer never registers module packages.

| Step | What to add |
|---|---|
| Manifest | `src/modules/<Module>/.../AppxManifest.xml` with Identity `Microsoft.PowerToys.<Module>` (Microsoft publisher, `Version="0.0.1.0"`; the build stamps `Version.props`), `uap10:AllowExternalContent`, `runFullTrust` and `unvirtualizedResources`, and one visible `<Application>`. |
| Logos | `Logo` and `VisualElements` paths resolve against `WinUI3Apps` (the external location), not the msix. Point them at files the installer puts under `WinUI3Apps` at a module-unique path such as `Assets\<Module>\`; `WinUI3Apps\Images\` would collide between modules. There is no `resources.pri`, so name the literal file (for example `Square44x44Logo.scale-200.png`). With identity the taskbar shows `Square44x44Logo` instead of the exe icon, so it must be the module's real icon, not a WinUI template placeholder. |
| Build | In the module csproj: `<ModuleSparsePackageManifest>$(MSBuildThisFileDirectory)AppxManifest.xml</ModuleSparsePackageManifest>` and `<Import Project="$(RepoRoot)src\PackageIdentity\ModuleSparsePackage.targets" />`. Output: `<Platform>\<Config>\SparsePackages\<Module>.msix`. |
| Installer | Install the msix to `<INSTALLFOLDER>\SparsePackages\<Module>.msix`: a component under `<DirectoryRef Id="SparsePackagesFolder">` (defined in `Product.wxs`) plus a `ComponentRef` in the module's component group. The `WinUI3Apps` harvest doesn't pick it up. |
| Signing | An explicit entry `"SparsePackages\\<Module>.msix"` in `.pipelines/ESRPSigning_core.json`. ESRP rejects wildcards in folder segments. |
| Runner catalog | In `src/runner/main.cpp` `knownModules[]`, add `L"Microsoft.PowerToys.<Module>", L"SparsePackages\\<Module>.msix"` after the GPO function. |
| Exe | Embedded manifests with `packageName="Microsoft.PowerToys.<Module>"`; see below. |

Runtime behaviour (`src/runner/sparse_package_reconcile.*`):

- Desired state is the effective enabled state: settings, then GPO.
- Reconciled at runner start and on every enable/disable, on a background thread.
- Runner shutdown drops queued requests and joins the worker after any in-flight reconcile finishes.
- Enabled → registers per user with `ExternalLocation=<INSTALLFOLDER>\WinUI3Apps`, re-registering when the installed version differs from the shipped msix.
- Disabled, or GPO forced off → removed for the current user, so the Start entry disappears.
- Uninstall: the deferred `UninstallModuleSparsePackagesCA` removes every package named by `SparsePackages\*.msix` (per-machine: all users, falling back to current-user removal if all-user enumeration fails; per-user: current user).

Matches are by exact package name. Never match on a `Microsoft.PowerToys.` prefix: context-menu packages share it.

## Embedded manifests

As `src/modules/AdvancedPaste/AdvancedPaste/AdvancedPaste.csproj` does:

- `MyModule.dev.manifest` (publisher `CN=PowerToys Dev, ...`) is the default `ApplicationManifest`.
- `MyModule.prod.manifest` (publisher `CN=Microsoft Corporation, ...`) is used when `$(CIBuild)` is `true`.
- Both contain `<msix xmlns="urn:schemas-microsoft-com:msix.v1" publisher="..." packageName="<package>" applicationId="<Application Id>" />`.
- WinUI apps also copy the `RearrangeXefVersioningAndWinAppSDKResourceGeneration` target, or CI versioning breaks the manifest.

## Direct launches (optional)

At the top of `Main`, before single-instance checks:

```csharp
if (ModuleDirectLaunch.TryHandOff(args, "MyModule", enabledByPolicy, openSettings, isAlreadyRunning))
{
    return;
}
```

It acts only when the runner didn't start the app (no runner PID as the last argument):

- module off → opens Settings and exits;
- `LaunchAdministrator` on (default) → relaunches its own exe with `runas`; the embedded manifest keeps identity;
- UAC declined → keeps running unelevated.

## Validate on Windows 11

Check exact names, not just "a package exists":

- `Get-AppxPackage -Name <package>` returns one package with `Status` `Ok`. `SparseApp` per-machine installs also appear in `Get-AppxProvisionedPackage -Online`.
- The process image is under `<INSTALLFOLDER>\WinUI3Apps\` and its package family is `<package>_8wekyb3d8bbwe` (`src/PackageIdentity/Check-ProcessIdentity.ps1`).
- Option B: `Get-StartApps` lists `<package>_8wekyb3d8bbwe!<Application Id>` only while the module is enabled, and not when GPO disables it.

Local registration and dev signing: [src/PackageIdentity/readme.md](../../../src/PackageIdentity/readme.md).
