// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.Globalization;

using FancyZonesCLI.Utils;
using FancyZonesEditorCommon.Data;
using FancyZonesEditorCommon.Utils;

namespace FancyZonesCLI.CommandLine.Commands;

internal sealed partial class SetLayoutCommand : FancyZonesBaseCommand
{
    private const string DefaultLayoutUuid = "{00000000-0000-0000-0000-000000000000}";

    private readonly Argument<string> _layoutId;
    private readonly Option<int?> _monitor;
    private readonly Option<bool> _all;

    public SetLayoutCommand()
        : base("set-layout", Properties.Resources.cmd_set_layout)
    {
        Aliases.Add("s");

        _layoutId = new Argument<string>("layout") { Description = Properties.Resources.set_layout_arg_layout };
        Arguments.Add(_layoutId);

        _monitor = new Option<int?>("--monitor", "-m") { Description = Properties.Resources.set_layout_opt_monitor };
        _monitor.Validators.Add(result =>
        {
            // Reading the value of an unparsable token throws inside a validator, so parse it the
            // same way System.CommandLine does and let it report its own error for invalid input.
            if (result.Tokens.Count == 1
                && int.TryParse(result.Tokens[0].Value, NumberStyles.Integer, CultureInfo.CurrentCulture, out int monitor)
                && monitor < 1)
            {
                result.AddError(Properties.Resources.set_layout_error_monitor_index);
            }
        });

        _all = new Option<bool>("--all", "-a") { Description = Properties.Resources.set_layout_opt_all };

        Options.Add(_monitor);
        Options.Add(_all);

        Validators.Add(commandResult =>
        {
            // Check for --monitor by presence; GetValue throws when its token failed to parse.
            bool hasMonitor = commandResult.GetResult(_monitor) is not null;
            bool all = commandResult.GetValue(_all);

            if (hasMonitor && all)
            {
                commandResult.AddError(Properties.Resources.set_layout_error_both_options);
            }
        });
    }

    protected override string Execute(ParseResult parseResult)
    {
        // FancyZones running guard is handled by FancyZonesBaseCommand.
        string layout = parseResult.GetValue(_layoutId);
        int? monitor = parseResult.GetValue(_monitor);
        bool all = parseResult.GetValue(_all);
        Logger.LogInfo($"SetLayout called with layout: '{layout}', monitor: {(monitor.HasValue ? monitor.Value.ToString(CultureInfo.InvariantCulture) : "<default>")}, all: {all}");

        var (targetCustomLayout, targetTemplate) = ResolveTargetLayout(layout);

        var editorParams = ReadEditorParametersWithRefresh();
        var appliedLayouts = FancyZonesDataIO.ReadAppliedLayouts();

        List<int> monitorsToUpdate = GetMonitorsToUpdate(editorParams, monitor, all);
        List<AppliedLayouts.AppliedLayoutWrapper> newLayouts = BuildNewLayouts(editorParams, monitorsToUpdate, targetCustomLayout, targetTemplate);
        var updatedLayouts = MergeWithHistoricalLayouts(appliedLayouts, newLayouts, editorParams.Monitors);

        Logger.LogInfo($"Writing {updatedLayouts.AppliedLayouts?.Count ?? 0} layouts to file");
        FancyZonesDataIO.WriteAppliedLayouts(updatedLayouts);
        Logger.LogInfo($"Applied layouts file updated for {monitorsToUpdate.Count} monitor(s)");

        NativeMethods.NotifyFancyZones(NativeMethods.WM_PRIV_APPLIED_LAYOUTS_FILE_UPDATE);
        Logger.LogInfo("FancyZones notified of layout change");

        return BuildSuccessMessage(layout, monitor, all);
    }

    private static string BuildSuccessMessage(string layout, int? monitor, bool all)
    {
        if (all)
        {
            return string.Format(CultureInfo.InvariantCulture, Properties.Resources.set_layout_success_all, layout);
        }

        if (monitor.HasValue)
        {
            return string.Format(CultureInfo.InvariantCulture, Properties.Resources.set_layout_success_monitor, layout, monitor.Value);
        }

        return string.Format(CultureInfo.InvariantCulture, Properties.Resources.set_layout_success_default, layout);
    }

