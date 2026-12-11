#include "pch.h"

#include "WinHookEventIDs.h"

UINT FindMyMouseShortcutMessage()
{
    static const UINT message = RegisterWindowMessageW(L"{1365FFC7-A44E-4171-9692-A3EEF378AE60}");
    return message;
}
