#include "pch.h"

#include "InputSource.h"

#include <winternl.h> // NTSTATUS, used by hidpi.h
#include <hidusage.h>
#include <hidpi.h>

#include <algorithm>
#include <cmath>
#include <cstdlib>

#pragma comment(lib, "hid.lib")

namespace GrabAndMoveInput
{
    namespace
    {
        constexpr USHORT DIGITIZER_PAGE = 0x0D;
        constexpr USHORT DIGITIZER_TOUCH_PAD = 0x05;
        constexpr USHORT DIGITIZER_CONTACT_COUNT = 0x54;
        constexpr USHORT DIGITIZER_FINGER = 0x22;
        constexpr USHORT DIGITIZER_TIP_SWITCH = 0x42;
        constexpr USHORT DIGITIZER_CONTACT_ID = 0x51;
        constexpr USHORT DESKTOP_PAGE = 0x01;
        constexpr USHORT DESKTOP_X = 0x30;
        constexpr USHORT DESKTOP_Y = 0x31;

        // Without tip switches, the touchpad counts as touched for this long after
        // its last report (it sends reports only while touched).
        constexpr ULONGLONG REPORT_GAP_MS = 60;
        // With tip switches, a lift is reported explicitly; this only guards
        // against reports that stop without one.
        constexpr ULONGLONG LOST_LIFT_MS = 1000;
        // A cursor move counts as the touchpad's when a finger moved this recently.
        constexpr ULONGLONG RECENT_MOTION_MS = 100;
        // Smaller position changes are sensor noise of a resting finger, in
        // parts of the touchpad's width.
        constexpr LONG MOTION_NOISE_DIVISOR = 500;

        std::wstring RawDeviceName(HANDLE device)
        {
            UINT size = 0;
            if (GetRawInputDeviceInfoW(device, RIDI_DEVICENAME, nullptr, &size) != 0 || size == 0)
            {
                return {};
            }
            std::wstring name(size, L'\0');
            if (GetRawInputDeviceInfoW(device, RIDI_DEVICENAME, name.data(), &size) == static_cast<UINT>(-1))
            {
                return {};
            }
            name.resize(wcsnlen(name.c_str(), name.size()));
            return name;
        }
    }

    const wchar_t* SourceName(Source source)
    {
        switch (source)
        {
        case Source::Pen:
            return L"pen";
        case Source::Touch:
            return L"touch";
        case Source::Touchpad:
            return L"touchpad";
        case Source::Mouse:
        default:
            return L"mouse";
        }
    }

    std::vector<DeviceInfo> EnumerateDevices()
    {
        std::vector<DeviceInfo> devices;

        UINT count = 0;
        if (GetRawInputDeviceList(nullptr, &count, sizeof(RAWINPUTDEVICELIST)) == 0 && count > 0)
        {
            std::vector<RAWINPUTDEVICELIST> list(count);
            const UINT got = GetRawInputDeviceList(list.data(), &count, sizeof(RAWINPUTDEVICELIST));
            if (got != static_cast<UINT>(-1))
            {
                list.resize(got);
                for (const auto& entry : list)
                {
                    DeviceInfo info;
                    info.name = RawDeviceName(entry.hDevice);
                    if (entry.dwType == RIM_TYPEMOUSE)
                    {
                        info.kind = L"mouse";
                    }
                    else if (entry.dwType == RIM_TYPEKEYBOARD)
                    {
                        info.kind = L"keyboard";
                    }
                    else
                    {
                        info.kind = L"hid";
                        RID_DEVICE_INFO deviceInfo{};
                        deviceInfo.cbSize = sizeof(deviceInfo);
                        UINT size = sizeof(deviceInfo);
                        if (GetRawInputDeviceInfoW(entry.hDevice, RIDI_DEVICEINFO, &deviceInfo, &size) != static_cast<UINT>(-1))
                        {
                            info.usagePage = deviceInfo.hid.usUsagePage;
                            info.usage = deviceInfo.hid.usUsage;
                        }
                    }
                    devices.push_back(std::move(info));
                }
            }
        }

        UINT32 pointerCount = 0;
        if (GetPointerDevices(&pointerCount, nullptr) && pointerCount > 0)
        {
            std::vector<POINTER_DEVICE_INFO> pointers(pointerCount);
            if (GetPointerDevices(&pointerCount, pointers.data()))
            {
                for (UINT32 i = 0; i < pointerCount; ++i)
                {
                    const auto& pointer = pointers[i];
                    DeviceInfo info;
                    switch (pointer.pointerDeviceType)
                    {
                    case POINTER_DEVICE_TYPE_INTEGRATED_PEN:
                        info.kind = L"pen (integrated)";
                        break;
                    case POINTER_DEVICE_TYPE_EXTERNAL_PEN:
                        info.kind = L"pen (external)";
                        break;
                    case POINTER_DEVICE_TYPE_TOUCH:
                        info.kind = L"touch";
                        break;
                    case POINTER_DEVICE_TYPE_TOUCH_PAD:
                        info.kind = L"touchpad";
                        break;
                    default:
                        info.kind = L"pointer";
                        break;
                    }
                    info.maxContacts = pointer.maxActiveContacts;
                    info.name = pointer.productString;
                    devices.push_back(std::move(info));
                }
            }
        }

        return devices;
    }

