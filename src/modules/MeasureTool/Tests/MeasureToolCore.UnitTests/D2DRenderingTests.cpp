#pragma warning(push)
#pragma warning(disable : 26466)
#include "CppUnitTest.h"
#pragma warning(pop)

#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d2d1_3.h>
#include <d2d1effects.h>
#include <d3d11.h>
#include <dwrite.h>
#include <dxgi1_2.h>
#include <wrl/client.h>

#include <algorithm>
#include <array>
#include <cstdint>
#include <iterator>
#include <string_view>
#include <vector>

#include "constants.h"
#include "D2DRenderingHelpers.h"

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
using Microsoft::WRL::ComPtr;

namespace MeasureToolCoreUnitTests
{
    namespace
    {
        constexpr UINT CanvasWidth = 640;
        constexpr UINT CanvasHeight = 480;
        constexpr float DpiTolerance = 0.0001f;

        constexpr size_t CountNonZeroAlphaPixels(const std::vector<uint8_t>& pixels,
                                                 const UINT rowPitch,
                                                 const UINT left,
                                                 const UINT top,
                                                 const UINT right,
                                                 const UINT bottom) noexcept
        {
            size_t count = 0;
            for (UINT y = top; y < bottom; ++y)
            {
                const size_t rowOffset = static_cast<size_t>(y) * static_cast<size_t>(rowPitch);
                for (UINT x = left; x < right; ++x)
                {
                    const size_t pixelOffset = rowOffset + static_cast<size_t>(x) * 4u;
                    if (pixelOffset + 3u < pixels.size() && pixels[pixelOffset + 3u] > 0u)
                    {
                        ++count;
                    }
                }
            }
            return count;
        }

        constexpr size_t CountOrangePixels(const std::vector<uint8_t>& pixels,
                                           const UINT rowPitch,
                                           const UINT left,
                                           const UINT top,
                                           const UINT right,
                                           const UINT bottom) noexcept
        {
            size_t count = 0;
            for (UINT y = top; y < bottom; ++y)
            {
                const size_t rowOffset = static_cast<size_t>(y) * static_cast<size_t>(rowPitch);
                for (UINT x = left; x < right; ++x)
                {
                    const size_t pixelOffset = rowOffset + static_cast<size_t>(x) * 4u;
                    if (pixelOffset + 3u < pixels.size())
                    {
                        // BGRA premultiplied: OrangeRed is R=255, G~69, B=0, A=255.
                        const uint8_t b = pixels[pixelOffset];
                        const uint8_t r = pixels[pixelOffset + 2u];
                        const uint8_t a = pixels[pixelOffset + 3u];
                        if (r > 200u && b < 20u && a > 200u)
                        {
                            ++count;
                        }
                    }
                }
            }
            return count;
        }

        constexpr size_t CountBrightForegroundPixels(const std::vector<uint8_t>& pixels,
                                                     const UINT rowPitch,
                                                     const UINT left,
                                                     const UINT top,
                                                     const UINT right,
                                                     const UINT bottom) noexcept
        {
            size_t count = 0;
            for (UINT y = top; y < bottom; ++y)
            {
                const size_t rowOffset = static_cast<size_t>(y) * static_cast<size_t>(rowPitch);
                for (UINT x = left; x < right; ++x)
                {
                    const size_t pixelOffset = rowOffset + static_cast<size_t>(x) * 4u;
                    if (pixelOffset + 3u < pixels.size())
                    {
                        // BGRA premultiplied: white text glyphs have bright R, G, B and high alpha.
                        const uint8_t b = pixels[pixelOffset];
                        const uint8_t g = pixels[pixelOffset + 1u];
                        const uint8_t r = pixels[pixelOffset + 2u];
                        const uint8_t a = pixels[pixelOffset + 3u];
                        if (r > 120u && g > 120u && b > 120u && a > 200u)
                        {
                            ++count;
                        }
                    }
                }
            }
            return count;
        }

