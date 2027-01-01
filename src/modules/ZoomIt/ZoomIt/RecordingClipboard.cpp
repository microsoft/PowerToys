//==============================================================================
//
// Zoomit
// Sysinternals - www.sysinternals.com
//
// Puts one saved file on the clipboard as CF_HDROP.
//
//==============================================================================
#include "pch.h"
#include "RecordingClipboard.h"

//----------------------------------------------------------------------------
//
// Saves specified filePath to clipboard.
//
//----------------------------------------------------------------------------
bool SaveToClipboard( const WCHAR* filePath, HWND hwnd )
{
    if( filePath == NULL || hwnd == NULL || wcslen( filePath ) == 0 )
    {
        return false;
    }

    const size_t characterCount = wcslen( filePath ) + 1;
    const size_t size = sizeof( DROPFILES ) + sizeof( WCHAR ) * characterCount + sizeof( WCHAR );

    HGLOBAL block = GlobalAlloc( GHND, size );
    if( block == NULL )
    {
        return false;
    }

    auto* dropFiles = static_cast<DROPFILES*>(GlobalLock( block ));
    if( dropFiles == NULL )
    {
        GlobalFree( block );
        return false;
    }

    dropFiles->pFiles = sizeof( DROPFILES );
    dropFiles->fWide = TRUE;
    wcscpy_s( reinterpret_cast<WCHAR*>(&dropFiles[1]), characterCount, filePath );
    GlobalUnlock( block );

    if( !OpenClipboard( hwnd ) )
    {
        GlobalFree( block );
        return false;
    }

    EmptyClipboard();
    // SetClipboardData takes ownership only when it succeeds.
    const bool accepted = SetClipboardData( CF_HDROP, block ) != nullptr;
    CloseClipboard();
    if( !accepted )
    {
        GlobalFree( block );
        return false;
    }

    return true;
}
