// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.PowerToys.UITest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PowerAccent.Common;
using static PowerAccent.UITests.PowerAccentTestHelper;

namespace PowerAccent.UITests;

[TestClass]
public sealed class PowerAccentEndToEndTests : UITestBase
{
    private static readonly IDisposable ModuleSettings = SettingsConfigHelper.PreserveModuleSettings(ModuleName);
    private static readonly IDisposable UsageInfo = PreserveUsageInfo();

    public PowerAccentEndToEndTests()
        : base(PowerToysModule.PowerToysSettings, enableModules: [ModuleName])
    {
    }

    protected override void PrepareTestState()
    {
        AssertInputEnvironment();
        Assert.IsTrue(
            WindowControl.TryKillProcessTreeByNameAndWait(ProcessName, timeoutMS: 30_000),
            "A previous PowerToys.PowerAccent process did not exit before the next test launch.");
        PrepareDefaultState();
    }

    [ClassCleanup]
    public static void RestoreClassState() => DisposeAll(ModuleSettings, UsageInfo);

    [DataTestMethod]
    [DataRow("SP", "A")]
    [DataRow("ALL", "E")]
    [TestCategory("PowerAccent")]
    public void UnicodeDescriptionHasBalancedVerticalSpacing(string language, string letterName)
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: language,
            ShowUnicodeDescription: true));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);
        var letter = Enum.Parse<Key>(letterName);
        var letterKey = Enum.Parse<LetterKey>($"VK_{letterName}");
        var languages = language == "ALL" ? CharacterMappings.All.Select(item => item.Id) : [Enum.Parse<Language>(language)];
        var characters = CharacterMappings.GetCharacters(letterKey, [.. languages]);

        var result = RunTriggeredGesture(
            this,
            notepad,
            letter,
            Key.Space,
            toolbar => AssertDescriptionVerticallyCentered(this, toolbar));

        Assert.AreEqual(
            characters[0],
            result,
            "Showing the description should preserve character selection and insertion.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void ShortListWithUnicodeDescriptionHugsDescriptionWidth()
    {
        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        // Baseline: single-character Spanish N without Unicode description.
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "SP",
            ShowUnicodeDescription: false));

        var singleItemWithoutDescription = default((double WidthDip, double HeightDip));
        Assert.AreEqual(
            "ñ",
            RunTriggeredGesture(
                this,
                notepad,
                Key.N,
                Key.Space,
                toolbar => singleItemWithoutDescription = MeasureToolbarSizeDip(this, toolbar)));

        // Repro from #39591: single-character Spanish N with Unicode description should widen only
        // enough to fit its description rather than forcing the legacy 648 DIP floor.
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "SP",
            ShowUnicodeDescription: true));

        var singleItemWithDescription = default((double WidthDip, double HeightDip));
        var singleItemDescription = (Text: string.Empty, HeightDip: 0d);
        Assert.AreEqual(
            "ñ",
            RunTriggeredGesture(
                this,
                notepad,
                Key.N,
                Key.Space,
                toolbar =>
                {
                    singleItemWithDescription = MeasureToolbarSizeDip(this, toolbar);
                    singleItemDescription = MeasureDescriptionDip(this, toolbar);
                }));

        const double legacyDescriptionMinWidthDip = 648;
        const double expectedToolbarHeightDip = 92 + 36;

        // CharacterName uses FontSize=12 (~16 DIPs on one line vs ~32 DIPs when wrapped under
        // MaxHeight=36).
        const double maxSingleLineDescriptionHeightDip = 24;
        const double roundingToleranceDip = 2;

        Assert.IsTrue(
            singleItemWithDescription.WidthDip > singleItemWithoutDescription.WidthDip,
            $"Description row should widen a single-character bar enough to stay readable: withDescription={singleItemWithDescription.WidthDip} DIPs, withoutDescription={singleItemWithoutDescription.WidthDip} DIPs.");
        Assert.IsTrue(
            singleItemWithDescription.WidthDip < legacyDescriptionMinWidthDip,
            $"Single-character bar with Unicode description should hug its description instead of forcing {legacyDescriptionMinWidthDip} DIPs: actual={singleItemWithDescription.WidthDip} DIPs.");
        Assert.AreEqual(
            expectedToolbarHeightDip,
            singleItemWithDescription.HeightDip,
            roundingToleranceDip,
            "Single-character description should fit on one line without increasing toolbar height.");
        Assert.IsTrue(
            singleItemDescription.HeightDip < maxSingleLineDescriptionHeightDip,
            $"Single-character description should render on one line without wrapping: height={singleItemDescription.HeightDip} DIPs.");

        // Two-item Spanish U ("ú", "ü") where the second description ("...DIAERESIS") is wider than
        // the first ("...ACUTE"): width and single-line description height should stay stable across navigation.
        var firstItemSize = default((double WidthDip, double HeightDip));
        var secondItemSize = default((double WidthDip, double HeightDip));
        var firstDescription = (Text: string.Empty, HeightDip: 0d);
        var secondDescription = (Text: string.Empty, HeightDip: 0d);
        var committed = RunTriggeredGesture(
            this,
            notepad,
            Key.U,
            Key.Space,
            toolbar =>
            {
                Assert.AreEqual("ú", GetSelectedCharacter(toolbar, ["ú", "ü"]));
                firstItemSize = MeasureToolbarSizeDip(this, toolbar);
                firstDescription = MeasureDescriptionDip(this, toolbar);

                KeyboardHelper.SendKey(Key.Space);
                Assert.AreEqual("ü", GetSelectedCharacter(toolbar, ["ú", "ü"]));
                secondItemSize = MeasureToolbarSizeDip(this, toolbar);
                secondDescription = MeasureDescriptionDip(this, toolbar, firstDescription.Text);
            });

        Assert.AreEqual("ü", committed, "Stepping to the second Spanish U character should commit it.");
        Assert.IsTrue(
            secondDescription.Text.Length > firstDescription.Text.Length,
            $"Second character should have a longer description to exercise widest-candidate sizing: first='{firstDescription.Text}', second='{secondDescription.Text}'.");
        Assert.IsTrue(
            firstItemSize.WidthDip < legacyDescriptionMinWidthDip,
            $"Two-character bar with Unicode description should also stay below {legacyDescriptionMinWidthDip} DIPs: actual={firstItemSize.WidthDip} DIPs.");
        Assert.AreEqual(
            firstItemSize.WidthDip,
            secondItemSize.WidthDip,
            roundingToleranceDip,
            $"Toolbar width should remain stable when stepping to a wider description: first={firstItemSize.WidthDip} DIPs, second={secondItemSize.WidthDip} DIPs.");
        Assert.AreEqual(
            expectedToolbarHeightDip,
            secondItemSize.HeightDip,
            roundingToleranceDip,
            "Widest candidate description should still fit on one line without increasing toolbar height.");
        Assert.IsTrue(
            firstDescription.HeightDip < maxSingleLineDescriptionHeightDip,
            $"First description should render on one line without wrapping: height={firstDescription.HeightDip} DIPs.");
        Assert.IsTrue(
            secondDescription.HeightDip < maxSingleLineDescriptionHeightDip,
            $"Wider second description should render on one line without wrapping: height={secondDescription.HeightDip} DIPs.");
        Assert.AreEqual(
            firstDescription.HeightDip,
            secondDescription.HeightDip,
            roundingToleranceDip,
            $"Stepping to a wider description should preserve single-line description height: first={firstDescription.HeightDip} DIPs, second={secondDescription.HeightDip} DIPs.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void ScrollbarSpacingAppearsOnlyForOverflowingCharacterLists()
    {
        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);
        var characters = CharacterMappings.GetCharacters(LetterKey.VK_E, [.. CharacterMappings.All.Select(language => language.Id)]);
        var heights = new double[3];

        for (var index = 0; index < 3; index++)
        {
            var overflowing = index != 1;
            ReplaceSettings(this, new Settings(
                Activation: ActivationKey.Both,
                InputTimeMs: 200,
                SelectedLanguage: overflowing ? "ALL" : "SP"));

            var result = RunTriggeredGesture(
                this,
                notepad,
                overflowing ? Key.E : Key.A,
                Key.Space,
                toolbar =>
                {
                    heights[index] = MeasureCharacterListHeightDip(this, toolbar);
                    if (index == 0)
                    {
                        AssertKeyboardNavigationScrollsIntoView(this, toolbar, characters);
                    }
                });

            if (overflowing)
            {
                Assert.AreEqual(
                    characters[0],
                    result,
                    "The overflowing list should commit the selected character.");
            }
            else
            {
                Assert.AreEqual("á", result, "The short Spanish A list should commit its only character.");
            }
        }

        // List height is a proxy for the visibility-bound spacer, not the scrollbar's
        // pixels.
        const double roundingToleranceDip = 1;
        Assert.IsTrue(
            heights[0] > heights[1] + roundingToleranceDip,
            $"Scrollbar spacing should collapse for the short list: long={heights[0]} DIPs, short={heights[1]} DIPs.");
        Assert.AreEqual(
            heights[0],
            heights[2],
            roundingToleranceDip,
            $"Scrollbar spacing should return for the long list: first={heights[0]} DIPs, repeated={heights[2]} DIPs.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void ArrowKeysCycleAndCommitSelectedCharacter()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.LeftRightArrow,
            InputTimeMs: 200,
            SelectedLanguage: "FR"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        var rightResult = RunTriggeredGesture(
            this,
            notepad,
            Key.A,
            Key.Right,
            toolbar =>
            {
                Assert.AreEqual("ä", GetSelectedCharacter(toolbar, FrenchACharacters), "Right should start at the right half.");

                KeyboardHelper.SendKey(Key.Right);
                Assert.AreEqual("ã", GetSelectedCharacter(toolbar, FrenchACharacters), "Right should move to the next character.");

                KeyboardHelper.SendKey(Key.Left);
                Assert.AreEqual("ä", GetSelectedCharacter(toolbar, FrenchACharacters), "Left should move back one character.");
            });
        Assert.AreEqual("ä", rightResult, "Releasing the letter should commit the selected right-arrow character.");

        var leftResult = RunTriggeredGesture(
            this,
            notepad,
            Key.A,
            Key.Left,
            toolbar =>
            {
                Assert.AreEqual("á", GetSelectedCharacter(toolbar, FrenchACharacters), "Left should start at the left half.");

                KeyboardHelper.SendKey(Key.Left);
                Assert.AreEqual("â", GetSelectedCharacter(toolbar, FrenchACharacters), "Left should move to the previous character.");
            });
        Assert.AreEqual("â", leftResult, "Releasing the letter should commit the selected left-arrow character.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void ArrowActivationUsesNewCharacterListAfterLanguageChange()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Both,
            InputTimeMs: 200,
            SelectedLanguage: "CUR"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        Assert.AreEqual(
            "₪",
            RunTriggeredGesture(
                this,
                notepad,
                Key.S,
                Key.Right,
                toolbar => Assert.AreEqual("₪", GetSelectedCharacter(toolbar, CurrencySCharacters))));

        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Both,
            InputTimeMs: 200,
            SelectedLanguage: "FR"));

        var frenchECharacters = CharacterMappings.GetCharacters(LetterKey.VK_E, [Language.FR]);
        Assert.AreEqual(
            "ê",
            RunTriggeredGesture(
                this,
                notepad,
                Key.E,
                Key.Right,
                toolbar => Assert.AreEqual("ê", GetSelectedCharacter(toolbar, frenchECharacters))),
            "The new selection must use the French list, not the retained two-item Currency list.");
    }

    [DataTestMethod]
    [DataRow("Left", "è")]
    [DataRow("Right", "ê")]
    [TestCategory("PowerAccent")]
    public void ArrowActivationUsesNewCharacterListAfterShortList(string triggerName, string expectedCharacter)
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Both,
            InputTimeMs: 200,
            SelectedLanguage: "FR"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        Assert.AreEqual("ç", RunTriggeredGesture(this, notepad, Key.C, Key.Space));

        var frenchECharacters = CharacterMappings.GetCharacters(LetterKey.VK_E, [Language.FR]);
        Assert.AreEqual(
            expectedCharacter,
            RunTriggeredGesture(
                this,
                notepad,
                Key.E,
                Enum.Parse<Key>(triggerName),
                toolbar => Assert.AreEqual(expectedCharacter, GetSelectedCharacter(toolbar, frenchECharacters))),
            "An initial arrow selection must wait until the new list replaces the retained single-item list.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void SpaceCyclesForwardAndShiftSpaceCyclesBackward()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "FR"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        var result = RunTriggeredGesture(
            this,
            notepad,
            Key.A,
            Key.Space,
            toolbar =>
            {
                Assert.AreEqual("à", GetSelectedCharacter(toolbar, FrenchACharacters), "Space should start at the first character.");

                KeyboardHelper.SendKey(Key.Space);
                Assert.AreEqual("â", GetSelectedCharacter(toolbar, FrenchACharacters), "Space should move forward.");

                KeyboardHelper.PressKey(Key.LShift);
                try
                {
                    KeyboardHelper.SendKey(Key.Space);
                }
                finally
                {
                    KeyboardHelper.ReleaseKey(Key.LShift);
                }

                Assert.AreEqual("à", GetSelectedCharacter(toolbar, FrenchACharacters), "Shift+Space should move backward.");
            });

        Assert.AreEqual("à", result, "Releasing the letter should commit the character selected with Space.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void DisablingQuickAccentStopsActivation()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "FR"));

        using var clipboard = PreserveClipboardText();
        NavigateToSettings(this);

        RunWithCleanup(
            () =>
            {
                SetModuleEnabled(this, enabled: false);
                Assert.IsTrue(WaitForProcess(expected: false), "PowerToys.PowerAccent did not stop after disabling Quick Accent.");

                using var notepad = NotepadFixture.Start(this);
                Assert.AreEqual(
                    "a ",
                    RunUnmodifiedGesture(notepad, Key.A, Key.Space),
                    "With Quick Accent disabled, the letter and activation key should pass through unchanged.");
            },
            () =>
            {
                SetModuleEnabled(this, enabled: true);
                Assert.IsTrue(WaitForProcess(expected: true), "PowerToys.PowerAccent did not restart after re-enabling Quick Accent.");
            });
    }

    [DataTestMethod]
    [DataRow((int)ActivationKey.LeftRightArrow, "Right")]
    [DataRow((int)ActivationKey.Space, "Space")]
    [DataRow((int)ActivationKey.Both, "Right")]
    [DataRow((int)ActivationKey.Both, "Space")]
    [DataRow((int)ActivationKey.PressAndHold, "PressAndHold")]
    [TestCategory("PowerAccent")]
    public void ActivationKeySettingIsApplied(int activationKey, string triggerName)
    {
        var activation = (ActivationKey)activationKey;
        ReplaceSettings(this, new Settings(
            Activation: activation,
            InputTimeMs: 200,
            HoldDurationMs: 250,
            SelectedLanguage: "SP"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        string result;
        if (activation == ActivationKey.PressAndHold)
        {
            result = RunPressAndHoldGesture(
                this,
                notepad,
                Key.A,
                toolbar =>
                {
                    KeyboardHelper.SendKey(Key.Right);
                    Assert.AreEqual("á", GetSelectedCharacter(toolbar, ["á"]));
                });
        }
        else
        {
            var trigger = Enum.Parse<Key>(triggerName);
            result = RunTriggeredGesture(
                this,
                notepad,
                Key.A,
                trigger,
                toolbar => Assert.AreEqual("á", GetSelectedCharacter(toolbar, ["á"])));
        }

        Assert.AreEqual("á", result, $"{activation} activation through {triggerName} did not commit the Spanish accent.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void CurrencyLanguageLimitsAvailableCharacters()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "CUR"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        Assert.AreEqual(
            "a ",
            RunSuppressedGesture(this, notepad, Key.A, Key.Space),
            "Currency has no mapping for A, so the input should pass through and no toolbar should appear.");

        var result = RunTriggeredGesture(
            this,
            notepad,
            Key.S,
            Key.Space,
            toolbar =>
            {
                Assert.AreEqual("$", GetSelectedCharacter(toolbar, CurrencySCharacters));
                CollectionAssert.AreEqual(
                    CurrencySCharacters,
                    GetCharactersInVisualOrder(toolbar, CurrencySCharacters).ToArray(),
                    "Currency should expose only the configured S mappings in source order.");
            });
        Assert.AreEqual("$", result, "Currency should commit the first S currency character.");
    }

    [DataTestMethod]
    [DataRow("Top center", "Center", "Top")]
    [DataRow("Bottom center", "Center", "Bottom")]
    [DataRow("Left", "Left", "Center")]
    [DataRow("Right", "Right", "Center")]
    [DataRow("Top right corner", "Right", "Top")]
    [DataRow("Top left corner", "Left", "Top")]
    [DataRow("Bottom right corner", "Right", "Bottom")]
    [DataRow("Bottom left corner", "Left", "Bottom")]
    [DataRow("Center", "Center", "Center")]
    [TestCategory("PowerAccent")]
    public void ToolbarPositionSettingIsApplied(string position, string horizontalAnchor, string verticalAnchor)
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            ToolbarPosition: position,
            InputTimeMs: 200,
            SelectedLanguage: "SP"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        var result = RunTriggeredGesture(
            this,
            notepad,
            Key.A,
            Key.Space,
            toolbar => AssertToolbarPlacement(this, toolbar, horizontalAnchor, verticalAnchor));
        Assert.AreEqual("á", result, $"The {position} toolbar did not commit the selected accent.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void InputDelayDistinguishesFalseStartFromSelection()
    {
        const int inputTimeMs = 900;
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: inputTimeMs,
            SelectedLanguage: "FR"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        Assert.AreEqual(
            "a ",
            RunFalseStart(
                this,
                notepad,
                Key.A,
                Key.Space,
                heldMs: 100,
                verificationMs: inputTimeMs + 300),
            "A gesture released well before the input delay should keep the base letter and Space.");

        Assert.AreEqual(
            "à",
            RunTriggeredGesture(
                this,
                notepad,
                Key.A,
                Key.Space,
                toolbar => Assert.AreEqual("à", GetSelectedCharacter(toolbar, FrenchACharacters))),
            "Holding through the input delay should commit the selected accent.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void ExcludedApplicationDoesNotActivate()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "FR",
            ExcludedApps: "notepad.exe"));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        Assert.AreEqual(
            "a ",
            RunSuppressedGesture(this, notepad, Key.A, Key.Space),
            "Quick Accent should not consume input or reveal its toolbar in an excluded Notepad window.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void SortByFrequencyMovesUsedCharacterFirst()
    {
        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.Space,
            InputTimeMs: 200,
            SelectedLanguage: "FR",
            SortByUsageFrequency: true));

        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        var firstResult = RunTriggeredGesture(
            this,
            notepad,
            Key.A,
            Key.Space,
            toolbar =>
            {
                Assert.AreEqual("à", GetSelectedCharacter(toolbar, FrenchACharacters));
                for (var index = 1; index < FrenchACharacters.Length; index++)
                {
                    KeyboardHelper.SendKey(Key.Space);
                }

                Assert.AreEqual("æ", GetSelectedCharacter(toolbar, FrenchACharacters));
            });
        Assert.AreEqual("æ", firstResult, "The setup gesture should record usage for the last French A character.");

        var sortedResult = RunTriggeredGesture(
            this,
            notepad,
            Key.A,
            Key.Space,
            toolbar =>
            {
                Assert.AreEqual("æ", GetSelectedCharacter(toolbar, FrenchACharacters), "The most-used character should be selected first.");
                Assert.AreEqual(
                    "æ",
                    GetCharactersInVisualOrder(toolbar, FrenchACharacters)[0],
                    "The most-used character should move to the first visual position.");
            });
        Assert.AreEqual("æ", sortedResult, "The reordered first character should be committed.");
    }

    [TestMethod]
    [TestCategory("PowerAccent")]
    public void StartFromLeftUsesFirstCharacterForBothArrows()
    {
        using var clipboard = PreserveClipboardText();
        using var notepad = NotepadFixture.Start(this);

        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.LeftRightArrow,
            InputTimeMs: 200,
            SelectedLanguage: "FR",
            StartSelectionFromTheLeft: false));
        Assert.AreEqual(
            "ä",
            RunTriggeredGesture(
                this,
                notepad,
                Key.A,
                Key.Right,
                toolbar => Assert.AreEqual("ä", GetSelectedCharacter(toolbar, FrenchACharacters))),
            "The default right-arrow selection should start in the right half.");

        ReplaceSettings(this, new Settings(
            Activation: ActivationKey.LeftRightArrow,
            InputTimeMs: 200,
            SelectedLanguage: "FR",
            StartSelectionFromTheLeft: true));
        Assert.AreEqual(
            "à",
            RunTriggeredGesture(
                this,
                notepad,
                Key.A,
                Key.Right,
                toolbar => Assert.AreEqual("à", GetSelectedCharacter(toolbar, FrenchACharacters))),
            "Start-from-left should make Right select the first character.");
        Assert.AreEqual(
            "à",
            RunTriggeredGesture(
                this,
                notepad,
                Key.A,
                Key.Left,
                toolbar => Assert.AreEqual("à", GetSelectedCharacter(toolbar, FrenchACharacters))),
            "Start-from-left should make Left select the first character.");
    }
}
