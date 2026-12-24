# Shared clipboard guard

Use `scripts\pt-clipboard.ps1` for clipboard-dependent cases. Importing the helper or
compiling `pt-clipboard-guard.cs` does not access the clipboard.

## Select the policy before clipboard access

| Caller authorization | Policy | Final disposition |
|---|---|---|
| No explicit waiver | `Preserve` (default) | `Restored` after verifying the original supported formats and payloads |
| May lose the original, leave the current contents alone | `Disposable` | `NotPreserved`; no cleanup write |
| Dedicated test run explicitly requests an empty clipboard afterward | `ClearOnExit` | `Cleared` after verifying zero formats, or `NoWrite` if the guard never wrote |

Declare one `Clipboard` resource in the original [resource plan](session-safety.md).
`New-PtClipboardSession` inherits its policy; explicit arguments cannot override it.
Both opt-in policies require a nonblank `Reason` documenting caller authority. Neither
captures the original or starts a keeper. A test-machine label alone is not permission.
These policies apply only to the current clipboard, not Win+V history, sync or other state.

### Clear once after the last case

Create one guard in `Cases` before the first clipboard operation. Retain it across
cases and call `Complete-PtClipboardSession` once in the final Normal `Clipboard`
cleanup step. Verify with `Test-PtClipboardResolved`. Do not put completion in a
per-case `finally`. Without a resource session, use a single outer `try`/`finally`:

```powershell
$guard = New-PtClipboardSession -Workspace $workspace -Policy ClearOnExit `
    -Reason 'Caller requested clearing the last test copy on this dedicated test machine'
