# PowerScripts

Write a script once and expose it to compatible PowerToys modules through
`PowerScripts.Host.exe`. PowerScripts supplies discovery, validation, trust, and
execution, not a standalone product launcher. This branch includes Advanced Paste, Keyboard Manager,
Command Palette and File Explorer Add-ons consumers. New adapters follow the
[consumer onboarding guide](CONSUMER-INTEGRATION.md#register-a-new-consumer).
Runner owns module enablement; a new installation defaults off.

Advanced Paste has one PowerScripts master toggle. When enabled, its paste window automatically
shows all scripts compatible with the current clipboard, such as text-input scripts for copied
text. There is no AP-specific script configuration or saved selection list. No-input scripts
are excluded, and parameters are collected inside the paste window when needed.
Consumers that need saved assignments own their binding UI and persist script IDs, not catalogue
copies. There is no shared per-consumer configuration picker in this version.
See the [consumer onboarding guide](CONSUMER-INTEGRATION.md#automatic-discovery-or-saved-bindings).

Command Palette finds compatible scripts directly from its main search using a PowerScripts
results section, with Load more for additional matches. The **PowerScripts** entry also lets you
browse and filter the full catalogue. Both entry points offer scripts with
no primary input and either no output or a text result. Explicitly activate a script with no declared
parameters to start it and open its results page in one action. Scripts declaring parameters open
a form; fill it and choose **Run**. Browsing or filtering the list never runs scripts. Refresh is
available in the actions menu, with a retry action for discovery failures. Text results appear above
any parameter controls on the same results page, alongside status and diagnostics. The page provides
**Stop** while running and supports an explicit rerun after completion; an empty text result is
successful. Optional parameters may be omitted, while explicit
empty strings, zero, and false retain their JSON types. Auxiliary file parameters accept existing
Windows file paths. Searching and loading more results never run scripts. Cancelling a search
does not stop a script that you have explicitly started.
Every run retains the Host's normal trust checks. The adapter uses the shared Host with the
`command-palette` consumer ID; it does not add primary
file/media input, output-file saving, or clipboard handling. See the
[Command Palette integration](CONSUMER-INTEGRATION.md#command-palette).

Open **Settings > PowerScripts > Edit scripts** to manage PowerScripts in a
standalone WinUI 3 window. **My scripts** contains the library, creation flow, descriptor details,
and per-script review. **Activity** contains attributed execution history, refresh, and safe history
clearing. PowerToys Settings owns enablement, the scripts folder, Windows/Linux runtime and sandbox
controls. The app owns AI agent skill setup and integration switches in **Consumer modules**, shows
effective configuration with a compact Settings button, and refreshes configuration when reactivated.
The editor uses the existing Host and storage; moving the UI does not migrate scripts, trust, or bindings.

Integration switches for Advanced Paste, Keyboard Manager, Command Palette, and File Explorer live in
**PowerScripts app > Consumer modules**.
The shared Host enforces them for discovery and execution, retaining existing bindings when disabled.
Advanced Paste's legacy preference is preserved; Keyboard Manager and Command Palette default on,
and File Explorer defaults off.
Group Policy can manage the module and each integration without replacing saved preferences. A disabled PowerScripts
module or a policy-disabled parent utility always wins over a consumer enable policy.
See [central settings and policy precedence](CONSUMER-INTEGRATION.md#central-integration-settings-and-group-policy).

## AI agent skills

The script details/settings page's **Copy AI setup instructions** action copies a
prompt containing the installed location of the complete
[`powertoys-powerscripts` skill](AgentSkills/powertoys-powerscripts/SKILL.md). Paste it into your
AI agent's chat to have the agent read the instructions, set up the complete skill in its supported
location, preserve existing customizations, and verify discovery.

Install the agent separately. PowerToys only copies text to the clipboard: it does not select a
destination, install skills, track owned copies, or update them automatically. Previously installed
skills and the old `PowerScripts\agent-skills.json` state file are left untouched and no longer
managed. A skill is not an MCP server, an execution permission, a trust approval, or a hotkey binding.
Remote, cloud and WSL agents
need separate setup. The portable skill uses existing Host commands to scaffold and validate scripts
after planning the consumer, input/output contract, typed parameters, runtime/environment,
dependencies and failure behavior. It documents Advanced Paste, Keyboard Manager, Command Palette,
and File Explorer integration capabilities; a profile does not mean that integration is enabled.
Python guidance distinguishes Windows, the user's WSL distribution, and managed Linux containers,
including environment-specific APIs, dependencies and paths. Keyboard Manager instructions are
optional hotkey handoff guidance, not a separate skill or a prerequisite for other consumers.
No KBM configuration API or direct JSON editing is introduced. It cannot promise host VPN changes
work under sandboxing. Integration contributors must update the
[consumer profiles](AgentSkills/powertoys-powerscripts/references/consumers.md)
when adding/changing adapters.

The main skill is a short workflow with task-specific references. Agents load only relevant
consumer/runtime guidance; inline media syntax and code examples are separate optional references.

After a PowerToys update, copy the setup instructions again to ask the agent to compare the new
bundle with its installed copy. Reload or start a fresh agent session after changing skills.
Discovery does not guarantee selection; explicitly request the skill when needed, for example
"Use the powertoys-powerscripts skill to create a script for this task."
Existing conversations may retain old instructions.

Keep `AgentSkills\powertoys-powerscripts\bundle.json` at `0.1.0` throughout review of the
initial feature. Do not bump it for edits before the feature is merged. For subsequent
updates to a shipped bundle, change the version with the content. The Host build/publish
includes the bundle under `AgentSkill`, covered by the
existing recursive PowerScripts installer payload. Settings builds also copy it locally for
development. No consumer discovery/execution JSON contracts or script/trust/binding formats change.

## Packages and discovery

A package contains a script and its required sibling descriptor:
`script.ps1` + `script.ps1.tool.json`, or `script.py` + `script.py.tool.json`.
The default root is `%LOCALAPPDATA%\Microsoft\PowerToys\PowerScripts\scripts`;
override it with `--root` or `POWERSCRIPTS_ROOT`.
Discovery scans that root and its immediate subfolders. Bare helper scripts are
not actions. Inline metadata and source/function introspection are not supported.

Approval covers the entry script and its descriptor, not modules or libraries the
entry imports at run time. Editing an imported helper alone does not trigger a new
consent prompt. Keep code that must be reapproved on change in the entry script.

The descriptor uses the MCP Tool shape, with a deliberately constrained
PowerScripts JSON Schema profile. Both `inputSchema` and `outputSchema` are
mandatory here, even though MCP itself makes output schemas optional.
The runtime is inferred from `.ps1` or `.py`.

```json
{
  "name": "describe-files",
  "title": "Describe files",
  "description": "Read selected text files with typed options.",
  "inputSchema": {
    "type": "object",
    "additionalProperties": false,
    "properties": {
      "files": {
        "type": "array",
        "minItems": 1,
        "items": {
          "type": "string",
          "x-powerscript": { "extensions": [".txt", ".md"] }
        }
      },
      "parameters": {
        "type": "object",
        "additionalProperties": false,
        "properties": {
          "count": { "type": "integer", "minimum": 1, "default": 2 },
          "enabled": { "type": "boolean", "default": false },
          "mode": { "type": "string", "enum": ["short", "long"], "default": "short" }
        }
      }
    },
    "required": ["files"]
  },
  "outputSchema": {
    "type": "object",
    "additionalProperties": false,
    "properties": { "text": { "type": "string" } },
    "required": ["text"]
  },
  "x-powerscript": { "capabilities": ["fileRead"] }
}
```

### Schema profile

Each envelope is a closed object (`additionalProperties: false`) with at most
one required primary field: `text` (string), `files` (array of path strings),
`image`, or `audio` (inline media objects or explicitly declared arrays).
No primary field means no primary input/output. An empty closed output object
declares no result. Only input may also contain a `parameters` object.

Named options belong in `inputSchema.properties.parameters.properties`.
Supported option types are string, 32-bit integer, and boolean. String `enum`
provides choices; `format: "file-path"` identifies an auxiliary
file, not primary file input. Options support `title`, `description`, `default`,
their object's `required`, integer `minimum`/`maximum`, and string
`minLength`/`maxLength`/`pattern`. Required means presence; use `minLength` to
reject empty strings. Consumers supply Windows paths; file parameters must name
existing files. Named options cannot shadow the active primary argument.

File arrays use standard `minItems` and `maxItems`. **Omitted `maxItems` is
unbounded; `maxItems: 0` permits only an empty array.**
Their string items may carry `x-powerscript.extensions`, such as `[".wav",".mp3"]`.
Omitted extensions or `["*"]` accept all extensions. Scalar file parameters
use the same annotation. Extension matching is case-insensitive; it does not
validate file contents or grant filesystem permissions.
The Host enforces schema constraints on input and output, not just discovery.

### Inline image and audio

Media objects require `mimeType` and `data`. The MIME field is a string enum
listing formats the script accepts; `data` is a string with
`contentEncoding: "base64"`. Both input and output use the same representation:

```json
{
  "type": "object",
  "additionalProperties": false,
  "properties": {
    "image": {
      "type": "object",
      "additionalProperties": false,
      "properties": {
        "mimeType": { "type": "string", "enum": ["image/png", "image/jpeg"] },
        "data": { "type": "string", "contentEncoding": "base64", "minLength": 1 }
      },
      "required": ["mimeType", "data"]
    }
  },
  "required": ["image"]
}
```

The corresponding request/result is
`{"image":{"mimeType":"image/png","data":"<base64 PNG bytes>"}}`.
Audio uses the primary field `audio` and an audio MIME enum.
Optional `contentMediaType` on `data` is supported when the enum names exactly
that one MIME type. These are JSON Schema objects/strings, not new primitive types.

| Category | Supported MIME types |
| --- | --- |
| Image | `image/png`, `image/jpeg`, `image/webp` (static images only) |
| Audio | `audio/wav`, `audio/mpeg` (MP3), `audio/flac` |

For collections, wrap the media item schema in
`{"type":"array","minItems":1,"maxItems":2,"items":{...}}` under the same primary
field. Array shape is preserved even for one item. Omitted `maxItems` permits up
to the global 64-item limit. Each item may use any of the declared MIME types.
Limits apply separately to input and output: **16 MiB decoded per item, 32 MiB
decoded total, at most 64 items**, with a bounded JSON media envelope.
Base64 must be nonempty and contain no whitespace. The Host checks the MIME enum,
base64, format headers, and PNG/WebP animation markers; it does not fully decode
codecs or guarantee that arbitrary media is safe to render. Scripts/consumers
must handle decoding errors. No transcoding or codec installation occurs.
Animated images, SVG, multipage images, video, and large assets remain file-based.
For video scripts, use `files` with `.mp4`, `.webm`, `.mov`, or `.mkv` filters.
There is no document category or streaming transport.

Consumers normalize their source: a clipboard bitmap, capture, or selected image
file can supply image bytes. A file path is not a valid `image.data` value.
Consumer adapters own reading/encoding and any explicit format conversion.
The shared .NET client accepts raw bytes through `PowerScriptMediaItem` and
`PowerScriptMedia`; it base64-encodes only at the JSON boundary.
`PowerScriptInfo.InputSchema`/`OutputSchema` expose MIME choices and scalar/array
shape. Integrations choose compatible contracts; adding media to the shared
engine does not automatically add media pickers or clipboard handling to them.

This is not a complete JSON Schema implementation. Supported node types are
object, array, string, integer, and boolean; arbitrary nested option objects,
number/null types, unions, references, and schema composition are not supported.
Unsupported schema keywords and formats fail explicitly instead of being
silently treated as enforced. Regular-expression matching has a bounded timeout.
Defaults retain JSON types. Missing parameter bags are treated as empty bags,
so declared defaults and required options apply consistently.

Root `x-powerscript` is optional and contains only `capabilities`,
`publisher`, `version`, `source`, and `icon`. Capabilities describe intent, not
permissions. Each consumer module owns script selection and applicability.
Consent metadata is single-line: the ID, title and publisher may each use up to
128 UTF-16 code units, the source 256, and the complete comma-separated capability
list 384. Control, formatting and line-separator characters are not accepted.
Invalid descriptors cannot run; consent never hides part of a capability list.
Icons are package-relative ICO files, at most 1 MiB, with no traversal,
absolute/URL paths, or symlink/junction escapes.
There are no runtime, function, I/O, file-filter, or MXC fields at the root.

## Script execution

Python runs directly from its first top-level statement:

```python
import json
import sys

request = json.load(sys.stdin)
options = request["parameters"]
print("\n".join(request["files"][:options["count"]]))
```

There is no named entry function, import wrapper, or keyword-argument runner.
Input is one UTF-8 JSON object with the declared `text`, `files`, `image`, or `audio`, plus typed
`parameters`. Python receives real booleans and integers.

PowerShell uses ordinary `param(...)`: `$Text`, `$Files`, `$Image`, or `$Audio` for primary data,
plus named options. The Host uses JSON and native splatting to preserve booleans,
empty strings, and complete path arrays in PowerShell 7 and Windows PowerShell 5.1.
`POWERSCRIPTS_FILES` also contains the newline-separated selection.
Profiles are disabled and execution policy Bypass applies only to that process.
Set `[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)` in scripts.

| Declared output | Script stdout | Host `transform` result |
| --- | --- | --- |
| No primary field | Diagnostics only | `{}` |
| Required `text` string | Literal text | `{"text":"..."}` |
| Required `files` array | `{"files":["absolute path"]}` | The validated object |
| Required `image` or `audio` | A JSON object with the declared media primary | The validated object |

These rules are identical for Python, PowerShell, and explicit recipes. Text is
never guessed to be a file path. For file output, stdout must contain only the
result JSON; send diagnostics to stderr. A single file remains an array.
Use temporary workspace files for output, not the installed package.
Consumers own presentation and result lifetime, including deferred clipboard reads.
Inline images/audio use media objects; video and large assets use files.
Inline markup is text.

Optional `x-execute` selects an explicit PowerShell (`powershell`, `pwsh`) or Python
(`python`, `python3`) invocation. Its last token must name the descriptor's own entry.
PowerShell accepts `-NoProfile`, `-NonInteractive`, `-ExecutionPolicy Bypass`, and
`-File`; Python accepts `-I`, `-B`, and `-u`. Other commands, inline code, and
alternate entry files are not supported. With `stdin: "json"`, the whole schema-shaped
request goes to stdin. Inline media requires this JSON transport.
Otherwise, named options use `argMap` or `--name`,
primary text uses the mapped `text` flag or `--text`, and files are positional.
`exitCodes` supplies nonzero-exit descriptions. The interpreter must match the
entry's extension. Python recipes use the selected Windows or Linux environment
and cannot run while Python is disabled.

## Settings and templates

In **My scripts**, **Create Script** opens the creation page directly. Choose PowerShell, Python
or **PowerToys CLI calling** in the runtime selector. CLI creation offers module/action selectors
and fixed, primary-input or runtime-question argument sources; see [CLI templates](CLI-TEMPLATES.md).
Existing data-only restricted-operation packages remain supported, but have no duplicate creation
entry. The Script details command bar includes **Run** for an installed script.

The creation page generates editable packages for all 50 PowerShell/Python runtime/input/output
combinations. Creation never runs code, grants trust, or changes isolation.
General PowerShell and Python templates use only the selected primary input and output.
For file input you can also set extension filters and file counts. To add named options to an
existing script, edit its descriptor and implementation; see the schema documentation above.
The form's maximum-file value 0 means unlimited and generates an *omitted*
`maxItems`; it is not serialized as `maxItems: 0`.
The CLI equivalent is `template create --configure`, reading creation options
such as `{"projectName":"My script","runtime":"python","input":"files","output":"text"}`.
`template list` includes six educational templates, including image/audio round trips
and file-backed video inspection, together with the built-in PowerToys operation templates.
`template create <id>` instantiates either kind.
Each educational selection generates a runnable example and a README explaining its task:

| Input | No result | Text result | File result | Image result | Audio result |
|---|---|---|---|---|---|
| Nothing | Greeting diagnostic | Greeting | UTF-8 greeting file | Greeting fingerprint PNG | Greeting tone WAV |
| Text | Inspect text | Uppercase text | UTF-8 text file | Text fingerprint PNG | Text-derived tone WAV |
| Files | Inspect selection | Name/size report | UTF-8 name/size report | Selection-metadata fingerprint PNG | Selection-metadata tone WAV |
| Image | Inspect MIME/size/digest | MIME/size/SHA-256 report | Export original image | Unchanged image | Image-digest tone WAV |
| Audio | Inspect MIME/size/digest | MIME/size/SHA-256 report | Export original audio | Audio-digest fingerprint PNG | Unchanged audio |

This matrix covers all 50 combinations in the two runtimes. Python uses only its standard library; PowerShell
uses built-in Windows/.NET APIs. Visual fingerprints are 64 x 64 PNGs and tones
are quiet, 0.25-second PCM WAVs. These are input-driven diagnostic examples,
**not** OCR, transcription, speech synthesis, or transcoding.
No-result examples perform input inspection and write diagnostics to stderr,
not stdout or a persistent log. They do not modify selected files.
Generated output files use the temporary workspace, never the source package.

The catalogue supports name search, sorting, and independent input/output filters.
Details are read-only descriptor metadata and global effective execution policy.
**Edit metadata** and **Edit script** use the Windows Edit verb, with a reported
Notepad fallback. **Refresh** reloads metadata and trust status. There are no
per-script settings, local overrides, policy recommendations, or script-settings CLI.
Old local settings are not read. Body or descriptor edits invalidate exact-content
trust; changed scripts require renewed consent.

The Debug-only **Open launcher** is a removable testing aid, not a product surface.
It lists no-primary-input scripts, collects typed options, and uses the shared
client/Host. Text and file results support copying or saving separate copies;
returned files are never moved/deleted. Cancellation and a 60-second limit apply.

## Global isolation

Settings presents isolation as **Run scripts in sandbox environment**, with a
parent On/Off switch and restriction children shown only when on. Turning it off
preserves the saved restriction choices. **Protect desktop interaction**,
**Block system settings changes**, and **Limit process privileges** are marked
**Windows only**. Managed Linux ignores these restrictions; they can remain
enabled to protect Windows scripts.

All scripts use the global `mxc` configuration:

```json
{ "mxc": { "enabled": true, "disabledPolicies": [], "riskAccepted": false } }
```

Without a saved preference, the sandbox is required on every Windows version.
If it is unavailable (including on builds below 26100), approving a script does
not let it run outside the sandbox. To run without isolation, turn off **Run
scripts in sandbox environment** in PowerScripts settings and confirm the warning.
Accepting an exception for an individual restriction does not turn off the sandbox.
There are no per-script exceptions.

The five restrictions are filesystem (read-only source and inputs; writable
workspace), network (inbound/outbound/loopback denied), UI (UI-handle/atom
isolation and clipboard/input/desktop-control restrictions), system settings,
and least privilege. System-settings protection defaults on and maps to MXC's
`processContainer.ui.systemSettings: "none"`. Turning it off, after accepting
the warning, saves `"systemSettings"` in `disabledPolicies` and emits `"all"`.
This permits system-parameter and display-setting APIs, including wallpaper,
mouse, and keyboard changes, subject to normal Windows permissions. It does not
grant additional file or registry access or relax the other protections.
Script-package immutability remains mandatory whenever MXC is enabled, even if
the optional broad filesystem restriction is disabled. Disabling MXC removes that
baseline. MXC is an early preview, not a guaranteed security boundary.

### Advanced global permissions

File and network settings have advanced allow/block editors. Save applies all
edits together; adding grants requires the global reduced-isolation warning.
Block-only tightening and removing existing grants do not require new acceptance.
Unaccepted grants are removed without discarding blocklists.

- File lists use existing absolute local file/folder paths: additional reads,
  read/write exceptions, read/write blocks, and write-only blocks. No wildcard,
  UNC, device, alternate-stream, symlink or junction scopes are accepted.
  Advanced drive-root grants are refused: MXC volume-root traversal grants do not
  recursively grant a whole drive; select a specific directory instead.
  Selected input files stay read-only unless an explicit write exception covers them.
  Script/catalogue folders, PowerScripts settings/trust, runtime/Host and required
  PowerToys CLI files remain hardcoded read-only whenever MXC is enabled, even
  with filesystem protection off. A writable parent does not remove these
  narrower protections; writable rules inside protected paths are refused.
  Save rejects conflicts with known script/settings/Host paths and write-blocked
  scopes. Execution checks again with the selected interpreter, CLI, input files
  and temporary workspace, which are not all known when saving global rules.
  **Block Write** can narrow an existing grant, not make a path readable. If the
  path is not otherwise readable for that run, the Host refuses the run instead
  of granting access. Use **Block Read** to deny both reads and writes.
- Network protection blocks outgoing connections, or explicitly permits default
  internet egress when switched off; inbound and host-loopback access remain blocked.
  Selective endpoint filtering is not offered because the bundled backend cannot
  reliably enforce it alongside the normal protections.
  File lists do not enforce containment when MXC is explicitly disabled.
- Windows desktop exceptions independently permit other jobs' window/atom
  interaction and synthetic keyboard/mouse input. They do not implicitly grant
  clipboard or system-settings access.
- Approved host actions provide notifications, informational dialogs, exact
  application launching, opening approved documents/images or HTTP(S) URLs,
  and separate HKCU application-subkey read/write scopes. Registry values
  support bounded strings, signed DWORD and QWORD; no hive-wide or delete action.
  Applications are exact existing `.exe` paths, not command strings. Launching
  accepts no command-line arguments; file/URL actions add exactly one validated
  argument. Apps may execute opened content and use their own network access.
  URL hosts constrain **initial navigation only**, not redirects/subresources.

Managed Linux refuses advanced file lists because pinned WSLC cannot
enforce them. Windows desktop preferences do not apply to Linux; manifests
requesting Windows host actions refuse before Linux execution.

All restrictions use individual switch rows: on means blocked/restricted, off
means the corresponding exception is allowed after risk confirmation. Configure
file scopes in the filesystem row's Windows-only dialog: choose a rule tab to see
its selectable list, then use Add file/Add folder or
select a location and click Remove.
Each tab keeps its draft when switching tabs; Save rules applies all
categories together and Cancel discards all edits. The current scripts-folder write
protection appears as a locked entry in Block Write, without a separate banner.
It cannot be edited or removed and is never added to saved custom rules.
Host applications and registry access
have separate scope dialogs and blocking switches; switching them off still
requires exact application paths or registry subkeys. Re-enabling those blocks
preserves the configured scopes. Cancelling a scope dialog or its risk warning
does not save changes.

### Terminal host actions from scripts

Add the action IDs to the descriptor's `x-powerscript` block; full descriptor
changes invalidate prior approval:

```json
"x-powerscript": {
  "capabilities": ["hostActions"],
  "hostActions": ["notify"]
}
```

Enable the matching global permission, Save, and approve the script normally.
Only built-in PowerShell/Python with none/text output is supported; no custom
launch recipe or combination with `hostCli`. These are **terminal actions**:
one bounded, token-bound JSON request is emitted on stdout, the script exits,
and the Host performs the action with standard-user rights outside MXC.
Other stdout logging makes the request invalid; use stderr for diagnostics.
There is no continued editable script execution or general-purpose host RPC.

PowerShell:

```powershell
# ...contained work...
Invoke-PowerToysHostAction -Action notify -Data @{
    title = 'Report ready'
    message = 'The report was generated in the approved output folder.'
}
```

Python:

```python
from powertoys_host import invoke
# ...contained work...
invoke("notify", title="Report ready", message="The report was generated.")
```

Other terminal requests use the same helper:

```python
invoke("show-dialog", title="Finished", message="The selected images were processed.")
invoke("launch-application", application=r"C:\Windows\System32\notepad.exe")
invoke("open-file", application=r"C:\Windows\System32\notepad.exe",
       path=r"C:\Users\Public\Documents\report.txt")
invoke("open-url", application=r"C:\Program Files\Browser\browser.exe",
       url="https://example.com/report")
invoke("registry-read", key=r"HKCU\Software\ExampleApp", name="Option")
invoke("registry-write", key=r"HKCU\Software\ExampleApp",
       name="Option", kind="dword", value=1)
```

Each line is an **alternative final action**, not one script performing them all.
It requires its descriptor action ID and the corresponding global scopes.
Registry reads are returned to the consumer, not to continued Python/PowerShell
code. Host dialogs/notifications do not need to disable the contained UI policy.

Every launch is non-elevated. An elevated Host must de-elevate through the
interactive shell token; inability to do so fails closed with exit 126.
There is no fallback from requested isolation to direct or elevated execution.

The Host privately bundles verified, architecture-matched MXC 0.8.0 and WSL
Containers SDK 3.0.3 payloads, licenses, and notices via `Mxc.Runtime.targets`.
The Windows pin preserves least-privilege compatibility.
Updating it requires execution checks, not just a probe. No administrator
host-preparation tool or host-DACL mutation is enabled.
`mxc-support --json` reports availability; missing payloads require repair.

For developers, solution restore acquires the two SHA-256-pinned MXC/WSLC
archives. Build and publish only extract verified local archives; they never
download them. For a network-isolated restore, set `PowerScriptsMxcArchiveDirectory`
to a directory containing `0.8.0.zip` and `wslc-3.0.3.nupkg` (the unmodified
archives pinned in `Mxc.Runtime.targets`). A missing or incorrect archive fails
the restore rather than falling back to the network. On a cold official build,
the two archives are retrieved by SHA-512 through the release pipeline's
Terrapin/vcpkg asset mirror, with origin fallback disabled. The same SHA-256
checks apply before extraction regardless of how the archives were acquired.

### Python environments

Global Python mode selects Disabled, Windows, or Linux (WSL).
It applies to Python entries, including explicit recipes, and does not affect
PowerShell or approve scripts.
Disabled Python is hidden from normal discovery and Settings counts; management
can use `--include-disabled`. Re-enabling preserves identities and filters.

Linux execution follows global MXC automatically: when enabled (including the
supported-machine default), use the managed WSLC container; when disabled, use
the selected user WSL distribution and its Python/packages. The distribution
picker is shown only when MXC is off. There is no separate container-mode setting.
Older `managedLinux` mode values load as `wsl` and save in that canonical form.
Explicit `wsl.exe` recipes cannot run inside Windows process containers and are
refused whenever MXC is enabled, including the machine-derived default.

For user-distribution execution with MXC off, there is still **one Windows-backed
script catalogue**, not a separate Linux scripts folder. For example,
`C:\Scripts\Example\script.py` runs as `/mnt/c/Scripts/Example/script.py` using
`python3` from the selected distribution (or WSL's default distribution when
none is selected). The distribution must provide `bash`, `python3`, `wslpath`,
and the script's dependencies. A separate virtual environment/interpreter is not
selected automatically.

Scripts, primary input files, and file parameters must use absolute local Windows
drive paths. Linux-native catalogues such as `/home/...`, UNC paths (including
`\\wsl.localhost\...`), and device paths are not supported. Required drives must
be mounted at the standard `/mnt/<drive>` locations; the Host checks that layout
before executing the script and refuses custom automount roots or missing mounts
without changing the distro or switching execution environments.

Windows input/file-parameter paths are translated in a separate JSON stdin payload;
ordinary string parameters are unchanged. Returned mounted-drive paths are
translated back before output validation. Linux-only or relative file-output
paths are refused. For file-output scripts, the Host supplies a Windows-backed
`TMPDIR`; use `tempfile` so results remain accessible to Windows consumers.
Diagnostics belong on stderr; login-shell startup files must not print to stdout.

This mode uses the distro user's normal permissions, not MXC filesystem/network
containment; normal script trust still applies. Windows drive mounts can be slower
for many small files, and Windows/Linux case, permissions, symlink, and file-locking
semantics differ. Keep large disposable working data in Linux storage if needed,
but copy returned files into the supplied `TMPDIR`. Do not modify the script
package or selected originals.

Opt-in user-distribution integration tests use temporary fixtures and do not edit
PowerToys or distro settings. Set `POWERSCRIPTS_TEST_WSL_DISTRO` to an installed
distribution name, then run `WslRuntimeTests` with the existing Core test runner.

Managed Linux uses a user-provided container image and MXC WSLC, not the user's
distribution. Enter **Linux container image** in Settings, persisted as
`python.wsl.containerImage` in the module's `config.json`. There are no curated
Python versions, Linux-base presets, or automatic default image. An absent or empty
reference requires user configuration; it never selects another image as a fallback.
Existing saved references, including previously selected presets, are preserved.
Choose a trusted Linux image with `/bin/sh` and `python3` on the runtime PATH
(`/usr/local/bin:/usr/bin:/bin`). Use a tag for a chosen release or a digest to pin
the exact image; third-party dependencies must be included in the image or script
package. Changing this global setting invalidates the displayed readiness and does
not download anything or select a different image as a fallback.
**Download image** (`linux-container-setup`) explicitly downloads and caches
the image, then checks Python. **Check Python** (`linux-container-status`) checks
`python3` in the matching, network-blocked warm session without resetting it.
If no session exists, it uses a temporary container with the cached image;
it never downloads an image or tests scripts and their dependencies. Neither changes
trust or accepts risk. Setup, checks, and script execution use the same configured
reference. Cached images are reused without automatic updates. Windows Python and
user-distribution WSL execution ignore this setting. WSL 3.0.3 has been verified;
setup never upgrades WSL.
PowerToys does not install Python or dependencies. Prepare the runtime image
before supplying its reference. Managed Linux scripts share one warm container across
Host invocations, using MXC's bundled `wxc-wslc-daemon.exe`. The configured catalogue is
mounted read-only; only selected input files are copied to read-only request staging.
Each invocation gets its own working directory and JSON request, but this is **not**
isolation between scripts: guest filesystem changes, background processes, and access
to other scripts' workspace files can persist across runs. Trust and schema checks
still run for every invocation. Use the supplied `TMPDIR` for file outputs.

The shared container is replaced when the catalogue, image reference, effective
network policy, or bundled runtime changes, and invalidated after a nonzero exit or timeout.
Expired daemon state is recovered before running user code; failed scripts are never
automatically retried. Runs are serialized across Host processes. Image setup
also releases the shared container before using the image store.
Readiness checks never tear down an existing session. An interrupted session,
different image/network policy, or lost WSL backend connection is reported separately
from image availability.

**Restart Linux runtime** (`linux-container-recover`) provides explicit recovery.
It acquires the PowerScripts session lock without waiting and admits a constant SDK-worker
check before cleanup; busy operations, timeouts, and unknown failures block recovery.
If SDK cleanup fails with RPC server unavailable (`0x800706BA`), recovery reports that
Windows needs to be restarted; it never forcibly terminates a daemon. Forced termination
can leave the SDK's image VHD attached even after the process exits. Failed session
metadata is retained for cleanup, not silently discarded. Daemon discovery is scoped
to the settings store's `linux-session\daemon` directory. Other apps' daemons and user
WSL distributions are not restarted. Shared image-store contention remains an explicit error:
close other MXC Linux apps and retry; if contention persists, save work and restart Windows.
Cached images, settings, trust approvals, and returned files are kept; container changes
are discarded, and no user script is replayed. Older shared-daemon sessions are cleaned
up by sandbox ID when possible, but a disconnected legacy daemon is never forcibly
stopped: save work and restart Windows, then check Python again.
The initial cause of an SDK RPC disconnection is not yet established.
The warm container intentionally survives Host exits; the pinned daemon's idle timeout
only applies after its last container has been released, not while a warm container exists.
PowerScripts requests prompt daemon teardown after that release so setup/checks can reopen
the SDK's exclusively held image store; these constant image operations wait briefly for it,
without retrying any user script.
The pinned daemon uses MXC's default `%TEMP%\mxc-wslc-sessions` image cache; images
prepared by older prototype builds may need **Download image** again. Script execution
never downloads an image automatically.

Managed Linux requires global MXC and filesystem protection. Unsupported Windows
UI/least-privilege policies do not apply to Linux and do not block its execution.
Python runs as guest root, not Windows administrator. Networking is globally blocked or allowed.
Only the package, request, selected files, and declared file parameters are
projected read-only; Windows writes are limited to the run workspace.
Return existing workspace files created with `tempfile`/`TMPDIR`; symlinks,
traversal escapes, Linux-only paths, and outside-workspace output are refused.
Unavailable preparation or incompatible policy never switches environments.
The bundled native WSLC runtime can reject non-ASCII projected input paths before
Python starts; such invocations fail explicitly.

## Activity

PowerScripts editor > Activity shows the latest 200 invocations, including the calling module,
script, start time, status and duration. History stays on this device and never stores input,
parameters or output. Clear history preserves running invocations. Interrupted Hosts (including
consumer cancellation) are identified without inventing a completion time or reason.

Every integration must identify itself using the client constructor or `--consumer`; this is
self-reported attribution, never authorization. See the [consumer contract](CONSUMER-INTEGRATION.md#caller-identity-and-activity)
for identity rules, native-call migration, privacy, retention and lifecycle semantics.

## Build and integrate

Use `tools\build\build.ps1 -Platform x64 -Configuration Debug` with `-Path` pointing
to the Host or Core.Tests project. Build tests first, then use Visual Studio Test
Explorer or `vstest.console.exe`, not `dotnet test`.

```text
PowerScripts.Host.exe list --json [--input <shape>] [--output <shape>]
PowerScripts.Host.exe run <id> --consumer command-line [--files <paths...>] [--set name=value...]
PowerScripts.Host.exe transform <id> --consumer command-line (JSON stdin -> JSON stdout)
PowerScripts.Host.exe activity list
PowerScripts.Host.exe activity clear
PowerScripts.Host.exe trust approve|revoke <id>
```

See [consumer integration](CONSUMER-INTEGRATION.md), [API design](DESIGN.md), and
[security design](SECURITY-DESIGN.md). Core/Host tests cover schema constraints,
typed parameters, templates, discovery, trust, output validation, isolation,
and real CLI execution. The client is the managed integration boundary; native
consumers use the same process/JSON API. No MCP server is required to author scripts.

### Upgrade and uninstall with managed Linux

Closing the editor or exiting PowerToys does not release a warm Linux container.
During repair, upgrade or uninstall, setup first closes its usual PowerToys
clients, then checks the installed Host and MXC files with Windows Restart
Manager. It briefly waits for client-owned Hosts to exit. If files are still in
use, setup stops before replacing them. This is intentional: setup does not
interrupt a standalone script or discard guest work on the owner's behalf.
Let active scripts finish, close standalone Host sessions and exit PowerToys.
If managed Linux is warm, save guest work, then run
`.\PowerScripts.Host.exe linux-container-release` from the **installed**
PowerScripts directory as the user who ran the script. This releases the idle
guest and returns a nonzero exit code on failure; it does not probe or start
another guest. On older builds use `linux-container-recover` and check `isReady`
and `message` in its JSON output. Release discards changes inside the guest. If it reports that
Windows must restart, save your work, restart Windows, and retry setup before running
another script. Do not end `wxc-wslc-daemon.exe` in Task Manager: doing so can leave
its image disk attached.

**Release validation:** On a disposable Windows machine, test a signed upgrade and
an uninstall from a build that already includes PowerScripts. For each operation test
both an active script and an idle, warm guest left by a completed script. Start
setup **before** using recovery so a file lock is observable. Record the installer
result, any files-in-use or restart prompt, and whether following it lets setup finish.
After upgrade, run an approved managed Linux script from the new installation; after
uninstall, verify that the installed PowerScripts payload is gone and the user-selected
script catalogue is intact. A passing Host unit test does not exercise MSI file replacement.