        struct WarpD2DRenderer
        {
            ComPtr<ID3D11Device> d3dDevice;
            ComPtr<ID3D11DeviceContext> d3dContext;
            ComPtr<ID3D11Texture2D> renderTargetTexture;
            ComPtr<ID3D11Texture2D> stagingTexture;
            ComPtr<ID2D1Factory2> d2dFactory;
            ComPtr<ID2D1Device1> d2dDevice;
            ComPtr<ID2D1DeviceContext> rt;
            ComPtr<ID2D1Bitmap1> targetBitmap;
            ComPtr<ID2D1DeviceContext> shadowCommandContext;
            ComPtr<ID2D1SolidColorBrush> shadowBrush;
            ComPtr<ID2D1SolidColorBrush> lineBrush;
            ComPtr<ID2D1SolidColorBrush> foregroundBrush;
            ComPtr<ID2D1SolidColorBrush> backgroundBrush;
            ComPtr<ID2D1SolidColorBrush> borderBrush;
            ComPtr<ID2D1Effect> shadowEffect;
            ComPtr<IDWriteFactory> writeFactory;
            ComPtr<IDWriteTextFormat> textFormat;

            void Initialize()
            {
                constexpr D3D_FEATURE_LEVEL featureLevels[] = {
                    D3D_FEATURE_LEVEL_11_1,
                    D3D_FEATURE_LEVEL_11_0,
                    D3D_FEATURE_LEVEL_10_1,
                    D3D_FEATURE_LEVEL_10_0,
                };

                HRESULT hr = D3D11CreateDevice(
                    nullptr,
                    D3D_DRIVER_TYPE_WARP,
                    nullptr,
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    featureLevels,
                    static_cast<UINT>(std::size(featureLevels)),
                    D3D11_SDK_VERSION,
                    &d3dDevice,
                    nullptr,
                    &d3dContext);
                Assert::AreEqual(S_OK, hr, L"D3D11CreateDevice (WARP) failed");

                constexpr D2D1_FACTORY_OPTIONS factoryOptions{ D2D1_DEBUG_LEVEL_NONE };
                hr = D2D1CreateFactory(
                    D2D1_FACTORY_TYPE_MULTI_THREADED,
                    factoryOptions,
                    d2dFactory.GetAddressOf());
                Assert::AreEqual(S_OK, hr, L"D2D1CreateFactory failed");

                ComPtr<IDXGIDevice> dxgiDevice;
                hr = d3dDevice.As(&dxgiDevice);
                Assert::AreEqual(S_OK, hr, L"QueryInterface IDXGIDevice failed");

                hr = d2dFactory->CreateDevice(dxgiDevice.Get(), &d2dDevice);
                Assert::AreEqual(S_OK, hr, L"CreateDevice failed");

                D3D11_TEXTURE2D_DESC rtDesc{};
                rtDesc.Width = CanvasWidth;
                rtDesc.Height = CanvasHeight;
                rtDesc.MipLevels = 1;
                rtDesc.ArraySize = 1;
                rtDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
                rtDesc.SampleDesc.Count = 1;
                rtDesc.Usage = D3D11_USAGE_DEFAULT;
                rtDesc.BindFlags = D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE;
                hr = d3dDevice->CreateTexture2D(&rtDesc, nullptr, &renderTargetTexture);
                Assert::AreEqual(S_OK, hr, L"CreateTexture2D (render target) failed");

                D3D11_TEXTURE2D_DESC stagingDesc = rtDesc;
                stagingDesc.Usage = D3D11_USAGE_STAGING;
                stagingDesc.BindFlags = 0;
                stagingDesc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
                hr = d3dDevice->CreateTexture2D(&stagingDesc, nullptr, &stagingTexture);
                Assert::AreEqual(S_OK, hr, L"CreateTexture2D (staging) failed");

                hr = d2dDevice->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE, &rt);
                Assert::AreEqual(S_OK, hr, L"CreateDeviceContext (rt) failed");

                ComPtr<IDXGISurface> surface;
                hr = renderTargetTexture.As(&surface);
                Assert::AreEqual(S_OK, hr, L"QueryInterface IDXGISurface failed");

