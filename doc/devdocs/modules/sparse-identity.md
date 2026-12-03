# Giving a module package identity

Use the shared sparse package `Microsoft.PowerToys.SparseApp`. The module's exe stays in `WinUI3Apps` on the shared runtime, so the installer grows by about 0 MB.

## What you get for free

| Piece | Where |
|---|---|
| Package build | `src/PackageIdentity/BuildSparsePackage.ps1` → `<Platform>\<Config>\PowerToysSparse.msix` |
| Signing | `PowerToysSparse.msix` entry in `.pipelines/ESRPSigning_core.json` |
| Install | `InstallPackageIdentityMSIXCA` registers it with `ExternalLocation=<INSTALLFOLDER>\WinUI3Apps` (per-user: add; per-machine: stage + provision for all users) |
| Uninstall | `UninstallPackageIdentityMSIXCA` (per-machine also removes the all-users provisioning) |
| Direct launch | `ManagedCommon.ModuleDirectLaunch` (see below) |

The package is only installed on Windows 11 (build 22000+). On Windows 10 the exe runs without identity and must still work.

## Recipe

1. **Add an `<Application>`** to `src/PackageIdentity/AppxManifest.xml`:

   ```xml
   <Application Id="PowerToys.MyModuleUI" Executable="PowerToys.MyModule.exe" EntryPoint="Windows.FullTrustApplication">
     <uap:VisualElements
       DisplayName="PowerToys.MyModule"
       Description="PowerToys My Module"
       BackgroundColor="transparent"
       Square150x150Logo="Images\Square150x150Logo.png"
       Square44x44Logo="Images\Square44x44Logo.png"
       AppListEntry="none">
     </uap:VisualElements>
   </Application>
   ```

   - `Executable` is relative to `WinUI3Apps`.
   - For a Start entry, drop `AppListEntry="none"`, set a real `DisplayName`, and add the module's logos under `src/PackageIdentity/Images/<Module>/`. Subfolders are packaged as-is.

2. **Bind the exe to the identity** with two embedded manifests, as `src/modules/AdvancedPaste/AdvancedPaste/AdvancedPaste.csproj` does:
   - `MyModule.dev.manifest` (publisher `CN=PowerToys Dev, ...`) is the default `ApplicationManifest`.
   - `MyModule.prod.manifest` (publisher `CN=Microsoft Corporation, ...`) is used when `$(CIBuild)` is `true`.
   - Both add `<msix xmlns="urn:schemas-microsoft-com:msix.v1" publisher="..." packageName="Microsoft.PowerToys.SparseApp" applicationId="PowerToys.MyModuleUI" />`.
   - WinUI apps also copy the `RearrangeXefVersioningAndWinAppSDKResourceGeneration` target, or CI versioning breaks the manifest.

3. **Optional: handle direct launches.** At the top of `Main`, before single-instance checks:

   ```csharp
   if (ModuleDirectLaunch.TryHandOff(args, "MyModule", enabledByPolicy, openSettings, isAlreadyRunning))
   {
       return;
   }
   ```

   It acts only when the runner didn't start the app (no runner PID as last argument):
   - module off → opens Settings and exits;
   - `LaunchAdministrator` on (default) → relaunches its own exe with `runas`; the embedded manifest keeps identity;
   - UAC declined → keeps running unelevated.

4. **Validate on Windows 11**, against exact names (not just "a package exists"):
   - `Get-AppxPackage -Name Microsoft.PowerToys.SparseApp` returns one package with `Status` `Ok`. Per-machine installs also appear in `Get-AppxProvisionedPackage -Online`.
   - The running process's image is under `<INSTALLFOLDER>\WinUI3Apps\` and its package family is `Microsoft.PowerToys.SparseApp_8wekyb3d8bbwe` (`src/PackageIdentity/Check-ProcessIdentity.ps1`).
   - For Start entries, `Get-StartApps` lists AppID `Microsoft.PowerToys.SparseApp_8wekyb3d8bbwe!PowerToys.MyModuleUI`.

Local registration and dev signing: [src/PackageIdentity/readme.md](../../../src/PackageIdentity/readme.md).
