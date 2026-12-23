# PowerScripts — Security Design

## Design direction and implementation scope

The design combines a user-selected scripts folder with MXC sandboxing by default.
That direction does not settle whether separately approved scripts should share mutable
Linux state. The behavior below describes what the implementation does today.

- Scripts remain in a user-selected folder.
- Execution requires Microsoft eXecution Container (MXC) by default, with filesystem, network,
  UI, system-settings, and least-privilege restrictions enabled. Windows sandbox execution
  requires Windows 11 24H2 or newer. An unsupported host, missing executor, timeout, or unreadable
  probe result never authorizes direct execution. Only explicitly turning off the sandbox
  and accepting that risk permits approved scripts to run without isolation.
- The scripts folder and selected inputs are read-only inside MXC. Windows execution limits writes
  to a per-run workspace. Managed Linux uses a shared writable workspace root with a distinct
  working directory for each invocation.
- Advanced global file grants can make explicitly selected inputs writable, while
  script/catalogue, settings/trust, runtime and CLI read-only grants stay mandatory.
  File read/write and write-only blocklists tighten policy; reserved-read conflicts,
  scoped reparse traversal and direct writes inside protected paths are refused.
- Selective endpoint filtering is not offered. The basic network protection remains
  block/allow outgoing; inbound/host-loopback stay blocked even with internet egress
  allowed. Managed Linux refuses advanced file lists it cannot enforce.
- Window interaction and input simulation are independent default-off exceptions.
  Notifications/dialogs, exact host application/document/URL actions and scoped HKCU
  access additionally require descriptor-declared approval and accepted global scopes.
  A fresh token authorizes one bounded terminal request after successful script exit.
  Unknown/duplicate fields, mismatched tokens, replay and custom execution are refused.
  The fixed Host worker rechecks current scopes and refuses elevated execution.
  No arbitrary host command arguments, retries, continued script code or elevation
  fallback are supported. Host apps may execute opened content or access the network;
  approved URL hosts only constrain initial navigation.
  Application and registry blocking switches are independent of their saved scopes;
  enabling a block preserves the scopes but refuses the corresponding host actions.
- A user may disable MXC or individual policies globally only after explicitly
  accepting the reduced-isolation risk.
- Descriptors cannot configure or recommend security policy. Every script uses the global policy;
  there are no per-script overrides or local policy records.
- Windows system-settings protection is independent of desktop interaction and defaults on.
  Disabling it permits both system-parameter and display-setting changes (`systemSettings: "all"`)
  only after global risk acceptance; other sandbox protections and OS permissions still apply.
- Managed Linux requires MXC and filesystem protection. Windows UI, system-settings, and least-privilege
  policies do not apply to Linux; their switches remain effective for Windows scripts.
  Python runs as guest root, not as a Windows administrator.
- Managed Linux scripts share a warm WSLC container and its mutable guest state, background
  processes, and workspace mount. This is a host boundary, not a boundary between scripts.
  Only selected external files are staged read-only; no whole-drive mounts are added for reuse.
  Trust and input validation remain per invocation. Changes to the image, catalogue, effective
  policy, or bundled runtime replace the container, as do failed executions.

**Open decision for Advanced Paste:** Is approving a managed Linux script also a decision to
trust it with state left by other approved Linux scripts? If that is the supported contract,
record the maintainer decision and make it explicit at approval. If approvals are meant to
isolate scripts from one another, the guest lifecycle and writable mount must enforce that
boundary; assigning a different working directory in the same guest is not sufficient.

See the MXC configuration and E2E setup in [`README.md`](./README.md).

The original alternatives are retained as review history:

- [`SECURITY-PROPOSAL-A.md`](./SECURITY-PROPOSAL-A.md) — same-user execution with user-controlled installation.
- [`SECURITY-PROPOSAL-B.md`](./SECURITY-PROPOSAL-B.md) — WSL container or restricted Windows
  execution.
- [`SECURITY-THREAT-MODEL-TMT.md`](./SECURITY-THREAT-MODEL-TMT.md) — stencil, flow, trust-boundary,
  STRIDE, and reporting worksheet for creating the native Microsoft Threat Modeling Tool models.

The final design keeps Proposal A's user-selected storage and adopts MXC isolation from Proposal B
without adopting its administrator-managed secure script store.
