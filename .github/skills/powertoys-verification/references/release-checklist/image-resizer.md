# Image Resizer - PowerToys release checklist

- [ ] **[ADMIN: NO]** (L310) On an enabled Image Resizer installation, right-click one disposable 1200×800 JPEG in Explorer and invoke **Resize with Image Resizer**. Confirm that the **Image Resizer** window opens for the image. Choose the default **Small** preset (854×480, Fit) in copy mode and press **Resize**. Confirm one new `<name> (Small).jpg` decodes to 720×480 and the source bytes are unchanged.

Use the [Image Resizer scenario-to-control map](../modules/image-resizer.md#recipes)
for the Explorer entry point and output checks. Do not substitute direct EXE
launch for this smoke. Restore any settings changed through the UI and clean
up only the owned fixture files.

The [18 targeted checks](../modules/image-resizer-targeted-checks.md) retain
the original acceptance criteria. The smoke does not sign off those checks:
use matching automated results, or run the affected targeted checks when
replacement evidence is missing.
