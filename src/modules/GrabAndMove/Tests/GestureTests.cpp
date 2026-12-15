// Standalone desktop test. No input is injected and no real window is moved.
#include "pch.h"
#include "TouchpadMove.h"
#include "PinchMath.h"
#include "GestureSettings.h"
#include <string_view>
#include <cassert>
#include <cstdio>

using namespace GrabAndMoveInput;

struct Host final : TouchpadMoveHost
{
    bool active = false;
    bool modifier = true;
    bool moveEnabled = true;
    bool pinch = false;
    mutable int decisions = 0;
    int moves = 0;
    int drags = 0;
    int pinches = 0;
    int completed = 0;
    POINT cursor{ 500, 300 };
    SIZE delta{};

    bool IsModifierHeld() override { return modifier; }
    bool IsIdle() override { return !active; }
    bool IsActive() override { return active; }
    bool TryGetCursorPosition(POINT& pt) override { pt = cursor; return true; }
    bool BeginMove(POINT) override { active = true; return true; }
    void UpdateMove(POINT) override { ++moves; }
    void CompleteMove(POINT) override { active = false; }
    bool MoveEnabled() const override { return moveEnabled; }
    bool PinchSelected() const override { ++decisions; return pinch; }
    bool BeginResize(POINT) override { active = true; return true; }
    void UpdateResize(POINT) override { ++drags; }
    void UpdatePinch(SIZE change) override { delta = change; ++pinches; }
    void CompleteResize() override { active = false; ++completed; }
};

int main(int argc, char** argv)
{
    if (argc == 2 && std::string_view{ argv[1] } == "--legacy-matrix")
    {
        for (int legacy = 0; legacy < 32; ++legacy)
        {
            const auto result = MigrateLegacyGestures(
                (legacy & 1) != 0, (legacy & 2) != 0, (legacy & 4) != 0, (legacy & 8) != 0, (legacy & 16) != 0);
            std::putchar('0' + result.move + 2 * result.resize + 4 * result.pinch);
        }
        std::putchar('\n');
        return 0;
    }

    constexpr RECT r{ -1000, -500, 0, 500 };
    constexpr POINT center{ -500, 0 };
    const auto rect = ResizeAroundAnchor(r, center.x, center.y, 200, -2000, { 100, 100 }, { 1100, 1600 });
    assert(rect.left == -1050 && rect.right == 50 && rect.top == -50 && rect.bottom == 50);
    const auto touchRect = PinchRect({ { -600, 0 }, { -400, 0 }, r }, { -650, 0 }, { -350, 0 }, { 100, 100 }, { 2000, 2000 });
    assert(touchRect.left == -1050 && touchRect.right == 50 && touchRect.top == -500);
    const PinchStart touchStart{ { -600, 0 }, { -400, 0 }, r };
    const auto translated = PinchRect(touchStart, { -550, 80 }, { -350, 80 }, { 100, 100 }, { 2000, 2000 });
    assert(EqualRect(&translated, &r));
    const auto translatedAndScaled = PinchRect(touchStart, { -550, 80 }, { -250, 80 }, { 100, 100 }, { 2000, 2000 });
    assert(EqualRect(&translatedAndScaled, &touchRect));

    assert(IsInResizeDeadZone(center, r));
    assert(IsInResizeDeadZone({ -438, 62 }, r));
    assert(!IsInResizeDeadZone({ -437, 62 }, r));
    assert(!IsInResizeDeadZone({ -438, 63 }, r));

    SingleFingerMotion slow;
    assert(!slow.Update({ 100, 100 }, 10, false));
    for (int i = 0; i < 100; ++i)
    {
        assert(!slow.Update({ 100 + i % 3, 100 - i % 3 }, 10, true));
    }
    for (LONG offset = 1; offset <= 50; ++offset)
    {
        assert(slow.Update({ 100 + offset, 100 }, 10, true) == (offset >= 10));
    }
    assert(!slow.Update({ 150, 100 }, 10, true));
    assert(!slow.Update({ 900, 900 }, 10, false)); // New contact or device.
    assert(!slow.Update({ 900, 891 }, 10, true));
    assert(slow.Update({ 900, 890 }, 10, true));
    assert(slow.Update({ 900, 889 }, 10, true));

    TouchpadFrame frame;
    frame.BeginReport(1);
    frame.AddContact(true);
    frame.AddContact(true);
    assert(frame.IsComplete() && frame.ContactCount() == 1);
    frame.BeginReport(2);
    frame.AddContact(false);
    assert(!frame.IsComplete());
    frame.BeginReport(0);
    frame.AddContact(true);
    assert(frame.IsComplete() && frame.ContactCount() == 1);

    Host host;
    TouchpadMove pad;
    TouchpadContactState sample{ 1, 1, true, true };
    auto report = [&] { pad.OnReport(host, sample, true); };
    auto tick = [&] { pad.OnTick(host, sample, true); };
    report();
    tick();
    assert(!host.active);
    host.cursor.x += 100;
    tick();
    assert(host.active && host.moves == 1 && host.decisions == 0);
    sample = {};
    tick();
    assert(!host.active);

    for (POINT cursor : { POINT{ 1, 1 }, POINT{ 500, 300 } })
    {
        for (bool pinch : { false, true })
        {
            host = Host{};
            host.moveEnabled = false;
            sample = { 2, 1, true, true };
            report();
            host.cursor.x += 100;
            tick();
            assert(!host.active && !pad.Busy() && host.moves == 0);
            host.cursor = cursor;
            host.pinch = pinch;
            sample = { 2, 2, true, true, 1000, { 300, 200 }, { 700, 200 }, 7, 9 };
            report();
            host.pinch = !pinch;
            sample.first.x -= 100;
            sample.second.x += 100;
            report();
            tick();
            assert(host.active == pinch);
            assert(host.pinches == int(pinch) && host.drags == 0);
            sample.first.x += 100;
            sample.second.x += 100;
            report();
            tick();
            assert(host.active && host.decisions == 1);
            assert(host.drags == int(!pinch) && host.pinches == int(pinch));
            if (pinch)
            {
                assert(host.delta.cx > 0 && host.delta.cy == 0);
            }
            sample.second.x += 100;
            report();
            host.modifier = false;
            tick();
            assert(!host.active && !pad.Busy() && host.completed == 1);
            assert(host.pinches + host.drags == 2);
        }
    }

    // Swapping slot order keeps the same pair. A replacement must re-arm and rebase.
    host = Host{};
    host.pinch = true;
    sample = { 3, 2, true, true, 1000, { 300, 200 }, { 700, 200 }, 7, 9 };
    report();
    std::swap(sample.firstId, sample.secondId);
    std::swap(sample.first, sample.second);
    sample.first.y += 150;
    report();
    tick();
    assert(host.decisions == 1 && host.delta.cy > 0 && host.delta.cx == 0);
    sample.firstId = 12;
    report();
    tick();
    assert(!host.active && host.completed == 1 && host.decisions == 2);
    sample.first.y -= 100;
    report();
    tick();
    assert(host.active && host.delta.cy < 0);
    sample.count = 1;
    sample.twoFingerWidth = 0;
    report();
    assert(!host.active && host.completed == 2 && !pad.Busy());
    sample.count = 2;
    sample.twoFingerWidth = 1000;
    pad.OnReport(host, sample, false);
    assert(!pad.Busy() && host.decisions == 2);

    puts("PASS slow finger, jitter, exclusive modes, anchors, limits, touch geometry, HID slots, hybrid reports, delayed cursor, drag, pinch, mode lock, final report, release, swapped/replaced contacts, finger lift and disabled resize");
}
