// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Globalization;

using ManagedCommon;
using PowerAccent.Common;
using PowerAccent.Core.Services;
using PowerAccent.Core.Tools;
using PowerToys.PowerAccentKeyboardService;
using LetterKey = PowerToys.PowerAccentKeyboardService.LetterKey;
using PowerAccentActivationKey = Microsoft.PowerToys.Settings.UI.Library.Enumerations.PowerAccentActivationKey;

namespace PowerAccent.Core;

public partial class PowerAccent : IDisposable
{
    private readonly SettingsService _settingService;

    // Keys that show a description (like dashes) when ShowCharacterInfoSetting is 1
    private readonly LetterKey[] _letterKeysShowingDescription = new LetterKey[] { LetterKey.VK_O };
    private const double ScreenMinPadding = 150;

    private readonly DelayedDisplayState _displayState = new();
    private string[] _characters = Array.Empty<string>();
    private string[] _characterDescriptions = Array.Empty<string>();
    private int _selectedIndex = -1;
    private bool _showUnicodeDescription;
    private bool _initialShiftState; // Was shift held down when the toolbar was summoned?

    public LetterKey[] LetterKeysShowingDescription => _letterKeysShowingDescription;

    public bool ShowUnicodeDescription => _showUnicodeDescription;

    public string[] CharacterDescriptions => _characterDescriptions;

    public event Action<bool, string[]> OnChangeDisplay;

    public event Action<int, string> OnSelectCharacter;

    private readonly KeyboardListener _keyboardListener;

    private readonly CharactersUsageInfo _usageInfo;

    private readonly Action<Action> _runOnUiThread;

    public PowerAccent(Action<Action> runOnUiThread)
    {
        _runOnUiThread = runOnUiThread ?? throw new ArgumentNullException(nameof(runOnUiThread));

        Logger.InitializeLogger("\\QuickAccent\\Logs");

        _keyboardListener = new KeyboardListener();
        _keyboardListener.InitHook();
        _settingService = new SettingsService(_keyboardListener);
        _usageInfo = new CharactersUsageInfo(() => _settingService.SortByUsageFrequency);
        _settingService.UsageFrequencySortingEnabled += _usageInfo.ResumeCheckpoint;

        // Settings may have changed while the usage history was being loaded.
        _usageInfo.ResumeCheckpoint();

        SetEvents();
    }

    private void SetEvents()
    {
        _keyboardListener.SetShowToolbarEvent(new PowerToys.PowerAccentKeyboardService.ShowToolbar((LetterKey letterKey, int displayDelay) =>
        {
            _runOnUiThread(() =>
            {
                ShowToolbar(letterKey, displayDelay);
            });
        }));

        _keyboardListener.SetCancelToolbarEvent(new PowerToys.PowerAccentKeyboardService.CancelToolbar(() =>
        {
            _runOnUiThread(CancelToolbar);
        }));

        _keyboardListener.SetHideToolbarEvent(new PowerToys.PowerAccentKeyboardService.HideToolbar((InputType inputType) =>
        {
            _runOnUiThread(() =>
            {
                SendInputAndHideToolbar(inputType);
            });
        }));

        _keyboardListener.SetNextCharEvent(new PowerToys.PowerAccentKeyboardService.NextChar((TriggerKey triggerKey, bool shiftPressed) =>
        {
            _runOnUiThread(() =>
            {
                ProcessNextChar(triggerKey, shiftPressed);
            });
        }));

        _keyboardListener.SetIsLanguageLetterDelegate(new PowerToys.PowerAccentKeyboardService.IsLanguageLetter((LetterKey letterKey, out bool result) =>
        {
            result = CharacterMappings.GetCharacters(letterKey, _settingService.SelectedLang).Length > 0;
        }));
    }

