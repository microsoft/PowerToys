#include "pch.h"
#include <CppUnitTest.h>

#include <algorithm>
#include <vector>

#include "Utility.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace AltGrHotkeyTests
{
    bool HasInteractiveWindowStation()
    {
        auto station = GetProcessWindowStation();
        USEROBJECTFLAGS flags{};
        return station != nullptr &&
               GetUserObjectInformationW( station, UOI_FLAGS, &flags, sizeof( flags ), nullptr ) &&
               ( flags.dwFlags & WSF_VISIBLE ) != 0;
    }

    // Loads a keyboard layout for the test and unloads it afterwards unless the
    // user already had it installed. Non-interactive service window stations
    // (such as headless CI test runners) lack WSF_VISIBLE, where Windows
    // rejects LoadKeyboardLayoutW with NULL for every layout.
    class ScopedLayout
    {
    public:
        explicit ScopedLayout( const wchar_t* layoutId )
        {
            if( !HasInteractiveWindowStation() )
            {
                Logger::WriteMessage( L"Skipping layout-dependent check: non-interactive window station cannot load keyboard layouts." );
                return;
            }

            const int count = GetKeyboardLayoutList( 0, nullptr );
            std::vector<HKL> installed( count > 0 ? count : 0 );
            if( count > 0 )
            {
                const int written = GetKeyboardLayoutList( count, installed.data() );
                installed.resize( written > 0 ? ( std::min )( count, written ) : 0 );
            }

            m_layout = LoadKeyboardLayoutW( layoutId, KLF_NOTELLSHELL );
            Assert::IsNotNull( m_layout );
            m_unload = std::find( installed.begin(), installed.end(), m_layout ) == installed.end();
        }

        ~ScopedLayout()
        {
            if( m_unload )
            {
                UnloadKeyboardLayout( m_layout );
            }
        }

        bool IsLoaded() const { return m_layout != nullptr; }
        operator HKL() const { return m_layout; }

    private:
        HKL m_layout{};
        bool m_unload{};
    };

    constexpr UINT CtrlAlt = MOD_CONTROL | MOD_ALT;

    TEST_CLASS( IsAltGrCharacterHotkeyTests )
    {
    public:
        TEST_METHOD( GermanCtrlAltDigitsThatTypeBracketsCollide )
        {
            ScopedLayout german( L"00000407" );
            if( !german.IsLoaded() )
            {
                return;
            }

            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt, '9', german ) ); // ]  (Mirror window default)
            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt, '8', german ) ); // [
            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt, 'Q', german ) ); // @
            Assert::IsFalse( IsAltGrCharacterHotkey( CtrlAlt, '5', german ) ); // AltGr+5 types nothing
        }

        TEST_METHOD( FrenchRecordAndOcrDefaultsCollide )
        {
            ScopedLayout french( L"0000040C" );
            if( !french.IsLoaded() )
            {
                return;
            }

            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt, '5', french ) ); // [  (Record window default)
            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt, '6', french ) ); // |  (Snip OCR default)
            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt, '2', french ) ); // ~  dead key
        }

        TEST_METHOD( UsLayoutHasNoAltGrCharacters )
        {
            ScopedLayout us( L"00000409" );
            if( !us.IsLoaded() )
            {
                return;
            }

            Assert::IsFalse( IsAltGrCharacterHotkey( CtrlAlt, '9', us ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( CtrlAlt, '5', us ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( CtrlAlt, '6', us ) );
        }

        TEST_METHOD( HotkeysWithoutBothCtrlAndAltOrWithWinNeverCollide )
        {
            HKL current = GetKeyboardLayout( 0 );
            Assert::IsFalse( IsAltGrCharacterHotkey( 0, '9', current ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( MOD_CONTROL, '9', current ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( MOD_ALT, '9', current ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( MOD_SHIFT, '9', current ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( CtrlAlt | MOD_WIN, '9', current ) );

            ScopedLayout german( L"00000407" );
            if( !german.IsLoaded() )
            {
                return;
            }

            Assert::IsFalse( IsAltGrCharacterHotkey( MOD_CONTROL, '9', german ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( MOD_ALT, '9', german ) );
            Assert::IsFalse( IsAltGrCharacterHotkey( CtrlAlt | MOD_WIN, '9', german ) );
        }

        TEST_METHOD( NoRepeatFlagIsIgnored )
        {
            ScopedLayout german( L"00000407" );
            if( !german.IsLoaded() )
            {
                return;
            }

            Assert::IsTrue( IsAltGrCharacterHotkey( CtrlAlt | MOD_NOREPEAT, '9', german ) );
        }
    };
}
