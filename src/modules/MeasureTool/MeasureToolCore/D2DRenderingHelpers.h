// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#pragma once

#include <d2d1_1.h>
#include <d2d1effects.h>

namespace D2DRenderingHelpers
{
    constexpr float DefaultDpi = 96.0f;

    [[nodiscard]] constexpr float ComputePixelsPerDip(const float dpiX) noexcept
    {
        return dpiX > 0.0f ? dpiX / DefaultDpi : 1.0f;
    }

    [[nodiscard]] inline HRESULT GetRenderTargetPixelsPerDip(
        ID2D1RenderTarget* renderTarget,
        FLOAT* pixelsPerDip) noexcept
    {
        if (renderTarget == nullptr || pixelsPerDip == nullptr)
        {
            return E_INVALIDARG;
        }

        FLOAT dpiX = DefaultDpi;
        FLOAT dpiY = DefaultDpi;
        renderTarget->GetDpi(&dpiX, &dpiY);
        *pixelsPerDip = ComputePixelsPerDip(dpiX);
        return S_OK;
    }

    [[nodiscard]] constexpr D2D1_POINT_2F ComputeShadowTargetOffset(
        const D2D1_RECT_F& textRect,
        const float shadowOffset) noexcept
    {
        return D2D1_POINT_2F{ .x = textRect.left + shadowOffset, .y = textRect.top + shadowOffset };
    }

    // Records a compact local-space rounded rectangle into a closed ID2D1CommandList.
    // Fresh command lists start empty, so Clear() is intentionally omitted to keep bounds finite.
    [[nodiscard]] inline HRESULT RecordRoundedRectShadowCommandList(
        ID2D1DeviceContext* shadowCommandContext,
        ID2D1Brush* shadowBrush,
        const D2D1_ROUNDED_RECT& textBoxRect,
        ID2D1CommandList** outCommandList) noexcept
    {
        if (outCommandList == nullptr)
        {
            return E_INVALIDARG;
        }

        *outCommandList = nullptr;

        if (shadowCommandContext == nullptr || shadowBrush == nullptr)
        {
            return E_INVALIDARG;
        }

        const float boxWidth = textBoxRect.rect.right - textBoxRect.rect.left;
        const float boxHeight = textBoxRect.rect.bottom - textBoxRect.rect.top;
        if (!(boxWidth > 0.0f && boxHeight > 0.0f))
        {
            return E_INVALIDARG;
        }

        ID2D1CommandList* commandList = nullptr;
        HRESULT hr = shadowCommandContext->CreateCommandList(&commandList);
        if (FAILED(hr))
        {
            return hr;
        }

        const D2D1_ROUNDED_RECT localShadowRect{
            .rect = D2D1::RectF(0.0f, 0.0f, boxWidth, boxHeight),
            .radiusX = textBoxRect.radiusX,
            .radiusY = textBoxRect.radiusY
        };

        // Direct2D requires detaching the command list target after EndDraw() and before Close().
        shadowCommandContext->SetTarget(commandList);
        shadowCommandContext->BeginDraw();
        shadowCommandContext->FillRoundedRectangle(localShadowRect, shadowBrush);
        hr = shadowCommandContext->EndDraw();
        shadowCommandContext->SetTarget(nullptr);

        if (FAILED(hr))
        {
            commandList->Release();
            return hr;
        }

        hr = commandList->Close();
        if (FAILED(hr))
        {
            commandList->Release();
            return hr;
        }

        *outCommandList = commandList;
        return S_OK;
    }

    // Draws a recorded shadow command list through shadowEffect at targetOffset and
    // unconditionally detaches shadowEffect input 0 afterwards to avoid retaining the command list.
    [[nodiscard]] inline HRESULT DrawShadowCommandList(
        ID2D1DeviceContext* targetContext,
        ID2D1Effect* shadowEffect,
        ID2D1CommandList* shadowCommandList,
        const D2D1_POINT_2F targetOffset) noexcept
    {
        if (targetContext == nullptr || shadowEffect == nullptr || shadowCommandList == nullptr)
        {
            return E_INVALIDARG;
        }

        shadowEffect->SetInput(0, shadowCommandList);
        targetContext->DrawImage(shadowEffect, targetOffset, D2D1_INTERPOLATION_MODE_LINEAR);
        shadowEffect->SetInput(0, nullptr);
        return S_OK;
    }

    [[nodiscard]] inline HRESULT DrawRoundedRectShadow(
        ID2D1DeviceContext* targetContext,
        ID2D1DeviceContext* shadowCommandContext,
        ID2D1Brush* shadowBrush,
        ID2D1Effect* shadowEffect,
        const D2D1_ROUNDED_RECT& textBoxRect,
        const float shadowOffset) noexcept
    {
        if (targetContext == nullptr || shadowEffect == nullptr)
        {
            return E_INVALIDARG;
        }

        ID2D1CommandList* shadowCmdList = nullptr;
        HRESULT hr = RecordRoundedRectShadowCommandList(shadowCommandContext, shadowBrush, textBoxRect, &shadowCmdList);
        if (FAILED(hr))
        {
            return hr;
        }

        hr = DrawShadowCommandList(
            targetContext,
            shadowEffect,
            shadowCmdList,
            ComputeShadowTargetOffset(textBoxRect.rect, shadowOffset));
        shadowCmdList->Release();
        return hr;
    }
}
