#pragma once

#include <mutex>

#include <d2d1.h>
#include <winrt/base.h>
#include <wil/resource.h>
#include <dwrite.h>

class FrameDrawer
{
public:
    static std::unique_ptr<FrameDrawer> Create(HWND window);

    FrameDrawer(HWND window);
    FrameDrawer(FrameDrawer&& other) = default;

    bool Init();

    void Show();
    void Hide();
    void SetBorderRect(RECT windowRect, COLORREF rgb, float alpha, int thickness, float radius);

private:
    bool CreateRenderTargets(const RECT& clientRect);

    struct DrawableRect
    {
        std::optional<D2D1_RECT_F> rect;
        std::optional<D2D1_ROUNDED_RECT> roundedRect;
        D2D1_COLOR_F borderColor;
        int thickness;
    };

    static ID2D1Factory* GetD2DFactory();
    static IDWriteFactory* GetWriteFactory();
    static D2D1_COLOR_F ConvertColor(COLORREF color, float alpha);
    static D2D1_ROUNDED_RECT ConvertRect(RECT rect, int thickness, float radius);
    static D2D1_RECT_F ConvertRect(RECT rect, int thickness);
    static winrt::com_ptr<ID2D1Geometry> CreateBorderGeometry(const DrawableRect& drawableRect);
    void ReleaseRenderTargets();
    void Render();
    void Present();

    HWND m_window = nullptr;
    size_t m_renderTargetSizeHash = {};

    // The frame is drawn into a premultiplied 32-bit bitmap which is handed to DWM with UpdateLayeredWindow.
    // Declaration order matters: the render target is bound to the DC, and the bitmap is selected into it,
    // so they have to be destroyed in the reverse order.
    SIZE m_surfaceSize = {};
    wil::unique_hbitmap m_surfaceBitmap;
    wil::unique_hdc m_surfaceDC;
    winrt::com_ptr<ID2D1DCRenderTarget> m_renderTarget;
    winrt::com_ptr<ID2D1SolidColorBrush> m_borderBrush;
    DrawableRect m_sceneRect = {};
};