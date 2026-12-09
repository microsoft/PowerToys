#include "pch.h"

#include "constants.h"
#include "D2DState.h"
#include "DxgiAPI.h"

#include <common/Display/dpi_aware.h>
#include <ToolState.h>

namespace
{
    void DetermineScreenQuadrant(const HWND window, long x, long y, bool& inLeftHalf, bool& inTopHalf)
    {
        RECT windowRect{};
        GetWindowRect(window, &windowRect);
        const long w = windowRect.right - windowRect.left;
        const long h = windowRect.bottom - windowRect.top;
        inLeftHalf = x < w / 2;
        inTopHalf = y < h / 2;
    }
}

D2DState::D2DState(const DxgiAPI* dxgi,
                   HWND window,
                   const std::vector<D2D1::ColorF>& solidBrushesColors) :
    dxgiAPI{ dxgi }
{
    Initialize(window, solidBrushesColors);
}

void D2DState::Reset() noexcept
{
    shadowEffect = nullptr;
    textRenderer = nullptr;
    solidBrushes.clear();
    textFormat = nullptr;
    shadowBrush = nullptr;
    shadowCommandContext = nullptr;
    if (dxgiWindowState.compositionTarget)
    {
        dxgiWindowState.compositionTarget->SetRoot(nullptr);
    }
    dxgiWindowState = {};

    if (dxgiAPI && dxgiAPI->compositionDevice)
    {
        dxgiAPI->compositionDevice->Commit();
    }
}

void D2DState::Initialize(HWND window, const std::vector<D2D1::ColorF>& solidBrushesColors)
{
    if (!dxgiAPI || solidBrushesColors.size() <= Brush::border)
    {
        winrt::throw_hresult(E_INVALIDARG);
    }

    unsigned dpi = DPIAware::DEFAULT_DPI;
    DPIAware::GetScreenDPIForWindow(window, dpi);
    dpiScale = dpi / static_cast<float>(DPIAware::DEFAULT_DPI);

    dxgiWindowState = dxgiAPI->CreateD2D1RenderTarget(window);

    winrt::check_hresult(dxgiAPI->d2dDevice1->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE, shadowCommandContext.put()));
    winrt::check_hresult(shadowCommandContext->CreateSolidColorBrush(solidBrushesColors[Brush::border], shadowBrush.put()));

    winrt::check_hresult(dxgiAPI->writeFactory->CreateTextFormat(L"Segoe UI Variable Text",
                                                                 nullptr,
                                                                 DWRITE_FONT_WEIGHT_NORMAL,
                                                                 DWRITE_FONT_STYLE_NORMAL,
                                                                 DWRITE_FONT_STRETCH_NORMAL,
                                                                 consts::FONT_SIZE * dpiScale,
                                                                 L"en-US",
                                                                 textFormat.put()));
    winrt::check_hresult(textFormat->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER));
    winrt::check_hresult(textFormat->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER));
    winrt::check_hresult(textFormat->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP));

    solidBrushes.clear();
    solidBrushes.resize(solidBrushesColors.size());
    for (size_t i = 0; i < solidBrushes.size(); ++i)
    {
        winrt::check_hresult(dxgiWindowState.rt->CreateSolidColorBrush(solidBrushesColors[i], solidBrushes[i].put()));
    }

    const auto deviceContext = dxgiWindowState.rt.as<ID2D1DeviceContext>();
    winrt::check_hresult(deviceContext->CreateEffect(CLSID_D2D1Shadow, shadowEffect.put()));
    winrt::check_hresult(shadowEffect->SetValue(D2D1_SHADOW_PROP_BLUR_STANDARD_DEVIATION, consts::SHADOW_RADIUS));
    winrt::check_hresult(shadowEffect->SetValue(D2D1_SHADOW_PROP_COLOR, D2D1::ColorF(0.f, 0.f, 0.f, consts::SHADOW_OPACITY)));

    textRenderer = winrt::make_self<PerGlyphOpacityTextRender>(dxgiAPI->d2dFactory2, dxgiWindowState.rt, solidBrushes[Brush::foreground]);
}

void D2DState::Recreate(HWND window, const std::vector<D2D1::ColorF>& solidBrushesColors)
{
    Reset();
    try
    {
        Initialize(window, solidBrushesColors);
    }
    catch (...)
    {
        Reset();
        throw;
    }
}

