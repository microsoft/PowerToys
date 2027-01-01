// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.UI.Controls;
using Microsoft.CmdPal.UI.ViewModels.Settings;
using Microsoft.UI.Xaml;

namespace Microsoft.CmdPal.UI.Dock;

internal enum DockPreviewFidelity
{
    Runtime,
    NoRuntimeWindow,
    RuntimeAutoHidden,
    NoMonitor,
}

internal sealed record DockPreviewSnapshot(
    string MonitorId,
    string MonitorName,
    int RuntimeWindowCount,
    DockPreviewFidelity Fidelity,
    DockSide Side,
    DockSize ConfiguredSize,
    DockSize EffectiveSize,
    double MonitorWidthDip,
    double MonitorHeightDip,
    double WindowLeftDip,
    double WindowTopDip,
    double WindowWidthDip,
    double WindowHeightDip,
    IReadOnlyList<ThemeBuilderDockPreviewBand> StartBands,
    IReadOnlyList<ThemeBuilderDockPreviewBand> CenterBands,
    IReadOnlyList<ThemeBuilderDockPreviewBand> EndBands)
{
    public int StartBandCount => StartBands.Count;

    public int CenterBandCount => CenterBands.Count;

    public int EndBandCount => EndBands.Count;

    public int IslandCount =>
        (StartBands.Count > 0 ? 1 : 0) +
        (CenterBands.Count > 0 ? 1 : 0) +
        (EndBands.Count > 0 ? 1 : 0);

    public int ItemCount =>
        StartBands.Sum(static band => band.Items.Count) +
        CenterBands.Sum(static band => band.Items.Count) +
        EndBands.Sum(static band => band.Items.Count);

    public bool IsRuntimeExact => Fidelity == DockPreviewFidelity.Runtime;
}

internal readonly record struct DockPreviewWindowMetrics(
    double LeftDip,
    double TopDip,
    double WidthDip,
    double HeightDip,
    bool IsRevealed);

internal readonly record struct DockPreviewLayout(
    double Left,
    double Top,
    double Width,
    double Height,
    HorizontalAlignment HorizontalAlignment,
    VerticalAlignment VerticalAlignment)
{
    public static DockPreviewLayout FromSnapshot(DockPreviewSnapshot snapshot)
    {
        if (snapshot.IsRuntimeExact &&
            snapshot.WindowWidthDip > 0 &&
            snapshot.WindowHeightDip > 0)
        {
            return new(
                snapshot.WindowLeftDip,
                snapshot.WindowTopDip,
                snapshot.WindowWidthDip,
                snapshot.WindowHeightDip,
                AlignmentForSide(snapshot.Side),
                AlignmentForEdge(snapshot.Side));
        }

        var crossAxis = DockGeometry.GetCrossAxisSize(snapshot.EffectiveSize, snapshot.Side);
        var horizontal = DockGeometry.IsHorizontal(snapshot.Side);
        var width = horizontal ? snapshot.MonitorWidthDip : crossAxis;
        var height = horizontal ? crossAxis : snapshot.MonitorHeightDip;
        var left = snapshot.Side == DockSide.Right ? snapshot.MonitorWidthDip - width : 0;
        var top = snapshot.Side == DockSide.Bottom ? snapshot.MonitorHeightDip - height : 0;

        return new(
            left,
            top,
            width,
            height,
            AlignmentForSide(snapshot.Side),
            AlignmentForEdge(snapshot.Side));
    }

    private static HorizontalAlignment AlignmentForSide(DockSide side) =>
        side switch
        {
            DockSide.Left => HorizontalAlignment.Left,
            DockSide.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Stretch,
        };

    private static VerticalAlignment AlignmentForEdge(DockSide side) =>
        side switch
        {
            DockSide.Top => VerticalAlignment.Top,
            DockSide.Bottom => VerticalAlignment.Bottom,
            _ => VerticalAlignment.Stretch,
        };
}

internal readonly record struct DockPreviewOverviewLayout(
    double Left,
    double Top,
    double Width,
    double Height,
    double SourceLongAxisSize,
    bool IsLongAxisCompressed)
{
    public static DockPreviewOverviewLayout FromSnapshot(
        DockPreviewSnapshot snapshot,
        double availableWidth,
        double availableHeight)
    {
        var source = DockPreviewLayout.FromSnapshot(snapshot);
        var horizontal = DockGeometry.IsHorizontal(snapshot.Side);
        var crossAxis = DockGeometry.GetCrossAxisSize(snapshot.EffectiveSize, snapshot.Side);
        var sourceLongAxis = horizontal ? source.Width : source.Height;

        if (horizontal)
        {
            var width = Math.Min(Math.Max(availableWidth, 0), sourceLongAxis);
            var top = snapshot.Side == DockSide.Bottom
                ? Math.Max(availableHeight - crossAxis, 0)
                : 0;

            return new(
                0,
                top,
                width,
                crossAxis,
                sourceLongAxis,
                width < sourceLongAxis);
        }

        var height = Math.Min(Math.Max(availableHeight, 0), sourceLongAxis);
        var left = snapshot.Side == DockSide.Right
            ? Math.Max(availableWidth - crossAxis, 0)
            : 0;

        return new(
            left,
            0,
            crossAxis,
            height,
            sourceLongAxis,
            height < sourceLongAxis);
    }
}
