//==============================================================================
//
// Zoomit
// Sysinternals - www.sysinternals.com
//
// Puts one saved file on the clipboard as CF_HDROP.
//
//==============================================================================
#pragma once

#include <windows.h>

bool SaveToClipboard( const WCHAR* filePath, HWND hwnd );
