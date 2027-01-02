# Input Highlighter

Input Highlighter visualizes mouse clicks by displaying a highlight effect around the cursor, and can show the keys that are pressed.

It was called Mouse Highlighter until it got keystrokes. Only the display name changed: the module key, DLL, settings file, policy, events and telemetry still use `MouseHighlighter`, so existing settings and policies keep working.

## Implementation

Input Highlighter runs within the PowerToys Runner process and draws everything on one transparent, click-through overlay window.

### Key Files
- `src/modules/MouseUtils/MouseHighlighter/MouseHighlighter.cpp` - Contains the main implementation
- Key function: `WndProc` - Handles window messages and mouse events
- `src/modules/MouseUtils/MouseHighlighter/Keystrokes/` - Contains the keystroke code (see [Keystrokes](#keystrokes))
- `src/settings-ui/Settings.UI/SettingsXAML/Views/InputHighlighterPage.xaml` - Settings page

### Enabling Process

When the utility is enabled:

1. A background thread is created to run the mouse highlighter logic asynchronously:
   ```cpp
   std::thread([=]() { MouseHighlighterMain(m_hModule, m_highlightSettings); }).detach();
   ```

2. The Highlighter instance is initialized and configured with user settings:
   ```cpp
   Highlighter highlighter;
   Highlighter::instance = &highlighter;
   highlighter.ApplySettings(settings);
   highlighter.MyRegisterClass(hInstance);
   ```

3. A highlighter window is created:
   ```cpp
   instance->CreateHighlighter();
   ```

4. The utility:
   - Registers a custom window class 
   - Creates a transparent window for drawing visuals
   - Handles the `WM_CREATE` message to initialize the Windows Composition API (Compositor, visuals, and target)

### Activation Process

The activation process works as follows:

1. **Shortcut Detection**
   - The system detects when the activation shortcut is pressed
   - A global hotkey listener (registered with `RegisterHotKey` or similar hook) detects the shortcut

2. **Message Transmission**
   - A message (like `WM_SWITCH_ACTIVATION_MODE`) is sent to the highlighter window via `PostMessage()` or `SendMessage()`

3. **Window Procedure Handling**
   - The `WndProc` of the highlighter window receives the message and toggles between start and stop drawing modes:
     ```cpp
     case WM_SWITCH_ACTIVATION_MODE:
         if (instance->m_visible)
             instance->StopDrawing();
         else
             instance->StartDrawing();
     ```

4. **Drawing Activation**
   - If turning ON, `StartDrawing()` is called, which:
     - Moves the highlighter window to the topmost position
     - Slightly offsets the size to avoid transparency bugs
     - Shows the transparent drawing window
     - Hooks into global mouse events
     - Starts drawing visual feedback around the mouse

   - If turning OFF, `StopDrawing()` is called, which:
     - Hides the drawing window
     - Removes the mouse hook
     - Stops rendering highlighter visuals

### Drawing Process

When the mouse highlighter is active:
1. A low-level mouse hook detects mouse button events
2. On click, the highlighter draws a circle (or other configured visual) at the cursor position
3. The visual effect fades over time according to user settings
4. Each click can be configured to show different colors based on the mouse button used

### Keystrokes

Keystrokes are off by default. When they are on, they follow the same activation shortcut as the mouse highlight.

| File | Responsibility |
|------|----------------|
| `KeyboardCapture` | Owns a thread with the low-level keyboard hook, and translates and filters keys outside the hook callback |
| `KeystrokeTranslator` | Finds the character a key types in the focused app's keyboard layout |
| `PasswordFieldDetector` | Tells whether the focused field is a password field |
| `KeystrokeProcessor` | Decides what is visible for each display mode, and when it expires |
| `KeystrokeFormatter` | Names keys and combinations |
| `KeystrokeRenderer` | Draws the entries with Direct2D, DirectWrite and Windows.UI.Composition |

The formatter, processor and translator don't depend on windows or hooks, and are covered by `MouseHighlighter.UnitTests`.

Things to keep in mind when changing this code:

- The hook callback only records the key and returns. Anything slow there delays typing in every app.
- `ToUnicodeEx` normally changes the dead key state that the focused app needs, so the translator asks it not to and combines dead keys itself.
- AltGr arrives as Ctrl + Alt. The translator reports the character it types, not a shortcut.
- The pressed state of modifiers comes from `GetAsyncKeyState`, because the hook thread doesn't own the focused app's input.
- Keys sent by Keyboard Manager to cancel a remapped key are ignored, so a remapped key is shown once.
- Keys are never logged, stored or sent in telemetry.

#### Password fields

Keys that reveal text are dropped while a password field has focus. The detector looks for an edit control with the `ES_PASSWORD` style, and then for the UI Automation `IsPassword` property. If UI Automation doesn't answer in time, the keys are dropped.

This is best effort: apps that don't report their password fields, and password prompts in a console, can't be recognized. Settings says so next to the toggle.

#### Extra shortcuts

There are two optional shortcuts, for the next monitor and the next display mode. They aren't set by default. Their choice lasts until the highlighter is turned off. The utility's own shortcuts are not shown as keystrokes; shortcuts of other utilities are. The order of `HotkeyId` in `dllmain.cpp` must match `MouseHighlighterSettings.GetAllHotkeyAccessors()`.

## Debugging

To debug Input Highlighter:
- Attach to the PowerToys Runner process directly
- Set breakpoints in the `MouseHighlighter.cpp` file
- Be aware that visual effects may appear different or stuttery during debugging due to the debugger's overhead

## Known Issues

- There is a reported bug where the highlight color stays on after toggling opacity to 0
- This issue has been present for more than six months and can still be reproduced in recent PowerToys releases
