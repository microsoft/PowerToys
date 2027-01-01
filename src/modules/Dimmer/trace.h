#pragma once

#include <common/Telemetry/TraceBase.h>

class Trace : public telemetry::TraceBase
{
public:
    // Log if the user has Dimmer enabled or disabled
    static void EnableDimmer(const bool enabled) noexcept;

    // Log that dimming was turned on or off
    static void ToggleDimming(const bool active) noexcept;
};