    private static (CustomLayouts.CustomLayoutWrapper? TargetCustomLayout, LayoutTemplates.TemplateLayoutWrapper? TargetTemplate) ResolveTargetLayout(string layout)
    {
        var customLayouts = FancyZonesDataIO.ReadCustomLayouts();
        CustomLayouts.CustomLayoutWrapper? targetCustomLayout = FindCustomLayout(customLayouts, layout);

        LayoutTemplates.TemplateLayoutWrapper? targetTemplate = null;
        if (!targetCustomLayout.HasValue || string.IsNullOrEmpty(targetCustomLayout.Value.Uuid))
        {
            var templates = FancyZonesDataIO.ReadLayoutTemplates();
            targetTemplate = FindTemplate(templates, layout);

            if (targetCustomLayout.HasValue && string.IsNullOrEmpty(targetCustomLayout.Value.Uuid))
            {
                targetCustomLayout = null;
            }
        }

        if (!targetCustomLayout.HasValue && !targetTemplate.HasValue)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, Properties.Resources.set_layout_error_not_found, layout));
        }

        return (targetCustomLayout, targetTemplate);
    }

    private static CustomLayouts.CustomLayoutWrapper? FindCustomLayout(CustomLayouts.CustomLayoutListWrapper customLayouts, string layout)
    {
        if (customLayouts.CustomLayouts == null)
        {
            return null;
        }

        // Normalize GUID to Windows format with braces (supports input with or without braces)
        string normalizedLayout = GuidHelper.NormalizeGuid(layout) ?? layout;

        foreach (var customLayout in customLayouts.CustomLayouts)
        {
            if (customLayout.Uuid.Equals(normalizedLayout, StringComparison.OrdinalIgnoreCase))
            {
                return customLayout;
            }
        }

        return null;
    }

    private static LayoutTemplates.TemplateLayoutWrapper? FindTemplate(LayoutTemplates.TemplateLayoutsListWrapper templates, string layout)
    {
        if (templates.LayoutTemplates == null)
        {
            return null;
        }

        foreach (var template in templates.LayoutTemplates)
        {
            if (template.Type.Equals(layout, StringComparison.OrdinalIgnoreCase))
            {
                return template;
            }
        }

        return null;
    }

    private static EditorParameters.ParamsWrapper ReadEditorParametersWithRefresh()
    {
        return EditorParametersRefresh.ReadEditorParametersWithRefresh(
            () => NativeMethods.NotifyFancyZones(NativeMethods.WM_PRIV_SAVE_EDITOR_PARAMETERS));
    }

    private static List<int> GetMonitorsToUpdate(EditorParameters.ParamsWrapper editorParams, int? monitor, bool all)
    {
        var result = new List<int>();

        if (all)
        {
            for (int i = 0; i < editorParams.Monitors.Count; i++)
            {
                result.Add(i);
            }

            return result;
        }

        if (monitor.HasValue)
        {
            int monitorIndex = monitor.Value - 1; // Convert to 0-based.
            if (monitorIndex < 0 || monitorIndex >= editorParams.Monitors.Count)
            {
                throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, Properties.Resources.set_layout_error_monitor_not_found, monitor.Value, editorParams.Monitors.Count));
            }

            result.Add(monitorIndex);
            return result;
        }

        // Default: first monitor.
        result.Add(0);
        return result;
    }

    private static List<AppliedLayouts.AppliedLayoutWrapper> BuildNewLayouts(
        EditorParameters.ParamsWrapper editorParams,
        List<int> monitorsToUpdate,
        CustomLayouts.CustomLayoutWrapper? targetCustomLayout,
        LayoutTemplates.TemplateLayoutWrapper? targetTemplate)
    {
        var newLayouts = new List<AppliedLayouts.AppliedLayoutWrapper>();

        foreach (int monitorIndex in monitorsToUpdate)
        {
            var currentMonitor = editorParams.Monitors[monitorIndex];

            var (layoutUuid, layoutType, showSpacing, spacing, zoneCount, sensitivityRadius) =
                GetLayoutSettings(targetCustomLayout, targetTemplate);

            var deviceId = new AppliedLayouts.AppliedLayoutWrapper.DeviceIdWrapper
            {
                Monitor = currentMonitor.Monitor,
                MonitorInstance = currentMonitor.MonitorInstanceId,
                MonitorNumber = currentMonitor.MonitorNumber,
                SerialNumber = currentMonitor.MonitorSerialNumber,
                VirtualDesktop = currentMonitor.VirtualDesktop,
            };

            newLayouts.Add(new AppliedLayouts.AppliedLayoutWrapper
            {
                Device = deviceId,
                AppliedLayout = new AppliedLayouts.AppliedLayoutWrapper.LayoutWrapper
                {
                    Uuid = layoutUuid,
                    Type = layoutType,
                    ShowSpacing = showSpacing,
                    Spacing = spacing,
                    ZoneCount = zoneCount,
                    SensitivityRadius = sensitivityRadius,
                },
            });
        }

        if (newLayouts.Count == 0)
        {
            throw new InvalidOperationException(Properties.Resources.set_layout_error_no_monitors);
        }

        return newLayouts;
    }

    private static (string LayoutUuid, string LayoutType, bool ShowSpacing, int Spacing, int ZoneCount, int SensitivityRadius) GetLayoutSettings(
        CustomLayouts.CustomLayoutWrapper? targetCustomLayout,
        LayoutTemplates.TemplateLayoutWrapper? targetTemplate)
    {
        if (targetCustomLayout.HasValue)
        {
            var customLayoutsSerializer = new CustomLayouts();
            string type = targetCustomLayout.Value.Type?.ToLowerInvariant() ?? string.Empty;

            bool showSpacing = false;
            int spacing = 0;
            int zoneCount = 0;
            int sensitivityRadius = 20;

            if (type == "canvas")
            {
                var info = customLayoutsSerializer.CanvasFromJsonElement(targetCustomLayout.Value.Info.GetRawText());
                zoneCount = info.Zones?.Count ?? 0;
                sensitivityRadius = info.SensitivityRadius;
            }
            else if (type == "grid")
            {
                var info = customLayoutsSerializer.GridFromJsonElement(targetCustomLayout.Value.Info.GetRawText());
                showSpacing = info.ShowSpacing;
                spacing = info.Spacing;
                sensitivityRadius = info.SensitivityRadius;

                if (info.CellChildMap != null)
                {
                    var uniqueZoneIds = new HashSet<int>();

                    for (int r = 0; r < info.CellChildMap.Length; r++)
                    {
                        int[] row = info.CellChildMap[r];
                        if (row == null)
                        {
                            continue;
                        }

                        for (int c = 0; c < row.Length; c++)
                        {
                            uniqueZoneIds.Add(row[c]);
                        }
                    }

                    zoneCount = uniqueZoneIds.Count;
                }
            }
            else
            {
                throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, Properties.Resources.set_layout_error_unsupported_type, targetCustomLayout.Value.Type));
            }

            return (
                targetCustomLayout.Value.Uuid,
                Constants.CustomLayoutJsonTag,
                ShowSpacing: showSpacing,
                Spacing: spacing,
                ZoneCount: zoneCount,
                SensitivityRadius: sensitivityRadius);
        }

        if (targetTemplate.HasValue)
        {
            return (
                DefaultLayoutUuid,
                targetTemplate.Value.Type,
                targetTemplate.Value.ShowSpacing,
                targetTemplate.Value.Spacing,
                targetTemplate.Value.ZoneCount,
                targetTemplate.Value.SensitivityRadius);
        }

        throw new InvalidOperationException(Properties.Resources.set_layout_error_no_layout);
    }

    internal static AppliedLayouts.AppliedLayoutsListWrapper MergeWithHistoricalLayouts(
        AppliedLayouts.AppliedLayoutsListWrapper existingLayouts,
        List<AppliedLayouts.AppliedLayoutWrapper> newLayouts,
        List<EditorParameters.NativeMonitorDataWrapper> connectedMonitors)
    {
        var mergedLayoutsList = new List<AppliedLayouts.AppliedLayoutWrapper>();
        mergedLayoutsList.AddRange(newLayouts);
        var replacedLayoutIndices = new HashSet<int>();

        if (existingLayouts.AppliedLayouts != null)
        {
            foreach (var newLayout in newLayouts)
            {
                var legacyMatchIndices = new List<int>();
                for (int i = 0; i < existingLayouts.AppliedLayouts.Count; i++)
                {
                    var existingLayout = existingLayouts.AppliedLayouts[i];
                    if (!AppliedLayoutsHelper.HasSameBaseIdentity(
                        existingLayout.Device,
                        newLayout.Device.Monitor,
                        newLayout.Device.SerialNumber,
                        newLayout.Device.VirtualDesktop))
                    {
                        continue;
                    }

                    var matchStrength = AppliedLayoutsHelper.GetDeviceMatchStrength(
                        existingLayout.Device,
                        newLayout.Device.MonitorInstance,
                        newLayout.Device.MonitorNumber);
                    if (matchStrength == AppliedLayoutsHelper.DeviceMatchStrength.NoMatch)
                    {
                        continue;
                    }

                    if (matchStrength == AppliedLayoutsHelper.DeviceMatchStrength.Legacy)
                    {
                        legacyMatchIndices.Add(i);
                    }
                    else
                    {
                        if (matchStrength == AppliedLayoutsHelper.DeviceMatchStrength.MonitorNumber &&
                            !string.IsNullOrEmpty(existingLayout.Device.MonitorInstance))
                        {
                            foreach (var monitor in connectedMonitors)
                            {
                                if (existingLayout.Device.MonitorInstance != monitor.MonitorInstanceId ||
                                    !AppliedLayoutsHelper.HasSameBaseIdentity(
                                        existingLayout.Device,
                                        monitor.Monitor,
                                        monitor.MonitorSerialNumber,
                                        monitor.VirtualDesktop))
                                {
                                    continue;
                                }

                                bool isUpdated = newLayouts.Exists(updatedLayout =>
                                    updatedLayout.Device.MonitorInstance == monitor.MonitorInstanceId &&
                                    AppliedLayoutsHelper.HasSameBaseIdentity(
                                        updatedLayout.Device,
                                        monitor.Monitor,
                                        monitor.MonitorSerialNumber,
                                        monitor.VirtualDesktop));
                                if (!isUpdated)
                                {
                                    throw new InvalidOperationException(Properties.Resources.set_layout_error_ambiguous_monitor_identity);
                                }
                            }
                        }

                        replacedLayoutIndices.Add(i);
                    }
                }

                foreach (int index in legacyMatchIndices)
                {
                    var legacyDevice = existingLayouts.AppliedLayouts[index].Device;
                    int connectedPeerCount = 0;
                    foreach (var monitor in connectedMonitors)
                    {
                        if (AppliedLayoutsHelper.HasSameBaseIdentity(
                            legacyDevice,
                            monitor.Monitor,
                            monitor.MonitorSerialNumber,
                            monitor.VirtualDesktop))
                        {
                            connectedPeerCount++;
                        }
                    }

                    int updatedPeerCount = 0;
                    foreach (var updatedLayout in newLayouts)
                    {
                        if (AppliedLayoutsHelper.HasSameBaseIdentity(
                            legacyDevice,
                            updatedLayout.Device.Monitor,
                            updatedLayout.Device.SerialNumber,
                            updatedLayout.Device.VirtualDesktop))
                        {
                            updatedPeerCount++;
                        }
                    }

                    if (connectedPeerCount > 1 && updatedPeerCount < connectedPeerCount)
                    {
                        throw new InvalidOperationException(Properties.Resources.set_layout_error_ambiguous_monitor_identity);
                    }

                    replacedLayoutIndices.Add(index);
                }
            }

            for (int i = 0; i < existingLayouts.AppliedLayouts.Count; i++)
            {
                if (!replacedLayoutIndices.Contains(i))
                {
                    mergedLayoutsList.Add(existingLayouts.AppliedLayouts[i]);
                }
            }
        }

        return new AppliedLayouts.AppliedLayoutsListWrapper
        {
            AppliedLayouts = mergedLayoutsList,
        };
    }
}