    bool TouchpadMonitor::Start(HWND target)
    {
        if (m_target || !target)
        {
            return m_target != nullptr;
        }

        RAWINPUTDEVICE device{};
        device.usUsagePage = DIGITIZER_PAGE;
        device.usUsage = DIGITIZER_TOUCH_PAD;
        device.dwFlags = RIDEV_INPUTSINK;
        device.hwndTarget = target;
        if (!RegisterRawInputDevices(&device, 1, sizeof(device)))
        {
            return false;
        }

        m_target = target;
        return true;
    }

    void TouchpadMonitor::Stop()
    {
        if (!m_target)
        {
            return;
        }

        RAWINPUTDEVICE device{};
        device.usUsagePage = DIGITIZER_PAGE;
        device.usUsage = DIGITIZER_TOUCH_PAD;
        device.dwFlags = RIDEV_REMOVE;
        device.hwndTarget = nullptr;
        RegisterRawInputDevices(&device, 1, sizeof(device));
        m_target = nullptr;
        m_devices.clear();
        m_contactDevice = nullptr;
        m_contactCount = 0;
        m_fingerCount = 0;
        m_lastMotionTick = 0;
        m_movedInLastReport = false;
        m_fingerDown = false;
        m_touchStartTick = 0;
        m_lastContactTick = 0;
    }

    TouchpadMonitor::DeviceCache* TouchpadMonitor::CacheFor(HANDLE device)
    {
        for (auto& cache : m_devices)
        {
            if (cache.device == device)
            {
                return &cache;
            }
        }

        UINT size = 0;
        if (GetRawInputDeviceInfoW(device, RIDI_PREPARSEDDATA, nullptr, &size) != 0 || size == 0)
        {
            return nullptr;
        }

        DeviceCache cache;
        cache.device = device;
        cache.preparsed.resize(size);
        if (GetRawInputDeviceInfoW(device, RIDI_PREPARSEDDATA, cache.preparsed.data(), &size) == static_cast<UINT>(-1))
        {
            return nullptr;
        }

        // The finger collections hold each contact's tip switch.
        const auto preparsed = reinterpret_cast<PHIDP_PREPARSED_DATA>(cache.preparsed.data());
        HIDP_CAPS caps{};
        const bool hasCaps = HidP_GetCaps(preparsed, &caps) == HIDP_STATUS_SUCCESS;
        cache.isTouchpad = hasCaps && caps.UsagePage == DIGITIZER_PAGE && caps.Usage == DIGITIZER_TOUCH_PAD;
        if (hasCaps && caps.NumberLinkCollectionNodes > 0)
        {
            std::vector<HIDP_LINK_COLLECTION_NODE> nodes(caps.NumberLinkCollectionNodes);
            ULONG nodeCount = caps.NumberLinkCollectionNodes;
            if (HidP_GetLinkCollectionNodes(nodes.data(), &nodeCount, preparsed) == HIDP_STATUS_SUCCESS)
            {
                for (ULONG n = 0; n < nodeCount; ++n)
                {
                    if (nodes[n].LinkUsagePage == DIGITIZER_PAGE && nodes[n].LinkUsage == DIGITIZER_FINGER)
                    {
                        cache.fingerCollections.push_back(static_cast<USHORT>(n));
                    }
                }
            }
        }

        // The fingers' X and Y ranges: the touchpad's size, and the ratio of the
        // axes' resolutions (logical units per physical unit).
        if (!cache.fingerCollections.empty())
        {
            HIDP_VALUE_CAPS x{};
            HIDP_VALUE_CAPS y{};
            USHORT count = 1;
            const bool hasX = HidP_GetSpecificValueCaps(HidP_Input, DESKTOP_PAGE, cache.fingerCollections.front(), DESKTOP_X, &x, &count, preparsed) == HIDP_STATUS_SUCCESS && count > 0;
            count = 1;
            const bool hasY = HidP_GetSpecificValueCaps(HidP_Input, DESKTOP_PAGE, cache.fingerCollections.front(), DESKTOP_Y, &y, &count, preparsed) == HIDP_STATUS_SUCCESS && count > 0;
            if (hasX && x.LogicalMax > x.LogicalMin)
            {
                cache.width = x.LogicalMax - x.LogicalMin;
                if (hasY && y.LogicalMax > y.LogicalMin && x.PhysicalMax > x.PhysicalMin && y.PhysicalMax > y.PhysicalMin)
                {
                    const double xResolution = static_cast<double>(cache.width) / (static_cast<double>(x.PhysicalMax) - x.PhysicalMin);
                    const double yResolution = (static_cast<double>(y.LogicalMax) - y.LogicalMin) / (static_cast<double>(y.PhysicalMax) - y.PhysicalMin);
                    cache.yScale = xResolution / yResolution;
                }
            }
        }

        m_devices.push_back(std::move(cache));
        return &m_devices.back();
    }

