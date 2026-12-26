#include "pch.h"
#include <CppUnitTest.h>
#include <memory>
#include <string>
#include <vector>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace
{
    struct ClipboardAlloc
    {
        std::vector<BYTE> bytes;
        bool freed = false;
    };

    std::vector<std::unique_ptr<ClipboardAlloc>> allocations;
    int freeCount = 0;
    int setCount = 0;
    bool openOk = true;
    bool setOk = true;
    HGLOBAL published = nullptr;

    void ResetClipboardFixture()
    {
        allocations.clear();
        freeCount = 0;
        setCount = 0;
        openOk = true;
        setOk = true;
        published = nullptr;
    }

    HGLOBAL TestGlobalAlloc( UINT, SIZE_T bytes )
    {
        auto allocation = std::make_unique<ClipboardAlloc>();
        allocation->bytes.assign( bytes, 0 );
        HGLOBAL handle = allocation.get();
        allocations.push_back( std::move( allocation ) );
        return handle;
    }

    LPVOID TestGlobalLock( HGLOBAL memory )
    {
        return static_cast<ClipboardAlloc*>(memory)->bytes.data();
    }

    BOOL TestGlobalUnlock( HGLOBAL )
    {
        return TRUE;
    }

    HGLOBAL TestGlobalFree( HGLOBAL memory )
    {
        static_cast<ClipboardAlloc*>(memory)->freed = true;
        ++freeCount;
        return nullptr;
    }

    BOOL TestOpenClipboard( HWND )
    {
        return openOk ? TRUE : FALSE;
    }

    BOOL TestEmptyClipboard()
    {
        return TRUE;
    }

    HANDLE TestSetClipboardData( UINT format, HANDLE memory )
    {
        Assert::AreEqual( static_cast<UINT>(CF_HDROP), format );
        ++setCount;
        published = memory;
        return setOk ? memory : nullptr;
    }

    BOOL TestCloseClipboard()
    {
        return TRUE;
    }

    const wchar_t* PublishedPath()
    {
        auto* allocation = static_cast<ClipboardAlloc*>(published);
        return reinterpret_cast<const wchar_t*>(allocation->bytes.data() + sizeof( DROPFILES ));
    }
}

#define GlobalAlloc TestGlobalAlloc
#define GlobalLock TestGlobalLock
#define GlobalUnlock TestGlobalUnlock
#define GlobalFree TestGlobalFree
#define OpenClipboard TestOpenClipboard
#define EmptyClipboard TestEmptyClipboard
#define SetClipboardData TestSetClipboardData
#define CloseClipboard TestCloseClipboard
#include "..\ZoomIt\RecordingClipboard.cpp"
#undef GlobalAlloc
#undef GlobalLock
#undef GlobalUnlock
#undef GlobalFree
#undef OpenClipboard
#undef EmptyClipboard
#undef SetClipboardData
#undef CloseClipboard

namespace RecordingClipboardTests
{
    TEST_CLASS (SaveToClipboardTests)
    {
    public:
        TEST_METHOD_INITIALIZE (Initialize)
        {
            ResetClipboardFixture();
        }

        TEST_METHOD_CLEANUP (Cleanup)
        {
            ResetClipboardFixture();
        }

        TEST_METHOD (KeepsOwnershipWithTheClipboardAfterPublish)
        {
            const HWND owner = reinterpret_cast<HWND>(static_cast<ULONG_PTR>(1));
            const bool saved = SaveToClipboard( L"C:\\Videos\\clip.mp4", owner );

            Assert::IsTrue( saved );
            Assert::AreEqual( 1, setCount );
            Assert::AreEqual( 0, freeCount );
            Assert::IsFalse( static_cast<ClipboardAlloc*>(published)->freed );
            Assert::AreEqual( L"C:\\Videos\\clip.mp4", PublishedPath() );
            Assert::AreEqual( L'\0', PublishedPath()[wcslen( PublishedPath() ) + 1] );
        }

        TEST_METHOD (FreesTheBlockWhenClipboardRejectsIt)
        {
            setOk = false;
            const HWND owner = reinterpret_cast<HWND>(static_cast<ULONG_PTR>(1));

            Assert::IsFalse( SaveToClipboard( L"C:\\Videos\\clip.mp4", owner ) );
            Assert::AreEqual( 1, setCount );
            Assert::AreEqual( 1, freeCount );
            Assert::IsTrue( static_cast<ClipboardAlloc*>(published)->freed );
        }

        TEST_METHOD (FreesTheBlockWhenClipboardIsBusy)
        {
            openOk = false;
            const HWND owner = reinterpret_cast<HWND>(static_cast<ULONG_PTR>(1));

            Assert::IsFalse( SaveToClipboard( L"C:\\Videos\\clip.mp4", owner ) );
            Assert::AreEqual( 0, setCount );
            Assert::AreEqual( 1, freeCount );
            Assert::IsTrue( allocations[0]->freed );
        }

        TEST_METHOD (RejectsAnEmptyPathWithoutAllocating)
        {
            const HWND owner = reinterpret_cast<HWND>(static_cast<ULONG_PTR>(1));

            Assert::IsFalse( SaveToClipboard( nullptr, owner ) );
            Assert::IsFalse( SaveToClipboard( L"", owner ) );
            Assert::IsFalse( SaveToClipboard( L"C:\\Videos\\clip.mp4", nullptr ) );
            Assert::AreEqual( 0, static_cast<int>(allocations.size()) );
            Assert::AreEqual( 0, freeCount );
        }
    };
}
