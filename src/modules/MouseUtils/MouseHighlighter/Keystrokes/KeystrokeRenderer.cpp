// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "KeystrokeRenderer.h"

#include <algorithm>
#include <chrono>
#include <cmath>

#include <windows.ui.composition.interop.h>

#include <winrt/Windows.Graphics.DirectX.h>

#pragma comment(lib, "d3d11.lib")
#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")

namespace abi = ABI::Windows::UI::Composition;
using namespace winrt::Windows::Foundation::Numerics;
using namespace winrt::Windows::UI::Composition;

namespace InputHighlighter
{
    namespace
    {
        // Device-independent pixels.
        constexpr float Margin = 24.0f;
        constexpr float Gap = 10.0f;

        // Relative to the text size.
        constexpr float HorizontalPadding = 0.55f;
        constexpr float VerticalPadding = 0.30f;
        constexpr float LineHeight = 1.33f;
        constexpr float Baseline = 1.08f;

        // Keys that are down stand out from the ones pressed before.
        constexpr float HeldOpacity = 1.0f;
        constexpr float ReleasedOpacity = 0.85f;
        constexpr float OpacityStep = 0.12f;
        constexpr float MinOpacity = 0.4f;

        constexpr std::chrono::milliseconds EntranceDuration{ 120 };
        constexpr std::chrono::milliseconds MoveDuration{ 150 };
        constexpr std::chrono::milliseconds FadeDuration{ 200 };

        D2D1_COLOR_F ToD2DColor(const winrt::Windows::UI::Color& color)
        {
            return { color.R / 255.0f, color.G / 255.0f, color.B / 255.0f, color.A / 255.0f };
        }

        constexpr bool IsDeviceLost(HRESULT hr)
        {
            return hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET || hr == D2DERR_RECREATE_TARGET;
        }

