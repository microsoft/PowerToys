# Word Count for selected text

Status: proposal with an experimental implementation; not approved for inclusion.

Related requests: [#27043](https://github.com/microsoft/PowerToys/issues/27043)
and [#48035](https://github.com/microsoft/PowerToys/issues/48035).
The earlier clipboard-counting request
[#12463](https://github.com/microsoft/PowerToys/issues/12463) was closed as not
planned. This proposal asks whether the narrower selected-text workflow is a
useful PowerToys feature; the prototype is not an assumption of acceptance.

## Problem and proposed experience

Long messages, articles, and generated responses often appear in applications
without a word counter. Copying them into an editor interrupts reading.

1. Enable Word Count in PowerToys Settings.
2. Highlight text normally in an application that supports Ctrl+C.
3. Press the configurable shortcut, initially Ctrl+Alt+Shift+C, and release it.
4. Read a small result window, then dismiss it with Escape or Close.

The original clipboard is restored before the result appears. Nothing is sent
to a service. There is no OCR, AI, screenshot selection, language model, or
background text monitoring. The result remains open until dismissed; another
activation while it is open does not start a second copy.

The shortcut deliberately avoids Win+Shift+C, which cannot be registered on the
development machine. That observation does not identify which application or
Windows component owns that combination.

## Scope

The first version counts words only. It does not add a universal right-click
menu, which would require application-specific integration, or a live floating
counter that monitors every selection. Character, sentence, reading-time, OCR,
and file counts are outside this proposal.

Words are contiguous Unicode letters or numbers, including combining marks.
Internal straight/curly apostrophes and ordinary/nonbreaking hyphens remain
inside a word: `don't` and `well-known` each count as one. Punctuation and emoji
alone do not count. Scripts without spaces are not linguistically segmented.
The implementation uses a non-backtracking regular expression.

## Clipboard and application compatibility

Activation waits for shortcut keys to be released, remembers the foreground
application, eagerly snapshots supported clipboard formats, and sends Ctrl+C.
It requires a fresh clipboard sequence and a clipboard owner in the source
process before counting, rather than counting pre-existing clipboard contents.
The snapshot is restored only while the observed copy is still current.

This is deliberately conservative:

- Unreadable or unsupported clipboard formats stop the operation before copying.
- A changed foreground window, blocked copy, nontext copy, timeout, or observed
  competing clipboard update produces an error instead of a misleading count.
- Applications that copy through another process or do not expose a clipboard
  owner are not supported by this prototype.
- Applications that copy a whole line without a selection keep their normal
  Ctrl+C behavior; there is no universal API to distinguish that from selection.
- Clipboard history, cloud clipboard, and clipboard managers can observe the
  temporary copy. Restoring the current clipboard does not erase their history.
- Clipboard ownership/sequence checks are best effort, not an atomic clipboard
  transaction. Same-process competing copies and extremely late responses to
  Ctrl+C remain compatibility risks requiring broader application testing.

The utility does not bypass Windows integrity-level restrictions. Copying from
an elevated application requires PowerToys to run at an appropriate elevation.
Selected text and clipboard contents must not be written to logs or telemetry.

## PowerToys integration

The module is disabled by default, uses the central shortcut manager, has a
Settings page and enable policy, and starts a one-shot WinUI worker on demand.
The worker displays no window before copying, so activation does not steal
selection focus. Disabling the module or exiting the runner requests shutdown;
an in-flight clipboard operation finishes before the worker exits.

The implementation separates the native module interface, counting/transaction
core, Windows clipboard adapter, and result UI. Tests cover Unicode counting,
arbitrary UTF-16 fuzz smoke cases, clipboard transaction failures, native input
layout, and a real selected-text/result/clipboard round trip on an interactive
Windows desktop. The OneFuzz entry is disabled until maintainers assign service
ownership and tracking metadata. Settings artwork temporarily reuses Text
Extractor assets.

## Questions for maintainers

- Should this be a standalone utility, an existing-module action, or remain an
  external tool?
- Is the copy-and-restore workflow acceptable given clipboard-history effects?
- Are word-only scope, counting boundaries, and the proposed shortcut suitable?
- Which applications and clipboard formats must be validated before acceptance?
- If accepted, what design assets and OneFuzz ownership should replace the
  prototype placeholders?
