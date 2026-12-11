#include "pch.h"
#include "Generated Files/resource.h"
#include "ImageResizerExt_i.h"
#include "ContextMenuHandler.h"
#include "dllmain.h"

#include <trace.h>

CImageResizerExtModule _AtlModule;
HINSTANCE g_hInst_imageResizer = 0;

extern "C" BOOL WINAPI DllMain(HINSTANCE hInstance, DWORD dwReason, LPVOID lpReserved)
{
    switch (dwReason)
    {
    case DLL_PROCESS_ATTACH:
        g_hInst_imageResizer = hInstance;
        Trace::RegisterProvider();
        break;
    case DLL_PROCESS_DETACH:
        if (lpReserved == nullptr)
        {
            CContextMenuHandler::CleanupCachedIcon();
        }
        Trace::UnregisterProvider();
        break;
    }
    return _AtlModule.DllMain(dwReason, lpReserved);
}