try {
    # Run all dependent checks here, guarding each publication with its actual writer.
    Invoke-PtClipboardWrite -Guard $guard -WriterProcessId $writerPid `
        -WriterStartTicks $writerStartTicks -Action $publishAndWaitForCompletion `
        -Observe $verifyTargetAndRecordEvidence
} finally {
    Complete-PtClipboardSession -Guard $guard
}
```

Seed independent cases with known fixture data using the same guarded write path.
Do not overwrite the value between dependent operations (for example, Advanced Paste
conversion and re-paste). Check Cancel, no-result and unchanged-clipboard assertions
**before** cleanup. Clearing is not evidence that the product copied the right data.

The guard checks the last confirmed sequence under the clipboard lock, empties the
clipboard and verifies that no formats remain. Empty text is not an empty clipboard.
A newer copy, ambiguous write, lock failure or failed readback leaves cleanup unresolved.
Keep the failure and continue unrelated cleanup. Never force a clear, replay a copy or
create a replacement guard on resume. A lost in-process guard cannot authorize a clear.

### Guard operations

| API | Contract |
|---|---|
| `New-PtClipboardSession -Workspace [-Policy Preserve/Disposable/ClearOnExit -Reason ...]` | Preserve uses a separate STA keeper with a PID/start-time handshake and current-user-only pipe. The other policies use an in-process sequence guard. |
| `Connect-PtClipboardSession -ReceiptPath` | Reconnect to that still-live keeper and observe its status; reconnects matching release obligations after opening the original resource session. |
| `New-PtClipboardGuard -OwnerHwnd` | Low-level preserving primitive for an owned window or keeper. It cannot survive its process exit. Unsupported formats/handles or oversized data fail before any write. |
| `$guard.AssertUnchanged()` | Check the current sequence against the last acknowledged write; does not grant ownership of new data. |
| `Invoke-PtClipboardWrite -Guard -WriterProcessId -WriterStartTicks -Action [-ExpectedFlushedTextSha256 \| -ExpectedFlushedTextSubstring] [-Observe -ObservationArgumentList]` | Publish once, seal and confirm, then invoke optional observation outside the transaction. Ownerless (`GetClipboardOwner()==0`) flushed writes fail closed unless `-ExpectedFlushedTextSha256` (64-char hex SHA-256 of the expected UTF-8 `CF_UNICODETEXT` string) or `-ExpectedFlushedTextSubstring` (non-empty literal substring expected inside dynamic/localized `CF_UNICODETEXT` payloads such as adapter Markdown or formatted OCR/measurement text) is supplied and matches the locked clipboard payload; another non-zero owner PID, sequence drift or writer change still fails. Returns action output followed by observer output; no action replay. |
| `$guard.ConfirmWrite()` | Retry confirmation of an already sealed action. Require the original sealed sequence and exact writer PID/start; do not replace them with a later observation. |
| `Register-PtClipboardWrite -Guard -BeforeSequence -WriterProcessId -WriterStartTicks` | Legacy just-observed acknowledgment. No pending-action recovery if its lock acquisition fails; use the composed write API for new runs. |
| `$guard.Restore()` | Confirm a sealed pending action if needed, then compare/restore/read back under the lock. Unknown writes fail rather than overwrite. Partial restore failures retain the original buffers. |
| `Assert-PtClipboardRestored -Guard` | Gate subsequent writer shutdown/disposal explicitly. Throws for false/unknown restoration; no implicit lifecycle action. |
| `Assert-PtClipboardResolved -Guard` | Require the declared disposition. `Cleared`, `NoWrite`, `NotPreserved` and `DiscardedByPolicy` are not restored bytes. |
| `Complete-PtClipboardSession -Guard` | Apply the selected policy, dispose the guard and verify keeper exit when present. |
| `Complete-PtClipboardSession -Guard -DiscardOriginal -Reason ...` | Explicitly discard a saved original without writing the current clipboard, record the reason, resolve only its release dependency, and close its keeper. |
| `$guard.Dispose()` | Release resources, never clear the clipboard. Preserving keepers and `ClearOnExit` guards refuse unresolved disposal. |

### Preserve and recover

In Preserve mode, use this pattern. Pass the actual application writer, not the
keeper PID. `Action` must contain only publication and the minimum completion handshake.
An asynchronously scheduled copy that has not yet written cannot be sealed as complete.
Put target UIA assertions, screenshots and reporting in `Observe` or a later recorded step.
An observer exception then propagates without calling `FailWrite` on an already confirmed write.

```powershell
$guard = New-PtClipboardSession -Workspace $workspace
$failure = $null
try {
    Invoke-PtClipboardWrite -Guard $guard -WriterProcessId $writerPid `
        -WriterStartTicks $writerStartTicks -Action $oneCopyAndCompletionHandshake `
        -Observe $verifyTargetAndRecordEvidence
} catch {
    $failure = $_
} finally {
    try {
        Complete-PtClipboardSession -Guard $guard
    } catch {
        if ($failure) { $failure.Exception.Data['ClipboardCleanupFailure'] = $_.Exception.Message }
        else { $failure = $_ }
        $failure.Exception.Data['ClipboardRecoveryReceipt'] = $guard.Path
    }
}
if ($failure) { throw $failure }
```

In Preserve mode, retain the keeper/provider if restore fails unless the caller explicitly
authorizes discarding that original. Do not delete its receipt, silently rebaseline or force
cleanup through the gate. Independent cleanup still runs. Reconnect
with `Connect-PtClipboardSession`, inspect `PendingWriteState` and try only the justified
confirmation/restoration; a record of failure is not permission to overwrite changed data.
An active [resource session](session-safety.md) registers the guard owner and original
provider automatically; `Close-PtTrackedWindow` and module disable/restart enforce its
release dependencies. `Assert-PtClipboardRestored` persists successful native restoration.
Every disable or restart that actually affects a protected owner/writer must follow this
ordering, not only final cleanup. A historical receipt alone does not block unrelated Runner
startup; identify the live process/resource dependency. Declare companion writers too.

## Explicitly retire an unwanted backup

For an existing preserving keeper, reconnect to its exact receipt and use
`Complete-PtClipboardSession -Guard $guard -DiscardOriginal -Reason $callerAuthority`.
Both the switch and a nonblank reason are required. This operation drops only the saved
snapshot; it neither clears the current clipboard nor terminates application writers.
The receipt and resource completion retain `Restored=false`, `Disposition=DiscardedByPolicy`,
the reason and the original pending/error state. Do not relabel an earlier failed test as PASS.

Older live keepers do not gain commands when their script file is updated. If one rejects
`Discard`, retain that compatibility limitation: no forced-termination fallback is performed.
Any retirement of that old process needs its own explicitly authorized, identity-checked
shutdown. This limitation still does not establish a conflict with unrelated verification.

These states constrain write replay and cleanup. Only a sealed, attributable write can
be confirmed during `ClearOnExit`; a prepared or failed action is not a confirmed copy.

| Pending state | Recovery boundary |
|---|---|
| `None` | No unresolved action; restore only the known expected sequence. |
| `Prepared` | Action was authorized but has not sealed completion. If sequence is unchanged, original restoration is safe; a changed sequence is ambiguous. |
| `ConfirmationPending` | Action returned and its resulting sequence was sealed. Confirmation can retry against that exact sequence and writer lifetime; no copy replay. |
| `ActionFailed` | The action threw, possibly after writing. Never promote it to success or infer ownership from the PID alone; a changed sequence remains blocked. |

A keeper is **not durable crash recovery**. Forced termination of the keeper/process tree,
session logoff, host job teardown or reboot destroys its memory. No disk copy of private
clipboard data is created. A dead keeper's receipt cannot recover the original. This
mechanism cannot recover the original data lost by the earlier failed test.

Supported data includes Unicode/ANSI text, bitmap/DIB, file-list, locale and registered
HGLOBAL formats such as HTML/RTF/PNG. An unusable remote CF_BITMAP can be materialized
from the same sequence's PNG; `BitmapFromPng` records that conversion. Unsupported
handles, changed sequences or invalid PNG data are errors, never silent text-only backups.

Sequence and owner checks cannot detect every interleaving writer or distinguish writers
within the same process before sealing. A later same-PID write changes the sealed sequence
and is rejected. No guard authorizes sharing the clipboard concurrently with another
test/controller. Bytes are not serialized into the report; record only status, supported
format metadata, sequence provenance and sanitized case outputs.

Native lock acquisition retries only `ERROR_ACCESS_DENIED` contention for at most 500 ms.
It does not replay the copy action, acknowledge an unknown write or weaken sequence checks.
Other native errors fail immediately. Lock failures include the native error code and
best-effort lock-holder HWND/PID (zero means unknown); the lock holder is not necessarily
the clipboard data owner. Keeper responses/receipts preserve this metadata.
