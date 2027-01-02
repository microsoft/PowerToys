---
name: partner-center-release
description: Use Playwright to update the existing Microsoft PowerToys Partner Center Store draft with official GitHub release URLs for the per-user x64 and ARM64 EXEs and run package validation after Save all. Use when asked to refresh Win32 package links, save a PowerToys Store update, or check the draft. Never submits for certification.
license: Complete terms in LICENSE.txt
---

# Update the PowerToys Store draft

Use `gh`, PowerShell 7 and Playwright with an authorized Partner Center browser session.
For a check or preview, perform only steps 1-2. Only edit when asked to update the draft.
Never publish a GitHub release, create or delete packages, or submit to the Store.

## 1. Resolve both installers before editing

Use the requested official tag, or `latest` for the latest stable release. If the user
references a GitHub draft, pin its intended tag and wait for publication. Never substitute
the previous release, a preview, a machine installer, or an `untagged-` URL.

```powershell
$target = 'latest' # Or the requested tag, e.g. 'v0.103.3622'
$path = if ($target -eq 'latest') { 'latest' } elseif ($target -match '^v\d+\.\d+\.\d+(\.\d+)?$') { "tags/$target" } else { throw 'Invalid release tag' }
$release = gh api "repos/microsoft/PowerToys/releases/$path" | ConvertFrom-Json
if ($LASTEXITCODE -or !$release.published_at -or $release.draft -or $release.prerelease) { throw 'Not a published stable release' }
$tag = $release.tag_name
if ($tag -notmatch '^v(\d+\.\d+\.\d+)(\.\d+)?$' -or ($target -ne 'latest' -and $tag -cne $target)) { throw 'Unexpected tag' }
$tagVersion = $tag.Substring(1)
$candidates = if ($Matches[2]) { $tagVersion } else { $tagVersion, "$tagVersion.0" }
$versions = @($candidates | Where-Object {
    $release.assets.name -ccontains "PowerToysUserSetup-$_-x64.exe" -and
    $release.assets.name -ccontains "PowerToysUserSetup-$_-arm64.exe"
})
if ($versions.Count -ne 1) { throw "Missing or ambiguous installer pair for $tag" }
$version = $versions[0]
$urls = @{}
foreach ($arch in 'x64','arm64') {
    $name = "PowerToysUserSetup-$version-$arch.exe"
    $asset = @($release.assets | Where-Object name -CEQ $name)
    $url = "https://github.com/microsoft/PowerToys/releases/download/$tag/$name"
    if ($asset.Count -ne 1 -or $asset[0].state -ne 'uploaded' -or $asset[0].size -le 0 -or
        $asset[0].browser_download_url -cne $url) { throw "Missing or unexpected asset: $name" }
    $file = Invoke-WebRequest -Method Head -Uri $url -MaximumRedirection 5 -TimeoutSec 30
    if ($file.StatusCode -ne 200 -or [long]$file.BaseResponse.Content.Headers.ContentLength -ne $asset[0].size) {
        throw "Public download check failed: $name"
    }
    $urls[$arch] = $url
}
$urls | ConvertTo-Json
```

Keep the versioned GitHub URLs, not the expiring redirect destinations.

## 2. Inspect the existing draft with Playwright

Open [Partner Center](https://partner.microsoft.com/dashboard) in a separate tab.
Under **Apps and games**, select **Microsoft PowerToys** in the authorized publisher
account. Confirm **EXE or MSI app**, then open the existing draft's **Packages**
page. Stop if the product, account or draft is ambiguous. Keep session links,
account details and package IDs local to this run; never include them in artifacts.

Match the grid's package ID links by architecture, not row order. Inspect the page's
`packageSummaries?submissionId=draftsubmission` response body via Playwright network
tools. Keep the existing URLs and non-URL settings in memory. Require exactly two
rows in an editable draft: one x64 and one arm64. Match each ID to its summary,
verify EXE type and an existing `PowerToysUserSetup-` filename ending in the
corresponding `-x64.exe` or `-arm64.exe`, then map it to `$urls[$arch]`.

Stop on mismatched IDs, architectures, newer versions, unrelated pending edits or
ambiguous state. If an upload is in progress, check its outcome instead of restarting it.

## 3. Save each changed row

Click the exact package ID link. Confirm the `/packages/{id}/edit` path, checked
architecture and EXE radios, and original **Package URL**. Stop if anything changed
unexpectedly. Fill only the **Package URL** textbox and click **Save draft**.
Preserve switches, silent-mode checkbox, languages, return codes and all other fields.
Skip rows already at the target. After each save, check the `packageDetail` response
and return to Manage packages. HTTP 200 alone does not mean success: stop on
`ProcessFailed` or validation errors and report any rows already saved.

## 4. Save all and verify

Read the refreshed draft summary. Require both exact target URLs and unchanged
non-URL settings. If `PendingUpload`, click **Save all** once, even on a resumed run.
If both packages and the request are already `Processed`, do not save again.
Wait for upload completion, then reopen Manage packages and verify a fresh summary:
both URLs persisted, both `processingState` values and `requestState` are `Processed`,
and no validation errors are present. If still pending after five minutes, stop and
report pending rather than retrying the write. Do not click **Next** or **Submit**.

## 5. Run package validation for both architectures

Only after step 4 confirms a successful upload, wait for both validation statuses
to load. For each package ID in step 2, use a fresh Playwright accessibility
snapshot of the grid to match the exact ID link and architecture in the same row.
Skip rows already **Running**, queued or verified for this upload on a previous run.
Otherwise click that row's **Run again** link once using its snapshot reference,
even if the previous release shows **Completed**. Do not wait for x64 to finish
before starting ARM64.

Confirm each start via **Running** / **View status** or a new validation report.
If a start is unclear, report it instead of clicking again. Report the release
tag and validation status by architecture.
Only claim a pass after checking **View report**; upload success is not validation.
