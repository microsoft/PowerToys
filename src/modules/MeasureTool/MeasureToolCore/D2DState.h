#pragma once

#include <optional>
#include <vector>

#include <windef.h>

#include "DxgiAPI.h"
#include "PerGlyphOpacityTextRender.h"

enum Brush : size_t
{
    line,
    foreground,
    background,
    border
};

struct D2DState
{
    const DxgiAPI* dxgiAPI = nullptr;

    DxgiWindowState dxgiWindowState;
    winrt::com_ptr<ID2D1DeviceContext> shadowCommandContext;
    winrt::com_ptr<ID2D1SolidColorBrush> shadowBrush;
    winrt::com_ptr<IDWriteTextFormat> textFormat;
    std::vector<winrt::com_ptr<ID2D1SolidColorBrush>> solidBrushes;
    winrt::com_ptr<PerGlyphOpacityTextRender> textRenderer;
    winrt::com_ptr<ID2D1Effect> shadowEffect;

    float dpiScale = 1.f;

    D2DState(const DxgiAPI* dxgi,
             HWND window,
             const std::vector<D2D1::ColorF>& solidBrushesColors);
    void Recreate(HWND window, const std::vector<D2D1::ColorF>& solidBrushesColors);
    void DrawTextBox(const wchar_t* text,
                     const size_t textLen,
                     const size_t halfOpaqueSymbolPos[2],
                     const D2D_POINT_2F center,
                     const bool screenQuadrantAware,
                     const HWND window) const;
    void ToggleAliasedLinesMode(const bool enabled) const;

private:
    void Initialize(HWND window, const std::vector<D2D1::ColorF>& solidBrushesColors);
    void Reset() noexcept;
};