void D2DState::DrawTextBox(const wchar_t* text,
                           const size_t textLen,
                           const size_t halfOpaqueSymbolPos[2],
                           const D2D_POINT_2F center,
                           const bool screenQuadrantAware,
                           const HWND window) const
{
    wil::com_ptr<IDWriteTextLayout> textLayout;
    winrt::check_hresult(
        dxgiAPI->writeFactory->CreateTextLayout(text,
                                                static_cast<uint32_t>(textLen),
                                                textFormat.get(),
                                                std::numeric_limits<float>::max(),
                                                std::numeric_limits<float>::max(),
                                                &textLayout));
    DWRITE_TEXT_METRICS textMetrics = {};
    winrt::check_hresult(textLayout->GetMetrics(&textMetrics));
    const float lineHeight = textMetrics.height / (textMetrics.lineCount ? textMetrics.lineCount : 1);
    textMetrics.width += lineHeight;
    textMetrics.height += lineHeight * .5f;
    winrt::check_hresult(textLayout->SetMaxWidth(textMetrics.width));
    winrt::check_hresult(textLayout->SetMaxHeight(textMetrics.height));

    D2D1_RECT_F textRect{ .left = center.x - textMetrics.width / 2.f,
                          .top = center.y - textMetrics.height / 2.f,
                          .right = center.x + textMetrics.width / 2.f,
                          .bottom = center.y + textMetrics.height / 2.f };

    const float SHADOW_OFFSET = consts::SHADOW_OFFSET * dpiScale;
    if (screenQuadrantAware)
    {
        bool cursorInLeftScreenHalf = false;
        bool cursorInTopScreenHalf = false;
        DetermineScreenQuadrant(window,
                                static_cast<long>(center.x),
                                static_cast<long>(center.y),
                                cursorInLeftScreenHalf,
                                cursorInTopScreenHalf);
        float textQuadrantOffsetX = textMetrics.width / 2.f + SHADOW_OFFSET;
        float textQuadrantOffsetY = textMetrics.height / 2.f + SHADOW_OFFSET;
        if (!cursorInLeftScreenHalf)
            textQuadrantOffsetX *= -1.f;
        if (!cursorInTopScreenHalf)
            textQuadrantOffsetY *= -1.f;
        textRect.left += textQuadrantOffsetX;
        textRect.right += textQuadrantOffsetX;
        textRect.top += textQuadrantOffsetY;
        textRect.bottom += textQuadrantOffsetY;
    }

    // Draw shadow
    D2D1_ROUNDED_RECT textBoxRect{
        .rect = textRect,
        .radiusX = consts::TEXT_BOX_CORNER_RADIUS * dpiScale,
        .radiusY = consts::TEXT_BOX_CORNER_RADIUS * dpiScale
    };

    const float boxWidth = textRect.right - textRect.left;
    const float boxHeight = textRect.bottom - textRect.top;
    if (boxWidth > 0.f && boxHeight > 0.f)
    {
        winrt::com_ptr<ID2D1CommandList> shadowCmdList;
        if (SUCCEEDED(shadowCommandContext->CreateCommandList(shadowCmdList.put())))
        {
            const D2D1_ROUNDED_RECT localShadowRect{
                .rect = D2D1::RectF(0.f, 0.f, boxWidth, boxHeight),
                .radiusX = textBoxRect.radiusX,
                .radiusY = textBoxRect.radiusY
            };
            shadowCommandContext->SetTarget(shadowCmdList.get());
            shadowCommandContext->BeginDraw();
            shadowCommandContext->FillRoundedRectangle(localShadowRect, shadowBrush.get());
            const HRESULT cmdEndHr = shadowCommandContext->EndDraw();
            shadowCommandContext->SetTarget(nullptr);

            if (SUCCEEDED(cmdEndHr) && SUCCEEDED(shadowCmdList->Close()))
            {
                shadowEffect->SetInput(0, shadowCmdList.get());
                const D2D1_POINT_2F shadowTargetOffset = D2D1::Point2F(textRect.left + SHADOW_OFFSET, textRect.top + SHADOW_OFFSET);
                const auto deviceContext = dxgiWindowState.rt.as<ID2D1DeviceContext>();
                deviceContext->DrawImage(shadowEffect.get(), shadowTargetOffset, D2D1_INTERPOLATION_MODE_LINEAR);
                shadowEffect->SetInput(0, nullptr);
            }
        }
    }

    // Draw text box border rectangle
    dxgiWindowState.rt->DrawRoundedRectangle(textBoxRect, solidBrushes[Brush::border].get());
    const float TEXT_BOX_PADDING = 1.f * dpiScale;
    textBoxRect.rect.bottom -= TEXT_BOX_PADDING;
    textBoxRect.rect.top += TEXT_BOX_PADDING;
    textBoxRect.rect.left += TEXT_BOX_PADDING;
    textBoxRect.rect.right -= TEXT_BOX_PADDING;

    // Draw text & its box
    dxgiWindowState.rt->FillRoundedRectangle(textBoxRect, solidBrushes[Brush::background].get());

    if (halfOpaqueSymbolPos[0] > 0)
    {
        DWRITE_TEXT_RANGE textRange = { static_cast<uint32_t>(*halfOpaqueSymbolPos), 2 };
        auto opacityEffect = winrt::make_self<OpacityEffect>();
        opacityEffect->alpha = consts::CROSS_OPACITY;
        winrt::check_hresult(textLayout->SetDrawingEffect(opacityEffect.get(), textRange));
        if (halfOpaqueSymbolPos[1] > halfOpaqueSymbolPos[0])
        {
            textRange = { static_cast<uint32_t>(halfOpaqueSymbolPos[1]), 2 };
            winrt::check_hresult(textLayout->SetDrawingEffect(opacityEffect.get(), textRange));
        }
    }
    winrt::check_hresult(textLayout->Draw(nullptr, textRenderer.get(), textRect.left, textRect.top));
}

void D2DState::ToggleAliasedLinesMode(const bool enabled) const
{
    if (enabled)
    {
        // Draw lines in the middle of a pixel to avoid bleeding, since [0,0] pixel is
        // a rectangle filled from (0,0) to (1,1) and the lines use thickness = 1.
        dxgiWindowState.rt->SetTransform(D2D1::Matrix3x2F::Translation(.5f, .5f));
        dxgiWindowState.rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE_ALIASED);
    }
    else
    {
        dxgiWindowState.rt->SetTransform(D2D1::Matrix3x2F::Identity());
        dxgiWindowState.rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
    }
}
