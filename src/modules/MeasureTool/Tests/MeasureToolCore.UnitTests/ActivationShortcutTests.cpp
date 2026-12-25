#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#include <limits>
#include <optional>

#include <modules/MeasureTool/MeasureToolModuleInterface/ActivationShortcut.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace MeasureToolCoreUnitTests
{
    TEST_CLASS (ActivationShortcutTests)
    {
    public:
        TEST_METHOD (ExplicitlyClearedShortcutIsPreserved)
        {
            const PowertoyModuleIface::Hotkey cleared{};

            Assert::IsTrue(MeasureToolHotkey::IsExplicitlyCleared(cleared));
            Assert::IsTrue(MeasureToolHotkey::ShouldPreserveParsedHotkey(cleared));

            const auto resolved = MeasureToolHotkey::ResolveActivationShortcut(cleared);
            Assert::IsFalse(resolved.usedDefault);
            Assert::IsTrue(resolved.hotkey == cleared);
            Assert::AreEqual(static_cast<unsigned char>(0), resolved.hotkey.key);
        }

        TEST_METHOD (ModifierOnlyShortcutsFallBackToDefault)
        {
            const PowertoyModuleIface::Hotkey modifierOnlyCases[] = {
                PowertoyModuleIface::Hotkey{ .win = false, .ctrl = true, .shift = false, .alt = false, .key = 0 },
                PowertoyModuleIface::Hotkey{ .win = true, .ctrl = false, .shift = false, .alt = false, .key = 0 },
                PowertoyModuleIface::Hotkey{ .win = false, .ctrl = false, .shift = true, .alt = false, .key = 0 },
                PowertoyModuleIface::Hotkey{ .win = false, .ctrl = false, .shift = false, .alt = true, .key = 0 },
                PowertoyModuleIface::Hotkey{ .win = true, .ctrl = true, .shift = true, .alt = false, .key = 0 },
            };

            const auto expectedDefault = MeasureToolHotkey::DefaultActivationShortcut();
            for (const auto& modifierOnly : modifierOnlyCases)
            {
                Assert::IsFalse(MeasureToolHotkey::IsExplicitlyCleared(modifierOnly));
                Assert::IsFalse(MeasureToolHotkey::ShouldPreserveParsedHotkey(modifierOnly));

                const auto resolved = MeasureToolHotkey::ResolveActivationShortcut(modifierOnly);
                Assert::IsTrue(resolved.usedDefault);
                Assert::IsTrue(resolved.hotkey == expectedDefault);
            }
        }

        TEST_METHOD (MissingShortcutFallsBackToDefault)
        {
            const auto resolved = MeasureToolHotkey::ResolveActivationShortcut(std::nullopt);
            Assert::IsTrue(resolved.usedDefault);
            Assert::IsTrue(resolved.hotkey == MeasureToolHotkey::DefaultActivationShortcut());
        }

        TEST_METHOD (ConfiguredShortcutIsPreserved)
        {
            PowertoyModuleIface::Hotkey custom{};
            custom.win = true;
            custom.alt = true;
            custom.key = 'R';

            Assert::IsFalse(MeasureToolHotkey::IsExplicitlyCleared(custom));
            Assert::IsTrue(MeasureToolHotkey::ShouldPreserveParsedHotkey(custom));

            const auto resolved = MeasureToolHotkey::ResolveActivationShortcut(custom);
            Assert::IsFalse(resolved.usedDefault);
            Assert::IsTrue(resolved.hotkey == custom);
        }

        TEST_METHOD (DefaultActivationShortcutIsWinCtrlShiftM)
        {
            const auto shortcut = MeasureToolHotkey::DefaultActivationShortcut();

            Assert::IsTrue(shortcut.win);
            Assert::IsTrue(shortcut.ctrl);
            Assert::IsFalse(shortcut.alt);
            Assert::IsTrue(shortcut.shift);
            Assert::AreEqual(static_cast<unsigned char>('M'), shortcut.key);
        }

        TEST_METHOD (TryParseKeyCodeAcceptsOnlyValidByteValues)
        {
            unsigned char keyCode = 0xFF;
            Assert::IsTrue(MeasureToolHotkey::TryParseKeyCode(0.0, keyCode));
            Assert::AreEqual(static_cast<unsigned char>(0), keyCode);

            Assert::IsTrue(MeasureToolHotkey::TryParseKeyCode(static_cast<double>('M'), keyCode));
            Assert::AreEqual(static_cast<unsigned char>('M'), keyCode);

            Assert::IsTrue(MeasureToolHotkey::TryParseKeyCode(255.0, keyCode));
            Assert::AreEqual(static_cast<unsigned char>(255), keyCode);

            Assert::IsFalse(MeasureToolHotkey::TryParseKeyCode(-1.0, keyCode));
            Assert::IsFalse(MeasureToolHotkey::TryParseKeyCode(256.0, keyCode));
            Assert::IsFalse(MeasureToolHotkey::TryParseKeyCode(0.5, keyCode));
            Assert::IsFalse(MeasureToolHotkey::TryParseKeyCode(std::numeric_limits<double>::quiet_NaN(), keyCode));
        }
    };
}
