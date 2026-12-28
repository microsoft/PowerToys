# File Explorer Add-ons - PowerToys release checklist

## Legend

- `[ADMIN: NO]` - standard-user checks; per-user HKCU handler registration does not require elevation.
- `[ADMIN: YES]` - requires authorized elevation (machine-level Group Policy verification).
- `[ID: ...]` - stable case identifier used by the report.

## Fixtures & conventions

- Start with PowerToys Runner active and preserve `%LOCALAPPDATA%\Microsoft\PowerToys\File Explorer\settings.json`, the complete pre-run typed registry trees under `HKCU\Software\Classes` (complete `.svg`/`.qoi` extension trees including `PerceivedType`, `shellex` keys for all eight Markdown extensions, `.pdf`, `.gcode`, `.bgcode`, `.stl`, every extension listed in installed `Assets\Monaco\monaco_languages.json` plus `regfile`, all 13 handler `CLSID` trees, the complete `HKCU\...\PreviewHandlers` tree, and elevated `HKLM\...\Explorer\KindMap` tree), and borrowed Settings state. Refuse mixed-integrity mutations when Runner is elevated under a non-elevated automation shell.
- Use owned, isolated File Explorer windows and disposable file copies under the run workspace (unique paths/names avoid stale Windows thumbnail cache hits without clearing system caches or restarting `explorer.exe`).
- Never kill `explorer.exe` or close pre-existing user Explorer windows; restore all toggled handlers, sub-options, registry overrides and Settings navigation afterward and verify against the captured run baseline.
- Follow the [File Explorer Add-ons fixture and restoration rules](../modules/file-explorer-addons.md#fixtures-and-restoration). Unit-level HTML parsing, SVG preprocessing, stream wrapping, and thumbnail job-bounding details are covered in CI unit tests (`Preview.*UnitTests`, `UnitTests-CommonUtils`).

## File Explorer Add-ons (19 items)

### Preview Pane handlers

- [ ] **Markdown Preview Pane** [ID: FEA-PREV-MD] [ADMIN: NO]
  Ensure Markdown preview is enabled, open an owned Explorer window with the Preview Pane visible, and select a disposable Markdown file (such as a copy of `README.md`).
  - **FEA-PREV-MD.reg**: `HKCR\.md\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys Markdown Preview Handler (`{60789D87-9C3C-44AF-B18C-3DE2C2820ED3}`).
  - **FEA-PREV-MD.render**: Selecting the `.md` file invokes `PowerToys.MarkdownPreviewHandler.exe` without launch error and visibly renders formatted Markdown content in the Preview Pane.

- [ ] **SVG Preview Pane** [ID: FEA-PREV-SVG] [ADMIN: NO]
  Ensure SVG preview is enabled (re-applying the toggle if a third-party handler overrode the HKCU `.svg` preview association), open an owned Explorer window with Preview Pane visible, and select a disposable `.svg` file.
  - **FEA-PREV-SVG.reg**: `HKCR\.svg\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys SVG Preview Handler (`{FCDD4EED-41AA-492F-8A84-31A1546226E0}`).
  - **FEA-PREV-SVG.render**: Selecting the `.svg` file invokes `PowerToys.SvgPreviewHandler.exe` without launch error and visibly renders the vector graphic in the Preview Pane.

- [ ] **PDF Preview Pane** [ID: FEA-PREV-PDF] [ADMIN: NO]
  Enable PDF preview in Settings (shipped default is off), open an owned Explorer window with Preview Pane visible, and select a disposable `.pdf` file.
  - **FEA-PREV-PDF.reg**: `HKCR\.pdf\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys PDF Preview Handler (`{A5A41CC7-02CB-41D4-8C9B-9087040D6098}`).
  - **FEA-PREV-PDF.render**: Selecting the `.pdf` file invokes `PowerToys.PdfPreviewHandler.exe` without launch error and visibly renders the PDF page in the Preview Pane.

- [ ] **G-code Preview Pane** [ID: FEA-PREV-GCODE] [ADMIN: NO]
  Ensure G-code preview is enabled, open an owned Explorer window with Preview Pane visible, and select a disposable `.gcode` file containing an embedded preview image.
  - **FEA-PREV-GCODE.reg**: `HKCR\.gcode\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys G-code Preview Handler (`{A0257634-8812-4CE8-AF11-FA69ACAEAFAE}`).
  - **FEA-PREV-GCODE.render**: Selecting the `.gcode` file invokes `PowerToys.GcodePreviewHandler.exe` without launch error and visibly renders the G-code preview in the Preview Pane.

- [ ] **Monaco source code Preview Pane** [ID: FEA-PREV-MONACO] [ADMIN: NO]
  Ensure Source code files (Monaco) preview is enabled, open an owned Explorer window with Preview Pane visible, and select a disposable source file (such as `.cpp`).
  - **FEA-PREV-MONACO.reg**: `HKCR\.cpp\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys Monaco Preview Handler (`{D8034CFA-F34B-41FE-AD45-62FCBB52A6DA}`).
  - **FEA-PREV-MONACO.render**: Selecting the source file invokes `PowerToys.MonacoPreviewHandler.exe` without launch error and visibly renders syntax-highlighted code in the Preview Pane.

- [ ] **Binary G-code Preview Pane** [ID: FEA-PREV-BGCODE] [ADMIN: NO]
  Ensure Binary G-code preview is enabled, open an owned Explorer window with Preview Pane visible, and select a disposable `.bgcode` file.
  - **FEA-PREV-BGCODE.reg**: `HKCR\.bgcode\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys Binary G-code Preview Handler (`{0e6d5bdd-d5f8-4692-a089-8bb88cdd37f4}`).
  - **FEA-PREV-BGCODE.render**: Selecting the `.bgcode` file invokes `PowerToys.BgcodePreviewHandler.exe` without launch error and visibly renders the preview in the Preview Pane.

- [ ] **QOI Preview Pane** [ID: FEA-PREV-QOI] [ADMIN: NO]
  Ensure QOI preview is enabled, open an owned Explorer window with Preview Pane visible, and select a disposable `.qoi` image file.
  - **FEA-PREV-QOI.reg**: `HKCR\.qoi\shellex\{8895b1c6-b41f-4c1c-a562-0d564250836f}` resolves to PowerToys QOI Preview Handler (`{729B72CD-B72E-4FE9-BCBF-E954B33FE699}`).
  - **FEA-PREV-QOI.render**: Selecting the `.qoi` file invokes `PowerToys.QoiPreviewHandler.exe` without launch error and visibly renders the QOI image in the Preview Pane.

### Thumbnail providers (Icon Preview)

- [ ] **SVG Icon Preview across sizes and alpha** [ID: FEA-THUMB-SVG] [ADMIN: NO]
  Ensure SVG thumbnails are enabled, place a cold copy of an `.svg` file with transparent background in an owned Explorer folder, and cycle through Extra Large (256), Large (96), and Medium (48) icon views.
  - **FEA-THUMB-SVG.reg**: `HKCR\.svg\shellex\{e357fccd-a995-4576-b01f-234630154e96}` resolves to PowerToys SVG Thumbnail Provider (`{10144713-1526-46C9-88DA-1FB52807A9FF}`).
  - **FEA-THUMB-SVG.sizes**: Windows Shell invokes `PowerToys.SvgThumbnailProvider.exe` without generation error and renders a detailed SVG thumbnail scaling down cleanly across Extra Large, Large, and Medium icon sizes.
  - **FEA-THUMB-SVG.alpha**: Transparent background regions of the `.svg` thumbnail preserve transparency against the Explorer view background rather than rendering as an opaque black fill.

- [ ] **PDF Icon Preview across sizes** [ID: FEA-THUMB-PDF] [ADMIN: NO]
  Enable PDF thumbnails in Settings (shipped default is off), place a cold `.pdf` copy in an owned Explorer folder, and cycle through Extra Large (256), Large (96), and Medium (48) icon views.
  - **FEA-THUMB-PDF.reg**: `HKCR\.pdf\shellex\{e357fccd-a995-4576-b01f-234630154e96}` resolves to PowerToys PDF Thumbnail Provider (`{D8BB9942-93BD-412D-87E4-33FAB214DC1A}`).
  - **FEA-THUMB-PDF.sizes**: Windows Shell invokes `PowerToys.PdfThumbnailProvider.exe` without generation error and renders a detailed PDF thumbnail scaling down cleanly across Extra Large, Large, and Medium icon sizes.

- [ ] **G-code Icon Preview across sizes** [ID: FEA-THUMB-GCODE] [ADMIN: NO]
  Ensure G-code thumbnails are enabled, place a cold `.gcode` copy in an owned Explorer folder, and cycle through Extra Large (256), Large (96), and Medium (48) icon views.
  - **FEA-THUMB-GCODE.reg**: `HKCR\.gcode\shellex\{e357fccd-a995-4576-b01f-234630154e96}` resolves to PowerToys G-code Thumbnail Provider (`{F2847CBE-CD03-4C83-A359-1A8052C1B9D5}`).
  - **FEA-THUMB-GCODE.sizes**: Windows Shell invokes `PowerToys.GcodeThumbnailProvider.exe` without generation error and renders a detailed thumbnail across Extra Large, Large, and Medium icon sizes.

- [ ] **STL Icon Preview across sizes** [ID: FEA-THUMB-STL] [ADMIN: NO]
  Ensure STL thumbnails are enabled, place a cold `.stl` copy in an owned Explorer folder, and cycle through Extra Large (256), Large (96), and Medium (48) icon views.
  - **FEA-THUMB-STL.reg**: `HKCR\.stl\shellex\{e357fccd-a995-4576-b01f-234630154e96}` resolves to PowerToys STL Thumbnail Provider (`{77257004-6F25-4521-B602-50ECC6EC62A6}`).
  - **FEA-THUMB-STL.sizes**: Windows Shell invokes `PowerToys.StlThumbnailProvider.exe` without generation error and renders a detailed 3D mesh thumbnail across Extra Large, Large, and Medium icon sizes.

- [ ] **Binary G-code Icon Preview across sizes** [ID: FEA-THUMB-BGCODE] [ADMIN: NO]
  Ensure Binary G-code thumbnails are enabled, place a cold `.bgcode` copy in an owned Explorer folder, and cycle through Extra Large (256), Large (96), and Medium (48) icon views.
  - **FEA-THUMB-BGCODE.reg**: `HKCR\.bgcode\shellex\{e357fccd-a995-4576-b01f-234630154e96}` resolves to PowerToys Binary G-code Thumbnail Provider (`{5c93a1e4-99d0-4fb3-991c-6c296a27be21}`).
  - **FEA-THUMB-BGCODE.sizes**: Windows Shell invokes `PowerToys.BgcodeThumbnailProvider.exe` without generation error and renders a detailed thumbnail across Extra Large, Large, and Medium icon sizes.

- [ ] **QOI Icon Preview across sizes** [ID: FEA-THUMB-QOI] [ADMIN: NO]
  Ensure QOI thumbnails are enabled, place a cold `.qoi` copy in an owned Explorer folder, and cycle through Extra Large (256), Large (96), and Medium (48) icon views.
  - **FEA-THUMB-QOI.reg**: `HKCR\.qoi\shellex\{e357fccd-a995-4576-b01f-234630154e96}` resolves to PowerToys QOI Thumbnail Provider (`{AD856B15-D25E-4008-AFB7-AFAA55586188}`).
  - **FEA-THUMB-QOI.sizes**: Windows Shell invokes `PowerToys.QoiThumbnailProvider.exe` without generation error and renders a detailed QOI thumbnail across Extra Large, Large, and Medium icon sizes.

### Disabling Preview Pane and Icon Preview

- [ ] **Disable Preview Pane toggles** [ID: FEA-DISABLE-PREV] [ADMIN: NO]
  Turn off the Preview Pane toggles in Settings (`Markdown`, `SVG`, `PDF`, `G-code`, `Source code files (Monaco)`, `Binary G-code`, `QOI`) and also turn off the corresponding Icon Preview toggles (`G-code`, `Binary G-code`, `QOI`, `STL`) so Explorer does not fall back to displaying PowerToys-generated thumbnails in the Preview Pane. Open a fresh owned Explorer window with Preview Pane visible and select disposable files of each type.
  - **FEA-DISABLE-PREV.md**: PowerToys Markdown preview handler is unregistered from `HKCU` and selecting a `.md` file does not invoke `PowerToys.MarkdownPreviewHandler.exe` or show PowerToys Markdown preview content.
  - **FEA-DISABLE-PREV.svg**: PowerToys SVG preview handler is unregistered from `HKCU` and selecting an `.svg` file does not invoke `PowerToys.SvgPreviewHandler.exe`.
  - **FEA-DISABLE-PREV.pdf**: PowerToys PDF preview handler is unregistered from `HKCU` and selecting a `.pdf` file does not invoke `PowerToys.PdfPreviewHandler.exe`.
  - **FEA-DISABLE-PREV.gcode**: PowerToys G-code preview handler is unregistered from `HKCU` and selecting a `.gcode` file does not invoke `PowerToys.GcodePreviewHandler.exe` or show preview content.
  - **FEA-DISABLE-PREV.monaco**: PowerToys Monaco preview handler is unregistered from `HKCU` and selecting a `.cpp` file does not invoke `PowerToys.MonacoPreviewHandler.exe` (shows no preview or the default non-Monaco previewer).
  - **FEA-DISABLE-PREV.bgcode**: PowerToys Binary G-code preview handler is unregistered from `HKCU` and selecting a `.bgcode` file does not invoke `PowerToys.BgcodePreviewHandler.exe` or show preview content.
  - **FEA-DISABLE-PREV.qoi**: PowerToys QOI preview handler is unregistered from `HKCU` and selecting a `.qoi` file does not invoke `PowerToys.QoiPreviewHandler.exe` or show preview content.
  - **FEA-DISABLE-PREV.stl-no-preview**: With STL thumbnails also off, selecting a cold `.stl` copy shows no PowerToys preview and does not invoke `PowerToys.StlThumbnailProvider.exe`.

- [ ] **Disable Icon Preview toggles** [ID: FEA-DISABLE-THUMB] [ADMIN: NO]
  Turn off the Icon Preview toggles in Settings (`SVG`, `PDF`, `G-code`, `Binary G-code`, `QOI`, `STL`). Copy an owned `.svg` file and a cold `.stl` file to new unique filenames so cached thumbnails are bypassed, and inspect them in Extra Large Icons view in a fresh owned Explorer window.
  - **FEA-DISABLE-THUMB.reg-removed**: None of the six thumbnail provider CLSIDs remain registered under `HKCU\Software\Classes\<ext>\shellex\{e357fccd-a995-4576-b01f-234630154e96}`.
  - **FEA-DISABLE-THUMB.svg-copy-generic**: `HKCR\.svg\shellex\{e357fccd-a995-4576-b01f-234630154e96}` no longer resolves to PowerToys (`{10144713-1526-46C9-88DA-1FB52807A9FF}`), the newly copied `.svg` file does not invoke `PowerToys.SvgThumbnailProvider.exe`, and Explorer displays the generic SVG icon (or a pre-existing non-PowerToys `HKLM` thumbnail provider if installed).
  - **FEA-DISABLE-THUMB.stl-copy-generic**: `HKCR\.stl\shellex\{e357fccd-a995-4576-b01f-234630154e96}` no longer resolves to PowerToys (`{77257004-6F25-4521-B602-50ECC6EC62A6}`), the newly copied `.stl` file does not invoke `PowerToys.StlThumbnailProvider.exe`, and Explorer displays a generic file icon (or a pre-existing non-PowerToys `HKLM` thumbnail provider if installed).

### Handler options and security

- [ ] **Markdown local image rendering and path safety** [ID: FEA-MD-LOCAL-IMAGES] [ADMIN: NO]
  With Markdown preview enabled, create an owned folder inside the run workspace containing a Markdown file referencing a relative local PNG image (`images/test.png`), create and verify a valid PNG at `../outside.png` outside that Markdown folder (still inside the owned workspace), and add a second Markdown file referencing `../outside.png` and an external HTTPS image. Toggle "Show local images" under the Markdown Settings expander.
  - **FEA-MD-LOCAL-IMAGES.default-off**: With "Show local images" off (default), previewing the local-image Markdown file blocks the image and displays the blocked-image info bar.
  - **FEA-MD-LOCAL-IMAGES.enabled-local**: Enabling "Show local images" persists `md-previewer-local-images-setting=true` and a fresh preview of the local-image Markdown file renders the local PNG without the blocked-image info bar.
  - **FEA-MD-LOCAL-IMAGES.traversal-blocked**: With "Show local images" enabled and `../outside.png` verified on disk, previewing the Markdown file referencing `../outside.png` and an `https://` image still blocks both images rather than leaking the outside PNG or fetching remote content.

- [ ] **Large multi-byte UTF-8 Markdown preview** [ID: FEA-MD-LARGE-UTF8] [ADMIN: NO]
  With Markdown preview enabled, create a disposable `.md` file containing multi-byte UTF-8 characters (such as CJK text) whose UTF-8 byte size exceeds 2 MB while its UTF-16 character count remains below 1.5 million. Select it in an owned Explorer Preview Pane and confirm `PowerToys.MarkdownPreviewHandler.exe` renders via the temp-file fallback without crashing or displaying an error state.

- [ ] **Handler visual options in Settings** [ID: FEA-SETTINGS-OPTIONS] [ADMIN: NO]
  Exercise Settings sub-options under File Explorer Add-ons and verify persistence and visible effect, then restore original values.
  - **FEA-SETTINGS-OPTIONS.svg-bg**: Changing SVG Preview Color mode to `Solid color` (showing the `Color` card) and `Checkered pattern` (showing the `Checkered shade` card) updates `svg-previewer-background-color-mode` in `File Explorer\settings.json` and visibly changes the background of a fresh `.svg` preview.
  - **FEA-SETTINGS-OPTIONS.monaco-opts**: Toggling Monaco sub-options (Word wrap, Try format, Sticky scroll, Minimap) and updating Font size persists all changed keys in `File Explorer\settings.json` and retains them after navigating away and back to the page.
  - **FEA-SETTINGS-OPTIONS.stl-color**: Changing the STL thumbnail model color updates `stl-thumbnail-color-setting` in `File Explorer\settings.json` and renders a cold `.stl` copy in the newly configured color.

### Group Policy (GPO)

- [ ] **Disable Markdown Preview via Group Policy** [ID: FEA-GPO-MD] [ADMIN: YES]
  Capture the original existence, value kind, and data of `HKLM\SOFTWARE\Policies\PowerToys\ConfigureEnabledUtilityFileExplorerMarkdownPreview`, set it (`REG_DWORD`) to `0`, restart PowerToys Runner via the authorized restart flow, then inspect Explorer Preview Pane and Settings. Restore the original policy value (deleting it only if originally absent) and restart PowerToys before restoring Settings/registry state.
  - **FEA-GPO-MD.no-preview**: Markdown preview handler is unregistered/blocked and selecting a `.md` file in Explorer Preview Pane shows no PowerToys Markdown preview (or displays the GPO-disabled notice if invoked directly).
  - **FEA-GPO-MD.settings-locked**: PowerToys Settings File Explorer Add-ons page shows Markdown Preview turned off, disabled by Group Policy, with the GPO informational banner visible.