    bool TouchpadMonitor::OnRawInput(HRAWINPUT input)
    {
        if (!m_target)
        {
            return false;
        }

        UINT size = 0;
        if (GetRawInputData(input, RID_INPUT, nullptr, &size, sizeof(RAWINPUTHEADER)) != 0 || size == 0)
        {
            return false;
        }
        if (m_buffer.size() < size)
        {
            m_buffer.resize(size);
        }
        if (GetRawInputData(input, RID_INPUT, m_buffer.data(), &size, sizeof(RAWINPUTHEADER)) == static_cast<UINT>(-1))
        {
            return false;
        }

        auto* raw = reinterpret_cast<RAWINPUT*>(m_buffer.data());
        if (raw->header.dwType != RIM_TYPEHID)
        {
            return false;
        }

        DeviceCache* cache = CacheFor(raw->header.hDevice);
        if (!cache)
        {
            return false;
        }

        if (!cache->isTouchpad)
        {
            return false;
        }
        const auto preparsed = reinterpret_cast<PHIDP_PREPARSED_DATA>(cache->preparsed.data());

        ++m_reports;
        const ULONGLONG now = GetTickCount64();
        m_movedInLastReport = false;
        if (cache->fingerCollections.empty())
        {
            PublishContacts(*cache, 1, {}, now);
            return true;
        }

        bool frameDone = false;
        const DWORD reportSize = raw->data.hid.dwSizeHid;
        BYTE* report = raw->data.hid.bRawData;
        for (DWORD i = 0; i < raw->data.hid.dwCount; ++i, report += reportSize)
        {
            ULONG contacts = 0;
            const auto packet = reinterpret_cast<PCHAR>(report);
            if (HidP_GetUsageValue(
                    HidP_Input,
                    DIGITIZER_PAGE,
                    0,
                    DIGITIZER_CONTACT_COUNT,
                    &contacts,
                    preparsed,
                    packet,
                    reportSize) != HIDP_STATUS_SUCCESS)
            {
                continue;
            }

            auto& frame = cache->frame;
            frame.BeginReport(contacts);
            for (const USHORT collection : cache->fingerCollections)
            {
                if (frame.IsComplete())
                {
                    break;
                }
                USAGE usages[16]{};
                ULONG usageCount = ARRAYSIZE(usages);
                if (HidP_GetUsages(
                        HidP_Input,
                        DIGITIZER_PAGE,
                        collection,
                        usages,
                        &usageCount,
                        preparsed,
                        packet,
                        reportSize) != HIDP_STATUS_SUCCESS)
                {
                    continue; // this collection is not in this report
                }
                const auto end = usages + usageCount;
                if (std::find(usages, end, DIGITIZER_TIP_SWITCH) == end)
                {
                    frame.AddContact(false);
                    continue;
                }

                ULONG x = 0;
                ULONG y = 0;
                ULONG id = 0;
                if (HidP_GetUsageValue(HidP_Input, DESKTOP_PAGE, collection, DESKTOP_X, &x, preparsed, packet, reportSize) == HIDP_STATUS_SUCCESS &&
                    HidP_GetUsageValue(HidP_Input, DESKTOP_PAGE, collection, DESKTOP_Y, &y, preparsed, packet, reportSize) == HIDP_STATUS_SUCCESS &&
                    HidP_GetUsageValue(HidP_Input, DIGITIZER_PAGE, collection, DIGITIZER_CONTACT_ID, &id, preparsed, packet, reportSize) == HIDP_STATUS_SUCCESS)
                {
                    const TouchpadFinger finger{ { static_cast<LONG>(x), std::lround(y * cache->yScale) }, id };
                    frame.AddContact(true, &finger);
                }
                else
                {
                    frame.AddContact(true);
                }
            }

            if (frame.IsComplete())
            {
                PublishContacts(*cache, frame.ContactCount(), frame.Fingers(), now);
                frameDone = true;
            }
        }
        return frameDone;
    }