    private void ShowToolbar(LetterKey letterKey, int displayDelay)
    {
        // Each summon gets a generation id so a delayed render queued by an earlier
        // press can't fire for a newer one (or after the toolbar was hidden).
        var pendingDisplay = _displayState.Begin(displayDelay);

        // Character data must be ready before the native listener accepts navigation. This also
        // keeps an in-progress gesture coherent if the configured hold duration changes.
        PrepareCharacters(letterKey);

        Task.Delay(pendingDisplay.Delay).ContinueWith(
        t =>
        {
            if (_displayState.ShouldShow(pendingDisplay))
            {
                OnChangeDisplay?.Invoke(true, _characters);
            }
        },
        TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void CancelToolbar()
    {
        _displayState.Cancel();
        _characters = Array.Empty<string>();
        _selectedIndex = -1;
        OnChangeDisplay?.Invoke(false, null);
    }

    private void PrepareCharacters(LetterKey letterKey)
    {
        _initialShiftState = WindowsFunctions.IsShiftState();
        _characters = GetCharacters(letterKey);
        _showUnicodeDescription = _settingService.ShowUnicodeDescription;
        _characterDescriptions = GetCharacterDescriptions(_characters, _showUnicodeDescription);
    }

    private string[] GetCharacters(LetterKey letterKey)
    {
        var characters = CharacterMappings.GetCharacters(letterKey, _settingService.SelectedLang);
        bool sortByUsage = _settingService.SortByUsageFrequency;
        if (!sortByUsage)
        {
            _usageInfo.Clear();
        }

        return RankCharacters(
            characters,
            WindowsFunctions.IsCapsLockState() || WindowsFunctions.IsShiftState(),
            sortByUsage,
            _usageInfo.SortByUsage);
    }

    internal static string[] RankCharacters(string[] characters, bool uppercase, bool sortByUsage, Func<string, uint> frequency, Func<string, long> lastUsed)
    {
        return RankCharacters(
            characters,
            uppercase,
            sortByUsage,
            candidates => candidates.OrderByDescending(frequency).ThenByDescending(lastUsed).ToArray());
    }

    internal static string[] RankCharacters(string[] characters, bool uppercase, bool sortByUsage, Func<string[], string[]> sort)
    {
        if (uppercase)
        {
            characters = ToUpper(characters);

            if (sortByUsage)
            {
                // Some lowercase letters share an uppercase form (σ and ς both become Σ).
                // Keep the first in mapping order so the usage sort does not stack duplicates.
                characters = characters.Distinct().ToArray();
            }
        }

        return sortByUsage ? sort(characters) : characters;
    }

    private static string GetCharacterDescription(string character)
    {
        // TODO: Zero-width joiners (U+200D) and variation selectors (U+FE0F, etc.) currently show
        // up as their own entries in the description (e.g. for complex emoji sequences). In the
        // future, when we support arbitrary user-defined sequences, we will want to filter these
        // out for display purposes, since they're not meaningful to users even though they're
        // technically part of the code point sequence.
        if (string.IsNullOrEmpty(character))
        {
            return string.Empty;
        }

        // Enumerate code points manually to handle surrogate pairs and combining sequences
        // correctly. For example, "°C" is a two-code-point string (U+00B0 + U+0043) but should
        // be treated as a single character for description purposes.
        var codePointInfo = new List<(int CodePoint, string Str, string Name)>();
        for (int i = 0; i < character.Length;)
        {
            int codePoint = char.ConvertToUtf32(character, i);
            string codePointString = char.ConvertFromUtf32(codePoint);
            string name = UnicodeHelper.GetCharacterName(codePointString) ?? string.Empty;
            codePointInfo.Add((codePoint, codePointString, name));
            i += char.IsHighSurrogate(character[i]) ? 2 : 1;
        }

        if (codePointInfo.Count == 1)
        {
            return string.Format(
                CultureInfo.InvariantCulture, "(U+{0:X4}) {1}", codePointInfo[0].CodePoint, codePointInfo[0].Name);
        }

        // Multiple code points. Build the description string with each code point's information.
        string displayTextAndCodes = string.Join(" - ", codePointInfo.Select(info =>
            string.Format(CultureInfo.InvariantCulture, "{0}: (U+{1:X4})", info.Str, info.CodePoint)));

        string names = string.Join(", ", codePointInfo.Select(info => info.Name));

        return string.Format(CultureInfo.InvariantCulture, "{0}: {1}", displayTextAndCodes, names);
    }

    // Avoid cold-loading ICU on the keyboard-hook thread for metadata the UI will not show.
    internal static string[] GetCharacterDescriptions(string[] characters, bool showDescriptions) =>
        showDescriptions ? Array.ConvertAll(characters, GetCharacterDescription) : Array.Empty<string>();

    private void SendInputAndHideToolbar(InputType inputType)
    {
        switch (inputType)
        {
            case InputType.Space:
                {
                    WindowsFunctions.Insert(" ");
                    break;
                }

            case InputType.Right:
                {
                    WindowsFunctions.SendArrowKey(left: false);
                    break;
                }

            case InputType.Left:
                {
                    WindowsFunctions.SendArrowKey(left: true);
                    break;
                }

            case InputType.Char:
                {
                    if (_selectedIndex != -1)
                    {
                        WindowsFunctions.Insert(_characters[_selectedIndex], true);

                        if (_settingService.SortByUsageFrequency)
                        {
                            _usageInfo.IncrementUsageFrequency(_characters[_selectedIndex]);
                        }
                    }

                    break;
                }
        }

        _keyboardListener.ForceReset();
        OnChangeDisplay?.Invoke(false, null);
        _selectedIndex = -1;
        _displayState.Cancel();
    }

    private void ProcessNextChar(TriggerKey triggerKey, bool shiftPressed)
    {
        // Ignore navigation after cancellation or reset, when there is nothing to select.
        if (_characters.Length == 0)
        {
            return;
        }

        // Use an async hardware check as a fallback in case the keyboard hook misses a
        // quick Shift press. If the popup was opened while holding Shift (e.g., typing a
        // capital letter), ignore the hardware check so we don't accidentally trigger a
        // backwards navigation.
        bool isHardwareShiftPressed = WindowsFunctions.IsShiftState() && !_initialShiftState;
        shiftPressed = shiftPressed || isHardwareShiftPressed;

        if (_displayState.IsVisible && _selectedIndex == -1)
        {
            if (triggerKey == TriggerKey.Space)
            {
                _selectedIndex = shiftPressed ? (_characters.Length - 1) : 0;
            }
            else if (_settingService.StartSelectionFromTheLeft)
            {
                _selectedIndex = 0;
            }
            else if (triggerKey == TriggerKey.Left)
            {
                _selectedIndex = (_characters.Length / 2) - 1;
            }
            else if (triggerKey == TriggerKey.Right)
            {
                _selectedIndex = _characters.Length / 2;
            }

            if (_selectedIndex < 0)
            {
                _selectedIndex = 0;
            }

            if (_selectedIndex > _characters.Length - 1)
            {
                _selectedIndex = _characters.Length - 1;
            }

            OnSelectCharacter?.Invoke(_selectedIndex, _characters[_selectedIndex]);
            return;
        }

        if (triggerKey == TriggerKey.Space)
        {
            if (shiftPressed)
            {
                if (_selectedIndex == 0)
                {
                    _selectedIndex = _characters.Length - 1;
                }
                else
                {
                    --_selectedIndex;
                }
            }
            else
            {
                if (_selectedIndex < _characters.Length - 1)
                {
                    ++_selectedIndex;
                }
                else
                {
                    _selectedIndex = 0;
                }
            }
        }

        if (triggerKey == TriggerKey.Left)
        {
            --_selectedIndex;
        }

        if (triggerKey == TriggerKey.Right)
        {
            ++_selectedIndex;
        }

        // Wrap around at beginning and end of _selectedIndex range
        if (_selectedIndex < 0)
        {
            _selectedIndex = _characters.Length - 1;
        }

        if (_selectedIndex > _characters.Length - 1)
        {
            _selectedIndex = 0;
        }

        OnSelectCharacter?.Invoke(_selectedIndex, _characters[_selectedIndex]);
    }

    /// <summary>
    /// Calculates the coordinates at which a window of the specified size should be
    /// displayed, based on the current display settings and user preferences.
    /// </summary>
    /// <remarks>The calculated coordinates take into account the active display's
    /// location, size, DPI, and the user's configured position preferences.</remarks>
    /// <param name="window">The size of the window for which to calculate display
    /// coordinates.</param>
    /// <returns>A point representing the top-left coordinates where the window should be
    /// positioned on the active display, in physical/raw coordinates suitable for Win32
    /// APIs like SetWindowPos.</returns>
    public Point GetDisplayCoordinates(Size window)
    {
        (Point Location, Size Size, double Dpi) activeDisplay = WindowsFunctions.GetActiveDisplay();
        Rect screen = new(activeDisplay.Location, activeDisplay.Size);
        Position position = _settingService.Position;

        return Calculation.GetRawCoordinatesFromPosition(position, screen, window, activeDisplay.Dpi);
    }

    /// <summary>
    /// Gets the maximum width for the toolbar display based on the active screen
    /// dimensions.
    /// </summary>
    /// <returns>The maximum width in DIPs (device-independent pixels), accounting for
    /// screen padding.</returns>
    /// <remarks>Private on purpose: the toolbar width must go through
    /// <see cref="GetDisplayWidth"/> so the measured content width is always applied.</remarks>
    private double GetDisplayMaxWidth()
    {
        // activeDisplay.Size.Width is in raw physical pixels; divide by the DPI scale to
        // convert to DIPs (device-independent pixels), since ScreenMinPadding and the
        // consuming window width are both expressed in DIPs.
        var activeDisplay = WindowsFunctions.GetActiveDisplay();
        return (activeDisplay.Size.Width / activeDisplay.Dpi) - ScreenMinPadding;
    }

    /// <summary>
    /// Calculates the width the toolbar should be given on the active display.
    /// </summary>
    /// <remarks>The caller measures its own character list and passes the result in; this
    /// applies the minimum-cell-width floor, the description row's minimum width and the
    /// active display's maximum width.</remarks>
    /// <param name="measuredContentWidth">Width the character list needs, in DIPs; 0 when it
    /// could not be measured yet.</param>
    /// <param name="itemCount">Number of accent characters in the bar.</param>
    /// <param name="minItemWidth">Minimum width of a single accent cell, in DIPs.</param>
    /// <param name="chromeWidth">Width taken up outside the character list, in DIPs.</param>
    /// <param name="descriptionMinWidth">Minimum width of the bar while the Unicode description
    /// row is shown, in DIPs; 0 while that row is hidden.</param>
    /// <returns>The toolbar width in DIPs.</returns>
    public double GetDisplayWidth(
        double measuredContentWidth,
        int itemCount,
        double minItemWidth,
        double chromeWidth,
        double descriptionMinWidth)
    {
        return Calculation.GetToolbarWidth(
            measuredContentWidth,
            itemCount,
            minItemWidth,
            chromeWidth,
            descriptionMinWidth,
            GetDisplayMaxWidth());
    }

    /// <summary>
    /// Gets the user-configured position preference for the toolbar display. For example
    /// <see cref="Position.TopLeft"/>.
    /// </summary>
    /// <returns>The preferred location for the toolbar.</returns>
    public Position GetToolbarPosition()
    {
        return _settingService.Position;
    }

    public void Dispose()
    {
        _keyboardListener.UnInitHook();
        _settingService.UsageFrequencySortingEnabled -= _usageInfo.ResumeCheckpoint;
        try
        {
            _usageInfo.Save();
        }
        finally
        {
            _usageInfo.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    public static string[] ToUpper(string[] array)
    {
        List<string> result = new(array.Length);
        for (int i = 0; i < array.Length; i++)
        {
            switch (array[i])
            {
                case "ß": result.Add("ẞ"); break;
                case "ǰ": result.Add("J\u030c"); break;
                case "ı\u0307\u0304": result.Add("İ\u0304"); break;
                case "ı": result.Add("İ"); break;
                case "ᵛ": result.Add("ⱽ"); break;
                case "ⁿ": result.Add("ᴺ"); break;
                case "ϑ": break;
                default: result.Add(array[i].ToUpper(CultureInfo.InvariantCulture)); break;
            }
        }

        return [..result];
    }
}
