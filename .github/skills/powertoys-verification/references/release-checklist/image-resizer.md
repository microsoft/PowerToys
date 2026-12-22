# Image Resizer - PowerToys release checklist

## Legend

- `[ID: ...]` identifies a scenario or required observation.
- `[ADMIN: NO]` means the smoke runs as a standard user.

## Fixtures & conventions

Use one disposable 1200×800 JPEG and the default **Small** preset (854×480,
Fit). Record the original source bytes. Restore any settings changed through
the UI and remove only the owned image files.

Use the [scenario-to-control map](../modules/image-resizer.md#recipes) for
interaction and the [18 targeted checks](../modules/image-resizer-targeted-checks.md)
when automated replacement evidence is missing. This smoke does not sign off
those checks.

## Image Resizer (1 item)

### Explorer launch and output

- [ ] **Explorer launch and resize** [ID: IR-SMOKE] [ADMIN: NO]
  On an enabled installation, invoke **Resize with Image Resizer** from the Explorer file menu, select **Small** in copy mode, and press **Resize**.
  - **IR-SMOKE.entry**: The real Explorer menu opens the Image Resizer window for the selected image. Direct EXE launch is not a substitute.
  - **IR-SMOKE.output**: Exactly one new `<name> (Small).jpg` decodes to 720×480.
  - **IR-SMOKE.source**: The source bytes match the original.