                constexpr D2D1_BITMAP_PROPERTIES1 bitmapProps{
                    .pixelFormat = { .format = DXGI_FORMAT_B8G8R8A8_UNORM, .alphaMode = D2D1_ALPHA_MODE_PREMULTIPLIED },
                    .dpiX = 0.0f,
                    .dpiY = 0.0f,
                    .bitmapOptions = D2D1_BITMAP_OPTIONS_TARGET | D2D1_BITMAP_OPTIONS_CANNOT_DRAW,
                    .colorContext = nullptr
                };
                hr = rt->CreateBitmapFromDxgiSurface(surface.Get(), &bitmapProps, &targetBitmap);
                Assert::AreEqual(S_OK, hr, L"CreateBitmapFromDxgiSurface failed");
                rt->SetTarget(targetBitmap.Get());

                const D2D1::ColorF lineColor = D2D1::ColorF::OrangeRed;
                const D2D1::ColorF foregroundColor = D2D1::ColorF::White;
                const D2D1::ColorF backgroundColor(0.17f, 0.17f, 0.17f, 0.93f);
                const D2D1::ColorF borderColor(0.44f, 0.44f, 0.44f, 0.4f);

                hr = d2dDevice->CreateDeviceContext(D2D1_DEVICE_CONTEXT_OPTIONS_NONE, &shadowCommandContext);
                Assert::AreEqual(S_OK, hr, L"CreateDeviceContext (shadowCommandContext) failed");

                hr = shadowCommandContext->CreateSolidColorBrush(borderColor, &shadowBrush);
                Assert::AreEqual(S_OK, hr, L"CreateSolidColorBrush (shadowBrush) failed");

                hr = rt->CreateSolidColorBrush(lineColor, &lineBrush);
                Assert::AreEqual(S_OK, hr, L"CreateSolidColorBrush (lineBrush) failed");

                hr = rt->CreateSolidColorBrush(foregroundColor, &foregroundBrush);
                Assert::AreEqual(S_OK, hr, L"CreateSolidColorBrush (foregroundBrush) failed");

                hr = rt->CreateSolidColorBrush(backgroundColor, &backgroundBrush);
                Assert::AreEqual(S_OK, hr, L"CreateSolidColorBrush (backgroundBrush) failed");

                hr = rt->CreateSolidColorBrush(borderColor, &borderBrush);
                Assert::AreEqual(S_OK, hr, L"CreateSolidColorBrush (borderBrush) failed");

                hr = rt->CreateEffect(CLSID_D2D1Shadow, &shadowEffect);
                Assert::AreEqual(S_OK, hr, L"CreateEffect (CLSID_D2D1Shadow) failed");

                hr = shadowEffect->SetValue(D2D1_SHADOW_PROP_BLUR_STANDARD_DEVIATION, consts::SHADOW_RADIUS);
                Assert::AreEqual(S_OK, hr, L"SetValue (D2D1_SHADOW_PROP_BLUR_STANDARD_DEVIATION) failed");

                hr = shadowEffect->SetValue(D2D1_SHADOW_PROP_COLOR, D2D1::ColorF(0.0f, 0.0f, 0.0f, consts::SHADOW_OPACITY));
                Assert::AreEqual(S_OK, hr, L"SetValue (D2D1_SHADOW_PROP_COLOR) failed");

                hr = DWriteCreateFactory(
                    DWRITE_FACTORY_TYPE_SHARED,
                    __uuidof(IDWriteFactory),
                    reinterpret_cast<IUnknown**>(writeFactory.GetAddressOf()));
                Assert::AreEqual(S_OK, hr, L"DWriteCreateFactory failed");

                hr = writeFactory->CreateTextFormat(
                    L"Segoe UI",
                    nullptr,
                    DWRITE_FONT_WEIGHT_NORMAL,
                    DWRITE_FONT_STYLE_NORMAL,
                    DWRITE_FONT_STRETCH_NORMAL,
                    consts::FONT_SIZE,
                    L"en-US",
                    &textFormat);
                Assert::AreEqual(S_OK, hr, L"CreateTextFormat failed");

                hr = textFormat->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);
                Assert::AreEqual(S_OK, hr, L"SetTextAlignment failed");
                hr = textFormat->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
                Assert::AreEqual(S_OK, hr, L"SetParagraphAlignment failed");
                hr = textFormat->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
                Assert::AreEqual(S_OK, hr, L"SetWordWrapping failed");
            }