    void TouchpadMonitor::PublishContacts(
        const DeviceCache& device, UINT contacts, std::span<const TouchpadFinger> fingers, ULONGLONG now)
    {
        const bool sameTouch = contacts != 0 && m_contactDevice == device.device && IsFingerOn(now);
        const LONG noise = (std::max)(device.width / MOTION_NOISE_DIVISOR, 1L);
        if (contacts == 1 && fingers.size() == 1)
        {
            const bool continuing = sameTouch && m_contactCount == 1 && m_fingerCount == 1 &&
                                    m_fingers[0].id == fingers.front().id && m_width == device.width;
            if (m_singleFingerMotion.Update(fingers.front().position, noise, continuing))
            {
                m_lastMotionTick = now;
                m_movedInLastReport = true;
            }
        }
        if (sameTouch)
        {
            for (const auto& finger : fingers)
            {
                for (UINT i = 0; i < m_fingerCount; ++i)
                {
                    const auto& previous = m_fingers[i];
                    if (previous.id == finger.id &&
                        (std::abs(previous.position.x - finger.position.x) >= noise ||
                         std::abs(previous.position.y - finger.position.y) >= noise))
                    {
                        m_lastMotionTick = now;
                        m_movedInLastReport = true;
                    }
                }
            }
        }
        else
        {
            m_lastMotionTick = 0;
            m_movedInLastReport = false;
            if (contacts != 0)
            {
                // Separate touches in a batch can have the same tick.
                m_touchStartTick = (std::max)(now, m_touchStartTick + 1);
            }
        }

        m_contactDevice = device.device;
        m_contactCount = contacts;
        m_fingerCount = static_cast<UINT>(fingers.size());
        std::copy(fingers.begin(), fingers.end(), m_fingers);
        m_width = device.width;
        m_fingerDown = contacts != 0;
        m_hasTipSwitch = !device.fingerCollections.empty();
        m_lastContactTick = now;
    }

    TouchpadContactState TouchpadMonitor::GetContactState(ULONGLONG nowTick) const
    {
        if (!IsFingerOn(nowTick))
        {
            return {};
        }

        TouchpadContactState touch{ m_touchStartTick, m_contactCount, m_movedInLastReport, FingerMovedRecently(nowTick) };
        if (m_width > 0 && m_contactCount == 2 && m_fingerCount == 2)
        {
            touch.twoFingerWidth = m_width;
            touch.first = m_fingers[0].position;
            touch.second = m_fingers[1].position;
            touch.firstId = m_fingers[0].id;
            touch.secondId = m_fingers[1].id;
        }
        return touch;
    }

    bool TouchpadMonitor::FingerMovedRecently(ULONGLONG nowTick) const
    {
        if (!m_hasTipSwitch)
        {
            return IsFingerOn(nowTick); // no finger data: any report means a touch
        }
        return IsFingerOn(nowTick) && nowTick - m_lastMotionTick <= RECENT_MOTION_MS;
    }

    bool TouchpadMonitor::IsFingerOn(ULONGLONG nowTick) const
    {
        if (!m_fingerDown || m_lastContactTick == 0)
        {
            return false;
        }
        return nowTick - m_lastContactTick <= (m_hasTipSwitch ? LOST_LIFT_MS : REPORT_GAP_MS);
    }

    Source Classify(ULONG_PTR extraInfo, const TouchpadMonitor* touchpad, ULONGLONG nowTick)
    {
        if (IsPromotedFromPen(extraInfo))
        {
            return Source::Pen;
        }
        if (IsPromotedFromTouch(extraInfo))
        {
            return Source::Touch;
        }
        if (touchpad && touchpad->IsStarted() && touchpad->FingerMovedRecently(nowTick))
        {
            return Source::Touchpad;
        }
        return Source::Mouse;
    }
}