        bool AreAnimationsEnabled()
        {
            BOOL isEnabled = TRUE;
            SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &isEnabled, 0);
            return isEnabled != FALSE;
        }
    }

    HRESULT KeystrokeRenderer::CreateD2DDevice() noexcept
    {
        winrt::com_ptr<ID3D11Device> d3dDevice;
        HRESULT hr = E_FAIL;
        for (const auto driver : { D3D_DRIVER_TYPE_HARDWARE, D3D_DRIVER_TYPE_WARP })
        {
            d3dDevice = nullptr;
            hr = D3D11CreateDevice(nullptr, driver, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION, d3dDevice.put(), nullptr, nullptr);
            if (SUCCEEDED(hr))
            {
                break;
            }
        }
        if (FAILED(hr))
        {
            return hr;
        }

        m_d2dDevice = nullptr;
        const auto dxgiDevice = d3dDevice.try_as<IDXGIDevice>();
        return dxgiDevice ? m_d2dFactory->CreateDevice(dxgiDevice.get(), m_d2dDevice.put()) : E_NOINTERFACE;
    }

    bool KeystrokeRenderer::Initialize(const Compositor& compositor, const ContainerVisual& parent) noexcept
    {
        try
        {
            m_compositor = compositor;

            winrt::check_hresult(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, __uuidof(ID2D1Factory1), nullptr, m_d2dFactory.put_void()));
            winrt::check_hresult(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory), reinterpret_cast<::IUnknown**>(m_dwriteFactory.put())));
            winrt::check_hresult(CreateD2DDevice());

            winrt::check_hresult(compositor.as<abi::ICompositorInterop>()->CreateGraphicsDevice(
                m_d2dDevice.get(), reinterpret_cast<abi::ICompositionGraphicsDevice**>(winrt::put_abi(m_graphicsDevice))));

            CreateImplicitAnimations();

            m_container = compositor.CreateContainerVisual();
            parent.Children().InsertAtTop(m_container);
            return true;
        }
        catch (...)
        {
            Uninitialize();
            return false;
        }
    }

    void KeystrokeRenderer::Uninitialize() noexcept
    {
        try
        {
            Clear();
            if (m_container)
            {
                if (const auto parent = m_container.Parent())
                {
                    parent.Children().Remove(m_container);
                }
            }
        }
        catch (...)
        {
        }

        m_container = nullptr;
        m_implicitAnimations = nullptr;
        m_graphicsDevice = nullptr;
        m_compositor = nullptr;
        m_d2dDevice = nullptr;
        m_d2dFactory = nullptr;
        m_dwriteFactory = nullptr;
    }

    void KeystrokeRenderer::CreateImplicitAnimations()
    {
        const auto offset = m_compositor.CreateVector3KeyFrameAnimation();
        offset.Target(L"Offset");
        offset.InsertExpressionKeyFrame(1.0f, L"this.FinalValue");
        offset.Duration(MoveDuration);

        const auto opacity = m_compositor.CreateScalarKeyFrameAnimation();
        opacity.Target(L"Opacity");
        opacity.InsertExpressionKeyFrame(1.0f, L"this.FinalValue");
        opacity.Duration(MoveDuration);

        m_implicitAnimations = m_compositor.CreateImplicitAnimationCollection();
        m_implicitAnimations.Insert(L"Offset", offset);
        m_implicitAnimations.Insert(L"Opacity", opacity);
    }

    void KeystrokeRenderer::SetStyle(const KeystrokeStyle& style) noexcept
    {
        if (m_style == style)
        {
            return;
        }

        m_style = style;
        for (auto& pill : m_pills)
        {
            pill.needsDraw = true;
        }
    }

    void KeystrokeRenderer::SetArea(const RECT& area, float scale) noexcept
    {
        const bool isWidthChanged = (area.right - area.left) != (m_area.right - m_area.left);
        if (scale != m_scale || isWidthChanged)
        {
            for (auto& pill : m_pills)
            {
                pill.needsDraw = true;
            }
        }

        m_area = area;
        m_scale = scale;
    }

    void KeystrokeRenderer::Clear() noexcept
    {
        m_pills.clear();
        try
        {
            if (m_container)
            {
                m_container.Children().RemoveAll();
            }
        }
        catch (...)
        {
        }
    }

    void KeystrokeRenderer::Update(const std::vector<KeystrokeEntry>& entries) noexcept
    {
        if (!m_container)
        {
            return;
        }

        try
        {
            m_isAnimated = AreAnimationsEnabled();

            std::vector<Pill> pills;
            pills.reserve(entries.size());
            for (const auto& entry : entries)
            {
                const auto existing = std::find_if(m_pills.begin(), m_pills.end(), [&](const Pill& pill) { return pill.id == entry.id; });
                Pill pill;
                if (existing != m_pills.end())
                {
                    pill = std::move(*existing);
                    m_pills.erase(existing);
                }

                pill.id = entry.id;
                pill.isHeld = entry.IsHeld();
                if (auto text = entry.DisplayText(); text != pill.text)
                {
                    pill.text = std::move(text);
                    pill.needsDraw = true;
                }
                pills.push_back(std::move(pill));
            }

            std::swap(m_pills, pills);
            for (const auto& removed : pills)
            {
                FadeOut(removed);
            }

            try
            {
                DrawPills();
            }
            catch (const winrt::hresult_error& e)
            {
                if (!IsDeviceLost(e.code()) || !RecoverDevice())
                {
                    throw;
                }
                DrawPills();
            }

            Layout();
        }
        catch (...)
        {
            // Nothing to show is better than a stale or partial row.
            Clear();
        }
    }

    bool KeystrokeRenderer::RecoverDevice()
    {
        if (FAILED(CreateD2DDevice()) || FAILED(m_graphicsDevice.as<abi::ICompositionGraphicsDeviceInterop>()->SetRenderingDevice(m_d2dDevice.get())))
        {
            return false;
        }

        for (auto& pill : m_pills)
        {
            pill.needsDraw = true;
        }
        return true;
    }

    void KeystrokeRenderer::DrawPills()
    {
        for (auto& pill : m_pills)
        {
            if (pill.needsDraw)
            {
                DrawPill(pill);
                pill.needsDraw = false;
            }
        }
    }

    void KeystrokeRenderer::DrawPill(Pill& pill)
    {
        const float textSize = m_style.textSize * m_scale;
        const float paddingX = textSize * HorizontalPadding;
        const float paddingY = textSize * VerticalPadding;
        const float availableWidth = (m_area.right - m_area.left) - 2 * (Margin * m_scale + paddingX);

        winrt::com_ptr<IDWriteTextFormat> format;
        winrt::check_hresult(m_dwriteFactory->CreateTextFormat(
            L"Segoe UI", nullptr, DWRITE_FONT_WEIGHT_SEMI_BOLD, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, textSize, L"", format.put()));
        winrt::check_hresult(format->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP));

        // Same height for every pill, also when a character comes from another font.
        winrt::check_hresult(format->SetLineSpacing(DWRITE_LINE_SPACING_METHOD_UNIFORM, textSize * LineHeight, textSize * Baseline));

        winrt::com_ptr<IDWriteInlineObject> ellipsis;
        winrt::check_hresult(m_dwriteFactory->CreateEllipsisTrimmingSign(format.get(), ellipsis.put()));
        const DWRITE_TRIMMING trimming{ DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0 };
        winrt::check_hresult(format->SetTrimming(&trimming, ellipsis.get()));

        winrt::com_ptr<IDWriteTextLayout> layout;
        winrt::check_hresult(m_dwriteFactory->CreateTextLayout(
            pill.text.c_str(), static_cast<UINT32>(pill.text.size()), format.get(), (std::max)(availableWidth, textSize), textSize * LineHeight, layout.put()));

        DWRITE_TEXT_METRICS metrics{};
        winrt::check_hresult(layout->GetMetrics(&metrics));

        const float height = std::ceil(textSize * LineHeight + 2 * paddingY);
        const float width = (std::max)(std::ceil(metrics.width + 2 * paddingX), height);

        const auto surface = m_graphicsDevice.CreateDrawingSurface(
            { width, height },
            winrt::Windows::Graphics::DirectX::DirectXPixelFormat::B8G8R8A8UIntNormalized,
            winrt::Windows::Graphics::DirectX::DirectXAlphaMode::Premultiplied);
        const auto surfaceInterop = surface.as<abi::ICompositionDrawingSurfaceInterop>();

        winrt::com_ptr<ID2D1DeviceContext> context;
        POINT offset{};
        winrt::check_hresult(surfaceInterop->BeginDraw(nullptr, __uuidof(ID2D1DeviceContext), context.put_void(), &offset));

        // The surface can be part of a larger shared one.
        context->SetDpi(96.0f, 96.0f);
        context->SetTransform(D2D1::Matrix3x2F::Translation(static_cast<float>(offset.x), static_cast<float>(offset.y)));
        context->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        context->Clear(D2D1::ColorF(0, 0.0f));

        winrt::com_ptr<ID2D1SolidColorBrush> brush;
        const HRESULT brushResult = context->CreateSolidColorBrush(ToD2DColor(m_style.backgroundColor), brush.put());
        if (SUCCEEDED(brushResult))
        {
            const float radius = height * 0.28f;
            context->FillRoundedRectangle({ { 0.0f, 0.0f, width, height }, radius, radius }, brush.get());

            if (m_style.strokeThickness > 0 && m_style.strokeColor.A > 0)
            {
                const float thickness = (std::min)(m_style.strokeThickness * m_scale, height / 2);
                const float inset = thickness / 2;
                const float strokeRadius = (std::max)(radius - inset, 0.0f);
                brush->SetColor(ToD2DColor(m_style.strokeColor));
                context->DrawRoundedRectangle({ { inset, inset, width - inset, height - inset }, strokeRadius, strokeRadius }, brush.get(), thickness);
            }

            brush->SetColor(ToD2DColor(m_style.textColor));
            context->DrawTextLayout({ (width - metrics.width) / 2, paddingY }, layout.get(), brush.get(), D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT);
        }

        context = nullptr;
        winrt::check_hresult(surfaceInterop->EndDraw());
        winrt::check_hresult(brushResult);

        if (!pill.visual)
        {
            pill.visual = m_compositor.CreateSpriteVisual();
        }
        pill.visual.Brush(m_compositor.CreateSurfaceBrush(surface));
        pill.visual.Size({ width, height });
        pill.visual.CenterPoint({ width / 2, height / 2, 0.0f });
        pill.size = { width, height };
    }

    void KeystrokeRenderer::Layout()
    {
        if (m_pills.empty())
        {
            return;
        }

        const float margin = Margin * m_scale;
        const float gap = Gap * m_scale;
        const float areaWidth = static_cast<float>(m_area.right - m_area.left);
        const float areaHeight = static_cast<float>(m_area.bottom - m_area.top);

        // Leave out the oldest pills when the row doesn't fit.
        float rowWidth = m_pills.back().size.x;
        size_t first = m_pills.size() - 1;
        while (first > 0 && rowWidth + gap + m_pills[first - 1].size.x <= areaWidth - 2 * margin)
        {
            --first;
            rowWidth += gap + m_pills[first].size.x;
        }

        float x = (areaWidth - rowWidth) / 2;
        if (m_style.position == KeystrokePosition::TopLeft || m_style.position == KeystrokePosition::BottomLeft)
        {
            x = margin;
        }
        else if (m_style.position == KeystrokePosition::TopRight || m_style.position == KeystrokePosition::BottomRight)
        {
            x = areaWidth - margin - rowWidth;
        }

        const bool isTop = m_style.position == KeystrokePosition::TopLeft || m_style.position == KeystrokePosition::TopCenter || m_style.position == KeystrokePosition::TopRight;
        const float y = isTop ? margin : areaHeight - margin - m_pills.back().size.y;

        // Pills are positioned relative to the area, so that they only slide within it.
        m_container.Offset({ static_cast<float>(m_area.left), static_cast<float>(m_area.top), 0.0f });

        for (size_t i = 0; i < m_pills.size(); ++i)
        {
            const auto& pill = m_pills[i];
            pill.visual.IsVisible(i >= first);
            if (i < first)
            {
                continue;
            }

            const bool isNew = !pill.visual.Parent();
            pill.visual.ImplicitAnimations(m_isAnimated && !isNew ? m_implicitAnimations : nullptr);

            // Whole pixels keep the text sharp.
            pill.visual.Offset({ std::round(x), std::round(y), 0.0f });

            const size_t age = m_pills.size() - 1 - i;
            pill.visual.Opacity(pill.isHeld ? HeldOpacity : (std::max)(MinOpacity, ReleasedOpacity - OpacityStep * age));

            if (isNew)
            {
                m_container.Children().InsertAtTop(pill.visual);
                AnimateIn(pill);
            }

            x += pill.size.x + gap;
        }
    }

    void KeystrokeRenderer::AnimateIn(const Pill& pill)
    {
        if (!m_isAnimated)
        {
            return;
        }

        const auto scale = m_compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0.0f, { 0.7f, 0.7f, 1.0f });
        scale.InsertKeyFrame(1.0f, { 1.0f, 1.0f, 1.0f });
        scale.Duration(EntranceDuration);
        pill.visual.StartAnimation(L"Scale", scale);
    }

    void KeystrokeRenderer::FadeOut(const Pill& pill)
    {
        if (!pill.visual || !pill.visual.Parent())
        {
            return;
        }

        if (!m_isAnimated)
        {
            m_container.Children().Remove(pill.visual);
            return;
        }

        const auto batch = m_compositor.CreateScopedBatch(CompositionBatchTypes::Animation);
        const auto opacity = m_compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(1.0f, 0.0f);
        opacity.Duration(FadeDuration);
        pill.visual.StartAnimation(L"Opacity", opacity);
        batch.End();

        batch.Completed([visual = pill.visual](const auto&, const auto&) noexcept {
            try
            {
                if (const auto parent = visual.Parent())
                {
                    parent.Children().Remove(visual);
                }
            }
            catch (...)
            {
            }
        });
    }
}