            void DrawAliasedOrangeRect(const D2D1_RECT_F& rect) const
            {
                rt->SetTransform(D2D1::Matrix3x2F::Translation(0.5f, 0.5f));
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE_ALIASED);
                rt->DrawRectangle(rect, lineBrush.Get());
                rt->SetTransform(D2D1::Matrix3x2F::Identity());
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
            }

            void DrawMeasurementPill(const D2D1_RECT_F& textRect, const std::wstring_view text) const
            {
                const float boxWidth = textRect.right - textRect.left;
                const float boxHeight = textRect.bottom - textRect.top;
                Assert::IsTrue(boxWidth > 0.0f && boxHeight > 0.0f, L"Pill dimensions must be positive");

                const D2D1_ROUNDED_RECT textBoxRect{
                    .rect = textRect,
                    .radiusX = consts::TEXT_BOX_CORNER_RADIUS,
                    .radiusY = consts::TEXT_BOX_CORNER_RADIUS
                };

                HRESULT hr = D2DRenderingHelpers::DrawRoundedRectShadow(
                    rt.Get(),
                    shadowCommandContext.Get(),
                    shadowBrush.Get(),
                    shadowEffect.Get(),
                    textBoxRect,
                    consts::SHADOW_OFFSET);
                Assert::AreEqual(S_OK, hr, L"DrawRoundedRectShadow failed");

                ComPtr<ID2D1Image> detachedInput;
                shadowEffect->GetInput(0, &detachedInput);
                Assert::IsNull(detachedInput.Get(), L"shadowEffect input 0 must be detached after DrawRoundedRectShadow");

                ComPtr<ID2D1Image> detachedTarget;
                shadowCommandContext->GetTarget(&detachedTarget);
                Assert::IsNull(detachedTarget.Get(), L"shadowCommandContext target must be detached after DrawRoundedRectShadow");

                rt->DrawRoundedRectangle(textBoxRect, borderBrush.Get());
                D2D1_ROUNDED_RECT innerRect = textBoxRect;
                innerRect.rect.left += 1.0f;
                innerRect.rect.top += 1.0f;
                innerRect.rect.right -= 1.0f;
                innerRect.rect.bottom -= 1.0f;
                rt->FillRoundedRectangle(innerRect, backgroundBrush.Get());

                ComPtr<IDWriteTextLayout> textLayout;
                hr = writeFactory->CreateTextLayout(
                    text.data(),
                    static_cast<UINT32>(text.size()),
                    textFormat.Get(),
                    boxWidth,
                    boxHeight,
                    &textLayout);
                Assert::AreEqual(S_OK, hr, L"CreateTextLayout failed");

                rt->DrawTextLayout(D2D1::Point2F(textRect.left, textRect.top), textLayout.Get(), foregroundBrush.Get());
            }

            std::vector<uint8_t> ReadbackPixels(UINT& rowPitch) const
            {
                d3dContext->CopyResource(stagingTexture.Get(), renderTargetTexture.Get());

                D3D11_MAPPED_SUBRESOURCE mapped{};
                const HRESULT hr = d3dContext->Map(stagingTexture.Get(), 0, D3D11_MAP_READ, 0, &mapped);
                Assert::AreEqual(S_OK, hr, L"Map(stagingTexture) failed");

                rowPitch = mapped.RowPitch;
                const size_t totalBytes = static_cast<size_t>(mapped.RowPitch) * static_cast<size_t>(CanvasHeight);
                std::vector<uint8_t> pixels(totalBytes);
                const auto* src = static_cast<const uint8_t*>(mapped.pData);
                std::copy(src, src + totalBytes, pixels.begin());

                d3dContext->Unmap(stagingTexture.Get(), 0);
                return pixels;
            }
        };
    }

    TEST_CLASS (D2DRenderingTests)
    {
    public:
        TEST_METHOD (ConsecutiveFramesRenderOrangeRectAndTextPillWithoutDrops)
        {
            WarpD2DRenderer renderer;
            renderer.Initialize();

            constexpr D2D1_RECT_F orangeRect{ 40.0f, 40.0f, 260.0f, 180.0f };
            constexpr D2D1_RECT_F pillRect{ 300.0f, 100.0f, 460.0f, 136.0f };
            constexpr int FrameCount = 20;

            for (int frame = 0; frame < FrameCount; ++frame)
            {
                renderer.rt->BeginDraw();
                renderer.rt->Clear(D2D1::ColorF(0.0f, 0.0f, 0.0f, 0.0f));

                renderer.DrawAliasedOrangeRect(orangeRect);
                renderer.DrawMeasurementPill(pillRect, L"220 x 140");

                const HRESULT endDrawHr = renderer.rt->EndDraw();
                Assert::AreEqual(S_OK, endDrawHr, L"EndDraw must succeed on every consecutive frame");

                UINT rowPitch = 0;
                const std::vector<uint8_t> pixels = renderer.ReadbackPixels(rowPitch);

                const size_t orangePixels = CountOrangePixels(pixels, rowPitch, 39, 39, 262, 182);
                Assert::IsTrue(orangePixels > 100, L"Orange rectangle border must render on every frame");

                const size_t pillFillPixels = CountNonZeroAlphaPixels(pixels, rowPitch, 305, 105, 455, 131);
                Assert::IsTrue(pillFillPixels > 1000, L"Text pill background must render on every frame");

                const size_t pillTextPixels = CountBrightForegroundPixels(pixels, rowPitch, 305, 105, 455, 131);
                Assert::IsTrue(pillTextPixels > 10, L"Text pill glyphs must render on every frame");

                const size_t shadowPixels = CountNonZeroAlphaPixels(pixels, rowPitch, 315, 138, 455, 143);
                Assert::IsTrue(shadowPixels > 50, L"Text pill drop shadow must render below the pill on every frame");
            }
        }

        TEST_METHOD (MultiplePillsInSingleFrameRenderDistinctPillsAndShadows)
        {
            WarpD2DRenderer renderer;
            renderer.Initialize();

            struct PillSpec
            {
                D2D1_RECT_F rect{};
                std::wstring_view text;
            };

            constexpr std::array<PillSpec, 3> pills = { {
                { { 30.0f, 30.0f, 150.0f, 64.0f }, L"80 x 40" },
                { { 220.0f, 160.0f, 400.0f, 200.0f }, L"1280 x 720" },
                { { 360.0f, 320.0f, 590.0f, 370.0f }, L"3472 x 2176" },
            } };

            renderer.rt->BeginDraw();
            renderer.rt->Clear(D2D1::ColorF(0.0f, 0.0f, 0.0f, 0.0f));

            for (const auto& pill : pills)
            {
                renderer.DrawMeasurementPill(pill.rect, pill.text);
            }

            const HRESULT endDrawHr = renderer.rt->EndDraw();
            Assert::AreEqual(S_OK, endDrawHr, L"EndDraw must succeed when drawing multiple pills in one frame");

            UINT rowPitch = 0;
            const std::vector<uint8_t> pixels = renderer.ReadbackPixels(rowPitch);

            for (const auto& pill : pills)
            {
                const UINT left = static_cast<UINT>(pill.rect.left);
                const UINT top = static_cast<UINT>(pill.rect.top);
                const UINT right = static_cast<UINT>(pill.rect.right);
                const UINT bottom = static_cast<UINT>(pill.rect.bottom);

                const size_t fillPixels = CountNonZeroAlphaPixels(pixels, rowPitch, left + 5, top + 5, right - 5, bottom - 5);
                Assert::IsTrue(fillPixels > 500, L"Each pill must have non-zero interior background pixels");

                const size_t textPixels = CountBrightForegroundPixels(pixels, rowPitch, left + 5, top + 5, right - 5, bottom - 5);
                Assert::IsTrue(textPixels > 10, L"Each pill must have visible foreground text glyphs");

                const size_t shadowPixels = CountNonZeroAlphaPixels(pixels, rowPitch, left + 15, bottom + 2, right - 5, bottom + 6);
                Assert::IsTrue(shadowPixels > 20, L"Each pill must cast its own drop shadow");
            }

            // Verify an unrendered gap region remains completely transparent (no stale full-screen shadow bleed).
            const size_t gapPixels = CountNonZeroAlphaPixels(pixels, rowPitch, 20, 260, 150, 340);
            Assert::AreEqual(static_cast<size_t>(0), gapPixels, L"Unrendered gap between pills must stay transparent");
        }

        TEST_METHOD (DefaultDeviceContextDpiYieldsUnitPixelsPerDip)
        {
            WarpD2DRenderer renderer;
            renderer.Initialize();

            FLOAT dpiX = 0.0f;
            FLOAT dpiY = 0.0f;
            renderer.rt->GetDpi(&dpiX, &dpiY);

            Assert::AreEqual(96.0f, dpiX, DpiTolerance, L"Default ID2D1DeviceContext dpiX should be 96.0");
            Assert::AreEqual(96.0f, dpiY, DpiTolerance, L"Default ID2D1DeviceContext dpiY should be 96.0");

            FLOAT pixelsPerDip = 0.0f;
            const HRESULT hr = D2DRenderingHelpers::GetRenderTargetPixelsPerDip(renderer.rt.Get(), &pixelsPerDip);
            Assert::AreEqual(S_OK, hr, L"GetRenderTargetPixelsPerDip should succeed for valid render target");
            Assert::AreEqual(1.0f, pixelsPerDip, DpiTolerance, L"Default 96 DPI should yield 1.0 pixels per DIP");
        }

        TEST_METHOD (ComputePixelsPerDipScalesStandardDpiValues)
        {
            struct DpiTestCase
            {
                float dpi{};
                float expectedPixelsPerDip{};
            };

            constexpr std::array<DpiTestCase, 6> cases = { {
                { 96.0f, 1.0f },
                { 120.0f, 1.25f },
                { 144.0f, 1.5f },
                { 192.0f, 2.0f },
                { 0.0f, 1.0f },
                { -96.0f, 1.0f },
            } };

            for (const auto& testCase : cases)
            {
                Assert::AreEqual(
                    testCase.expectedPixelsPerDip,
                    D2DRenderingHelpers::ComputePixelsPerDip(testCase.dpi),
                    DpiTolerance,
                    L"ComputePixelsPerDip returned unexpected scale");
            }

            WarpD2DRenderer renderer;
            renderer.Initialize();

            constexpr std::array<DpiTestCase, 3> contextDpiCases = { {
                { 96.0f, 1.0f },
                { 144.0f, 1.5f },
                { 192.0f, 2.0f },
            } };

            for (const auto& testCase : contextDpiCases)
            {
                renderer.rt->SetDpi(testCase.dpi, testCase.dpi);
                FLOAT pixelsPerDip = 0.0f;
                const HRESULT hr = D2DRenderingHelpers::GetRenderTargetPixelsPerDip(renderer.rt.Get(), &pixelsPerDip);
                Assert::AreEqual(S_OK, hr, L"GetRenderTargetPixelsPerDip failed after SetDpi");
                Assert::AreEqual(
                    testCase.expectedPixelsPerDip,
                    pixelsPerDip,
                    DpiTolerance,
                    L"GetRenderTargetPixelsPerDip should match configured device context DPI");
            }

            FLOAT ignored = 0.0f;
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::GetRenderTargetPixelsPerDip(nullptr, &ignored),
                L"GetRenderTargetPixelsPerDip must reject null render target");
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::GetRenderTargetPixelsPerDip(renderer.rt.Get(), nullptr),
                L"GetRenderTargetPixelsPerDip must reject null output pointer");
        }

        TEST_METHOD (RecordRoundedRectShadowCommandListProducesLocalBoundsAndDetachesTarget)
        {
            WarpD2DRenderer renderer;
            renderer.Initialize();

            constexpr D2D1_ROUNDED_RECT screenSpacePill{
                .rect = { 300.0f, 100.0f, 460.0f, 136.0f },
                .radiusX = consts::TEXT_BOX_CORNER_RADIUS,
                .radiusY = consts::TEXT_BOX_CORNER_RADIUS
            };

            ComPtr<ID2D1CommandList> shadowCmdList;
            HRESULT hr = D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                renderer.shadowCommandContext.Get(),
                renderer.shadowBrush.Get(),
                screenSpacePill,
                &shadowCmdList);
            Assert::AreEqual(S_OK, hr, L"RecordRoundedRectShadowCommandList should succeed for positive pill rect");
            Assert::IsNotNull(shadowCmdList.Get(), L"Recorded command list must not be null");

            ComPtr<ID2D1Image> targetAfterRecord;
            renderer.shadowCommandContext->GetTarget(&targetAfterRecord);
            Assert::IsNull(targetAfterRecord.Get(), L"shadowCommandContext target must be reset to nullptr after recording");

            // GetImageLocalBounds succeeds only on a closed command list and verifies compact local-space bounds.
            D2D1_RECT_F localBounds{};
            hr = renderer.rt->GetImageLocalBounds(shadowCmdList.Get(), &localBounds);
            Assert::AreEqual(S_OK, hr, L"GetImageLocalBounds must succeed on closed shadow command list");
            Assert::AreEqual(0.0f, localBounds.left, 0.01f, L"Shadow command list left bound must start at local 0");
            Assert::AreEqual(0.0f, localBounds.top, 0.01f, L"Shadow command list top bound must start at local 0");
            Assert::AreEqual(160.0f, localBounds.right, 0.01f, L"Shadow command list right bound must match pill width");
            Assert::AreEqual(36.0f, localBounds.bottom, 0.01f, L"Shadow command list bottom bound must match pill height");

            constexpr D2D1_ROUNDED_RECT zeroWidthPill{
                .rect = { 10.0f, 10.0f, 10.0f, 40.0f },
                .radiusX = consts::TEXT_BOX_CORNER_RADIUS,
                .radiusY = consts::TEXT_BOX_CORNER_RADIUS
            };
            constexpr D2D1_ROUNDED_RECT negativeHeightPill{
                .rect = { 10.0f, 50.0f, 100.0f, 20.0f },
                .radiusX = consts::TEXT_BOX_CORNER_RADIUS,
                .radiusY = consts::TEXT_BOX_CORNER_RADIUS
            };

            ComPtr<ID2D1CommandList> invalidCmdList;
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                    renderer.shadowCommandContext.Get(),
                    renderer.shadowBrush.Get(),
                    zeroWidthPill,
                    &invalidCmdList),
                L"Zero-width pill rect must return E_INVALIDARG");
            Assert::IsNull(invalidCmdList.Get(), L"Output command list must remain null on zero-width failure");

            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                    renderer.shadowCommandContext.Get(),
                    renderer.shadowBrush.Get(),
                    negativeHeightPill,
                    &invalidCmdList),
                L"Negative-height pill rect must return E_INVALIDARG");
            Assert::IsNull(invalidCmdList.Get(), L"Output command list must remain null on negative-height failure");

            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                    nullptr,
                    renderer.shadowBrush.Get(),
                    screenSpacePill,
                    &invalidCmdList),
                L"Null shadowCommandContext must return E_INVALIDARG");
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                    renderer.shadowCommandContext.Get(),
                    nullptr,
                    screenSpacePill,
                    &invalidCmdList),
                L"Null shadowBrush must return E_INVALIDARG");
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                    renderer.shadowCommandContext.Get(),
                    renderer.shadowBrush.Get(),
                    screenSpacePill,
                    nullptr),
                L"Null outCommandList must return E_INVALIDARG");

            renderer.shadowCommandContext->GetTarget(&targetAfterRecord);
            Assert::IsNull(targetAfterRecord.Get(), L"shadowCommandContext target must remain nullptr after rejected calls");
        }

        TEST_METHOD (DrawShadowCommandListAppliesOffsetAndDetachesEffectInput)
        {
            WarpD2DRenderer renderer;
            renderer.Initialize();

            constexpr D2D1_RECT_F pillRect{ 120.0f, 80.0f, 260.0f, 120.0f };
            constexpr D2D1_ROUNDED_RECT pillRoundedRect{
                .rect = pillRect,
                .radiusX = consts::TEXT_BOX_CORNER_RADIUS,
                .radiusY = consts::TEXT_BOX_CORNER_RADIUS
            };
            constexpr D2D1_POINT_2F targetOffset = D2DRenderingHelpers::ComputeShadowTargetOffset(pillRect, consts::SHADOW_OFFSET);
            Assert::AreEqual(pillRect.left + consts::SHADOW_OFFSET, targetOffset.x, DpiTolerance, L"Shadow X offset mismatch");
            Assert::AreEqual(pillRect.top + consts::SHADOW_OFFSET, targetOffset.y, DpiTolerance, L"Shadow Y offset mismatch");

            ComPtr<ID2D1CommandList> shadowCmdList;
            HRESULT hr = D2DRenderingHelpers::RecordRoundedRectShadowCommandList(
                renderer.shadowCommandContext.Get(),
                renderer.shadowBrush.Get(),
                pillRoundedRect,
                &shadowCmdList);
            Assert::AreEqual(S_OK, hr, L"RecordRoundedRectShadowCommandList failed");

            renderer.rt->BeginDraw();
            renderer.rt->Clear(D2D1::ColorF(0.0f, 0.0f, 0.0f, 0.0f));

            hr = D2DRenderingHelpers::DrawShadowCommandList(
                renderer.rt.Get(),
                renderer.shadowEffect.Get(),
                shadowCmdList.Get(),
                targetOffset);
            Assert::AreEqual(S_OK, hr, L"DrawShadowCommandList should succeed");

            ComPtr<ID2D1Image> detachedInput;
            renderer.shadowEffect->GetInput(0, &detachedInput);
            Assert::IsNull(detachedInput.Get(), L"shadowEffect input 0 must be detached immediately after DrawShadowCommandList");

            const HRESULT endDrawHr = renderer.rt->EndDraw();
            Assert::AreEqual(S_OK, endDrawHr, L"EndDraw must succeed after DrawShadowCommandList");

            UINT rowPitch = 0;
            const std::vector<uint8_t> pixels = renderer.ReadbackPixels(rowPitch);

            const size_t shadowPixels = CountNonZeroAlphaPixels(pixels, rowPitch, 130, 90, 260, 125);
            Assert::IsTrue(shadowPixels > 100, L"DrawShadowCommandList must render visible shadow pixels at offset");

            const size_t farRegionPixels = CountNonZeroAlphaPixels(pixels, rowPitch, 400, 300, 560, 420);
            Assert::AreEqual(static_cast<size_t>(0), farRegionPixels, L"Far canvas region must remain transparent");

            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::DrawShadowCommandList(nullptr, renderer.shadowEffect.Get(), shadowCmdList.Get(), targetOffset),
                L"Null targetContext must return E_INVALIDARG");
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::DrawShadowCommandList(renderer.rt.Get(), nullptr, shadowCmdList.Get(), targetOffset),
                L"Null shadowEffect must return E_INVALIDARG");
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::DrawShadowCommandList(renderer.rt.Get(), renderer.shadowEffect.Get(), nullptr, targetOffset),
                L"Null shadowCommandList must return E_INVALIDARG");

            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::DrawRoundedRectShadow(
                    nullptr,
                    renderer.shadowCommandContext.Get(),
                    renderer.shadowBrush.Get(),
                    renderer.shadowEffect.Get(),
                    pillRoundedRect,
                    consts::SHADOW_OFFSET),
                L"DrawRoundedRectShadow must reject null targetContext");
            Assert::AreEqual(
                E_INVALIDARG,
                D2DRenderingHelpers::DrawRoundedRectShadow(
                    renderer.rt.Get(),
                    renderer.shadowCommandContext.Get(),
                    renderer.shadowBrush.Get(),
                    nullptr,
                    pillRoundedRect,
                    consts::SHADOW_OFFSET),
                L"DrawRoundedRectShadow must reject null shadowEffect");

            renderer.shadowEffect->GetInput(0, &detachedInput);
            Assert::IsNull(detachedInput.Get(), L"shadowEffect input 0 must remain detached after rejected calls");

            ComPtr<ID2D1Image> detachedTarget;
            renderer.shadowCommandContext->GetTarget(&detachedTarget);
            Assert::IsNull(detachedTarget.Get(), L"shadowCommandContext target must remain nullptr after rejected calls");
        }
    };
}
