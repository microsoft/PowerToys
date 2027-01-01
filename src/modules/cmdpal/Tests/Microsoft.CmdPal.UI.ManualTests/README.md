# Manual selection checks

This suite is launched manually, outside CI test execution and the repository's UI automation suites. It loads the compiled CmdPal `ListItemsView` and `ListPage` in a native WinUI window to check real list/grid selection events, the dispatcher, scrolling, and Frame Back navigation. It does not install a package or launch or terminate another CmdPal instance.

Run on an interactive Windows desktop with the repository's Visual Studio and .NET prerequisites. The project is excluded from automatic MSBuild test execution because it requires a desktop.

From this project directory, build with the repository wrapper, then run VSTest after the build succeeds:

```powershell
& ..\..\..\..\..\tools\build\build.ps1 -Path . -Platform x64 -Configuration Debug
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }

$vs = & "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -property installationPath
& "$vs\Common7\IDE\Extensions\TestPlatform\vstest.console.exe" `
    ..\..\..\..\..\x64\Debug\WinUI3Apps\CmdPal\tests\manual\Microsoft.CmdPal.UI.ManualTests.dll `
    /TestCaseFilter:TestCategory=Manual /Logger:trx
```

The build embeds WinUI activation metadata in the private output copy of `testhost.exe` and copies the production XAML resources. Run the built DLL through VSTest so that host and its manifest are used.

Coverage includes consumed first-result resets followed by LoadMore, Home's late-result tracking, acknowledgement after direct selection, null-to-same-item reselection, a queued grid reset cancelled by user selection, and Back during deferred or interrupted publication.

# Manual backdrop edge checks

Use a dark desktop and a light theme for contrast. Check the live surfaces as well as the Theme Builder preview, which renders acrylic differently.

1. Place the dock at the top of a dark desktop with at least one item in the center group.
2. In Theme Builder, choose **Adaptive islands** and **S-curve** for the dock. Give the center island a light **Acrylic** fill and set **Border thickness** to zero. Apply the theme.
3. Capture the dock at native resolution. Zoom in on both ends of the center island. The curved edges should contain partially blended pixels, and the straight edge should meet the display without a gap.
4. Add a one-pixel border and reapply. Check that the outline follows the fill and that text and icons stay sharp.
5. Repeat with rounded and capsule ends. For **Screen edge**, check that only the open end is rounded when the attached corners are square. Check a vertical dock as well.
6. Open a rounded palette with acrylic, solid and Mica backgrounds. Expand and collapse the compact palette. Switch to square corners and back. Check for smooth curves, sharp square corners and a fill that follows the card size.
7. Open, dismiss and reopen a dock item's context menu and a dock page. Check the corners after the opening animation finishes.

# Manual motion checks

1. Enable animation effects in Windows. In Command Palette **Settings > Personalization**, select **Compact search box**. Under **Animations**, turn on **Palette window, details pane and dock** and turn off **Page navigation**.
2. Open the palette, press Down, type a query and clear it. The card should grow and shrink below the search field. Check that the caret stays in place and rows appear and disappear immediately.
3. Move between items with and without details. Only opening and closing the pane should fade. Changing the selection while details remain visible should replace the content without a fade. Reverse direction during a fade and check the final selection.
4. Dismiss with Escape and immediately reopen with the hotkey. Check that the palette stays open and accepts input. Invoke a paste command into a text editor and verify the editor receives it.
5. Switch between a full-width dock, acrylic islands and an edge-attached theme. Check the outline, labels and icons together during the transition. Repeat with a vertical dock and monitors at different scales. Changing only the flyout should leave the dock steady.
6. Repeat with both animation options off, then with only Windows animation effects off. The dock should switch directly to the finished layout. The palette and details pane should open and close without fading.

## Page navigation

1. In compact mode, open a content page that fetches its contents asynchronously, such as Random Dad Joke. Home should stay visible until the first content arrives or the 650 ms wait expires. Keep the current height while loading, then check for one smooth resize to fit the content and command bar. The progress bar should stay hidden for fast loads and appear for slow loads.
2. Press Escape during loading, then again after reopening and waiting for content. Both returns should restore the Home query, selection and keyboard focus without a slide, leftover progress bar or delayed focus change.
3. Switch on **Page navigation** and turn off **Palette window, details pane and dock**. Open a populated list page and return. Only the page body should fade in. Verify both directions with Windows animation effects off and repeat in full-size mode.
4. Repeat with short and scrolling content. With palette animations off, the compact card should resize once without animating. Full-size mode should retain its height. In compact mode, press Escape during a resize and verify that the card returns to Home without a delayed shrink.

## Compact palette frame checks

1. Use a strongly tinted acrylic background, rounded corners and a contrasting desktop. Turn off the quick access shelf and leave the search field empty.
2. Record the palette area at the display refresh rate. Summon the palette, press Down to expand, then click outside to dismiss. Repeat so the second summon follows an expanded session.
3. Step through both summons. The first visible frame should show the compact card with its rounded bottom edge. Check for a solid fallback color, missing fill, or a leftover strip of results. The background and search field should fade in together.
4. Step through expansion. Both sides of the backdrop should stay at the border, the search field should stay anchored, and the command bar should appear at the bottom without sliding through the results.
5. Interrupt expansion by clearing a query or dismissing the palette. Reopen and expand again. Check that the card, results and command bar reach their expected sizes. Repeat with animations disabled.
6. Type a query, clear it and type a replacement within 100 ms. Results should update immediately and the card should stay expanded. Clear it again and wait for one collapse. Repeat with Down during the delay to keep the list open. Repeat while providers are busy and check that queued input cancels the collapse even if filtering has not caught up.
7. Check the first expansion after restarting CmdPal. Look for intermediate card heights while icons load. Step through collapse, including the frame before the card starts shrinking. The acrylic corners should keep their radius and the rounded bottom edge should stay visible without jumping back to full height.
