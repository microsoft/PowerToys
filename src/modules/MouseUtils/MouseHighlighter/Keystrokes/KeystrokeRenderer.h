// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

// Draws the visible keystrokes as a row of pills in the overlay window.
//
// Text is drawn with Direct2D and DirectWrite onto composition surfaces. Use on the
// thread that owns the compositor.
#pragma once

#include <string>
#include <vector>

#include <Windows.h>

#include <d2d1_1.h>
#include <d3d11.h>
#include <dwrite.h>

#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.UI.h>
#include <winrt/Windows.UI.Composition.h>

#include "KeystrokeProcessor.h"

namespace InputHighlighter
{
    // Stored in settings; do not renumber.
    enum class KeystrokePosition
    {
        TopLeft = 0,
        TopCenter = 1,
        TopRight = 2,
        BottomLeft = 3,
        BottomCenter = 4,
        BottomRight = 5,
    };

    struct KeystrokeStyle
    {
        KeystrokePosition position = KeystrokePosition::BottomCenter;

        // Device-independent pixels.
        int textSize = 24;
        int strokeThickness = 0;

        winrt::Windows::UI::Color textColor{ 255, 255, 255, 255 };
        winrt::Windows::UI::Color backgroundColor{ 204, 0, 0, 0 };
        winrt::Windows::UI::Color strokeColor{ 255, 255, 255, 255 };

        bool operator==(const KeystrokeStyle&) const = default;
    };

    class KeystrokeRenderer
    {
    public:
        // Returns false when graphics devices can't be created.
        bool Initialize(const winrt::Windows::UI::Composition::Compositor& compositor, const winrt::Windows::UI::Composition::ContainerVisual& parent) noexcept;
        void Uninitialize() noexcept;

        void SetStyle(const KeystrokeStyle& style) noexcept;

        // The area to show the pills in, in pixels relative to the overlay window, and
        // the scale factor of the monitor it is on.
        void SetArea(const RECT& area, float scale) noexcept;

        // Updates the pills to match 'entries', oldest first. Entries that are gone fade out.
        void Update(const std::vector<KeystrokeEntry>& entries) noexcept;

        // Removes all pills right away.
        void Clear() noexcept;

    private:
        struct Pill
        {
            uint64_t id = 0;
            std::wstring text;
            bool isHeld = false;
            bool needsDraw = true;
            winrt::Windows::UI::Composition::SpriteVisual visual{ nullptr };
            winrt::Windows::Foundation::Numerics::float2 size{};
        };

        HRESULT CreateD2DDevice() noexcept;
        void CreateImplicitAnimations();
        bool RecoverDevice();

        void DrawPills();
        void DrawPill(Pill& pill);
        void Layout();
        void AnimateIn(const Pill& pill);
        void FadeOut(const Pill& pill);

        KeystrokeStyle m_style;
        RECT m_area{};
        float m_scale = 1.0f;
        bool m_isAnimated = true;

        winrt::Windows::UI::Composition::Compositor m_compositor{ nullptr };
        winrt::Windows::UI::Composition::ContainerVisual m_container{ nullptr };
        winrt::Windows::UI::Composition::CompositionGraphicsDevice m_graphicsDevice{ nullptr };
        winrt::Windows::UI::Composition::ImplicitAnimationCollection m_implicitAnimations{ nullptr };

        winrt::com_ptr<ID2D1Factory1> m_d2dFactory;
        winrt::com_ptr<ID2D1Device> m_d2dDevice;
        winrt::com_ptr<IDWriteFactory> m_dwriteFactory;

        std::vector<Pill> m_pills;
    };
}