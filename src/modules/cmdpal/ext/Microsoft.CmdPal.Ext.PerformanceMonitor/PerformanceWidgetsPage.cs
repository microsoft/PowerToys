// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using CoreWidgetProvider.Helpers;
using CoreWidgetProvider.Widgets.Enums;
using Microsoft.CmdPal.Common;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.ApplicationModel;

namespace Microsoft.CmdPal.Ext.PerformanceMonitor;

#pragma warning disable SA1402 // File may only contain a single type

/// <summary>
/// Identifies a single performance metric, used to scope a
/// <see cref="PerformanceWidgetsPage"/> to just that metric (for per-metric
/// dock bands).
/// </summary>
internal enum PerformanceMetricKind
{
    Cpu,
    Memory,
    Network,
    NetworkSpeed,
    Disk,
    Gpu,
    Battery,
    Overview,
}

/// <summary>
///  Page for displaying performance monitor widgets. Can be used as both a list
/// in the main window, or as a band in the dock.
/// The first visible view starts sampling. A metric stops a minute after its last view closes.
///
/// When <code>singleMetric</code> is supplied, the page only initializes
/// and surfaces a single metric — used to back per-metric dock bands. When
/// null, the main list page surfaces all metrics, while the default dock band
/// surfaces only CPU and memory. Other metrics have their own dock bands.
/// </summary>
internal sealed partial class PerformanceWidgetsPage : ListPage, IPresentationLifecycle, IDisposable
{
    private const string BaseId = "com.microsoft.cmdpal.performanceWidget";
    private readonly PresentationTracker _presentations;

    public override string Id => _id;

    public override string Title => Resources.GetResource("Performance_Monitor_Title");

    public override IconInfo Icon => _singleMetric switch
    {
        PerformanceMetricKind.Cpu => Icons.CpuIcon,
        PerformanceMetricKind.Memory => Icons.MemoryIcon,
        PerformanceMetricKind.Network => Icons.NetworkIcon,
        PerformanceMetricKind.NetworkSpeed => Icons.NetworkIcon,
        PerformanceMetricKind.Disk => Icons.HardDriveIcon,
        PerformanceMetricKind.Gpu => Icons.GpuIcon,
        PerformanceMetricKind.Battery => _batteryPage?.CurrentIcon ?? Icons.BatteryIcon,
        _ => Icons.PerformanceMonitorIcon,
    };

    private readonly string _id;
    private readonly bool _isBandPage;
    private readonly PerformanceMetricKind? _singleMetric;

    private readonly SystemCPUUsageWidgetPage? _cpuPage;
    private readonly ListItem? _cpuItem;

    private readonly SystemMemoryUsageWidgetPage? _memoryPage;
    private readonly ListItem? _memoryItem;

    private readonly SystemDiskUsageWidgetPage? _diskPage;
    private readonly ListItem? _diskItem;

    private readonly SystemNetworkUsageWidgetPage? _networkPage;
    private readonly ListItem? _networkItem;

    private readonly SystemGPUUsageWidgetPage? _gpuPage;
    private readonly ListItem? _gpuItem;

    private readonly SystemBatteryUsageWidgetPage? _batteryPage;
    private readonly ListItem? _batteryItem;

    // The main list starts with an overview of every metric.
    private readonly SystemOverviewWidgetPage? _overviewPage;
    private readonly ListItem? _overviewItem;

    // For the network band, show one item for upload and one for download.
    private ListItem? _networkUpItem;
    private ListItem? _networkDownItem;

    // For bands, we want two bands, one for read and one for write
    private ListItem? _diskReadItem;
    private ListItem? _diskWriteItem;
    private string _diskReadSpeed = string.Empty;
    private string _diskWriteSpeed = string.Empty;

    public PerformanceWidgetsPage(SettingsManager settingsManager, bool isBandPage = false, PerformanceMetricKind? singleMetric = null)
    {
        _presentations = new(StartSampling, StopSampling);
        _isBandPage = isBandPage;
        _singleMetric = singleMetric;
        _id = GetBandId(singleMetric);

        if (IncludesMetric(PerformanceMetricKind.Cpu))
        {
            _cpuPage = new SystemCPUUsageWidgetPage();
            _cpuItem = new ListItem(_cpuPage)
            {
                Title = _cpuPage.GetItemTitle(isBandPage),
                MoreCommands = _cpuPage.Commands,
            };

            _cpuPage.Updated += (s, e) =>
            {
                _cpuItem.Title = _cpuPage.GetItemTitle(isBandPage);
            };
        }

        if (IncludesMetric(PerformanceMetricKind.Memory))
        {
            _memoryPage = new SystemMemoryUsageWidgetPage();
            _memoryItem = new ListItem(_memoryPage)
            {
                Title = _memoryPage.GetItemTitle(isBandPage),
                MoreCommands = _memoryPage.Commands,
            };

            _memoryPage.Updated += (s, e) =>
            {
                _memoryItem.Title = _memoryPage.GetItemTitle(isBandPage);
            };
        }

        if (IncludesMetric(PerformanceMetricKind.Network))
        {
            _networkPage = new SystemNetworkUsageWidgetPage(settingsManager);
            _networkItem = new ListItem(_networkPage)
            {
                Title = _networkPage.GetItemTitle(isBandPage),
                MoreCommands = _networkPage.Commands,
            };

            _networkPage.Updated += (s, e) =>
            {
                _networkItem.Title = _networkPage.GetItemTitle(isBandPage);
                _networkUpItem?.Title = _networkPage.GetUpSpeed();
                _networkDownItem?.Title = _networkPage.GetDownSpeed();
            };
        }

        if (IncludesMetric(PerformanceMetricKind.Disk))
        {
            _diskPage = new SystemDiskUsageWidgetPage(settingsManager);
            _diskItem = new ListItem(_diskPage)
            {
                Title = _diskPage.GetItemTitle(isBandPage),
                MoreCommands = _diskPage.Commands,
            };

            _diskPage.Updated += (s, e) =>
            {
                _diskItem.Title = _diskPage.GetItemTitle(isBandPage);
                _diskReadSpeed = _diskPage.GetReadSpeed();
                _diskWriteSpeed = _diskPage.GetWriteSpeed();
                _diskReadItem?.Title = $"{_diskReadSpeed}";
                _diskWriteItem?.Title = $"{_diskWriteSpeed}";
            };
        }

        if (IncludesMetric(PerformanceMetricKind.Gpu))
        {
            _gpuPage = new SystemGPUUsageWidgetPage();
            _gpuItem = new ListItem(_gpuPage)
            {
                Title = _gpuPage.GetItemTitle(isBandPage),
                MoreCommands = _gpuPage.Commands,
            };

            _gpuPage.Updated += (s, e) =>
            {
                _gpuItem.Title = _gpuPage.GetItemTitle(isBandPage);
                if (_isBandPage)
                {
                    _gpuPage.ConfigureBandItem(_gpuItem);
                }
            };
        }

        if (IncludesMetric(PerformanceMetricKind.Battery))
        {
            var batteryStats = new BatteryStats();
            batteryStats.GetData();
            if (batteryStats.HasBattery)
            {
                _batteryPage = new SystemBatteryUsageWidgetPage();
                _batteryItem = new ListItem(_batteryPage)
                {
                    Title = _batteryPage.GetItemTitle(isBandPage),
                    Icon = _batteryPage.CurrentIcon,
                };

                _batteryPage.Updated += (s, e) =>
                {
                    _batteryItem.Title = _batteryPage.GetItemTitle(isBandPage);
                    _batteryItem.Icon = _batteryPage.CurrentIcon;
                };
            }
        }

        if ((!_isBandPage && _singleMetric is null) || _singleMetric == PerformanceMetricKind.Overview)
        {
            _overviewPage = new SystemOverviewWidgetPage(_cpuPage!, _memoryPage!, _gpuPage!, _diskPage!, _networkPage!, _batteryPage);
            _overviewItem = new ListItem(_overviewPage)
            {
                Title = _overviewPage.Title,
                Subtitle = _isBandPage ? string.Empty : Resources.GetResource("Overview_Subtitle"),
                Icon = Icons.PerformanceMonitorIcon,
                MoreCommands = _overviewPage.Commands,
            };
        }

        if (_isBandPage)
        {
            // add subtitles to them all
            if (_cpuItem is not null)
            {
                _cpuItem.Subtitle = Resources.GetResource("CPU_Usage_Subtitle");
                PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
                    _cpuItem,
                    PerformanceMonitorDockItemPresentation.PercentageTitleWidth);
            }

            if (_memoryItem is not null)
            {
                _memoryItem.Subtitle = Resources.GetResource("Memory_Usage_Subtitle");
                PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
                    _memoryItem,
                    PerformanceMonitorDockItemPresentation.PercentageTitleWidth);
            }

            if (_networkItem is not null)
            {
                _networkItem.Subtitle = Resources.GetResource("Network_Usage_Subtitle");
                PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
                    _networkItem,
                    PerformanceMonitorDockItemPresentation.PercentageTitleWidth);
            }

            if (_diskItem is not null)
            {
                _diskItem.Subtitle = Resources.GetResource("Disk_Active_Time_Subtitle");
                _diskItem.Icon = Icons.HardDriveIcon;
                PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
                    _diskItem,
                    PerformanceMonitorDockItemPresentation.PercentageTitleWidth);
            }

            if (_gpuItem is not null)
            {
                _gpuPage!.ConfigureBandItem(_gpuItem);
            }

            if (_batteryItem is not null)
            {
                _batteryItem.Subtitle = Resources.GetResource("Battery_Usage_Subtitle");
                PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
                    _batteryItem,
                    PerformanceMonitorDockItemPresentation.PercentageTitleWidth);
            }
        }
    }

    public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        _presentations.Start(presentationId);
    }

    public void OnPresentationEnded(Guid presentationId)
    {
        _presentations.End(presentationId);
    }

    private void StartSampling()
    {
        // The overview band is a button: its metrics start when the overview opens.
        if (_singleMetric == PerformanceMetricKind.Overview)
        {
            return;
        }

        _cpuPage?.PushActivate();
        _memoryPage?.PushActivate();
        _networkPage?.PushActivate();
        _diskPage?.PushActivate();
        _gpuPage?.PushActivate();
        _batteryPage?.PushActivate();
    }

    private void StopSampling()
    {
        if (_singleMetric == PerformanceMetricKind.Overview)
        {
            return;
        }

        _cpuPage?.PopActivate();
        _memoryPage?.PopActivate();
        _networkPage?.PopActivate();
        _diskPage?.PopActivate();
        _gpuPage?.PopActivate();
        _batteryPage?.PopActivate();
    }

    public override IListItem[] GetItems()
    {
        // Per-metric pages return only the items for that metric.
        if (_singleMetric is PerformanceMetricKind metric)
        {
            if (_isBandPage)
            {
                if (metric == PerformanceMetricKind.NetworkSpeed)
                {
                    return CreateNetworkBandItems();
                }

                if (metric == PerformanceMetricKind.Disk)
                {
                    return CreateDiskBandItems();
                }
            }

            return metric switch
            {
                PerformanceMetricKind.Cpu => new IListItem[] { _cpuItem! },
                PerformanceMetricKind.Memory => new IListItem[] { _memoryItem! },
                PerformanceMetricKind.Network => new IListItem[] { _networkItem! },
                PerformanceMetricKind.NetworkSpeed => new IListItem[] { _networkItem! },
                PerformanceMetricKind.Disk => new IListItem[] { _diskItem! },
                PerformanceMetricKind.Gpu => new IListItem[] { _gpuItem! },
                PerformanceMetricKind.Battery => new IListItem[] { _batteryItem! },
                PerformanceMetricKind.Overview => new IListItem[] { _overviewItem! },
                _ => Array.Empty<IListItem>(),
            };
        }

        if (!_isBandPage)
        {
            List<IListItem> items = [_overviewItem!, _cpuItem!, _memoryItem!, _networkItem!, _diskItem!, _gpuItem!];
            if (_batteryItem is not null)
            {
                items.Add(_batteryItem);
            }

            return [.. items];
        }

        return [_cpuItem!, _memoryItem!];
    }

    private IListItem[] CreateNetworkBandItems()
    {
        _networkUpItem ??= PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
            new ListItem(_networkPage!)
            {
                Subtitle = Resources.GetResource("Network_Send_Subtitle"),
                Icon = Icons.NetworkUpIcon,
                MoreCommands = _networkPage!.Commands,
            },
            PerformanceMonitorDockItemPresentation.TransferRateLabelWidth);
        _networkUpItem.Title = _networkPage!.GetUpSpeed();

        _networkDownItem ??= PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
            new ListItem(_networkPage!)
            {
                Subtitle = Resources.GetResource("Network_Receive_Subtitle"),
                Icon = Icons.NetworkDownIcon,
                MoreCommands = _networkPage!.Commands,
            },
            PerformanceMonitorDockItemPresentation.TransferRateLabelWidth);
        _networkDownItem.Title = _networkPage!.GetDownSpeed();

        return [_networkUpItem, _networkDownItem];
    }

    private IListItem[] CreateDiskBandItems()
    {
        _diskReadItem ??= PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
            new ListItem(_diskPage!)
            {
                Subtitle = Resources.GetResource("Disk_Read_Subtitle"),
                Icon = Icons.FileReadIcon,
                MoreCommands = _diskPage!.Commands,
            },
            PerformanceMonitorDockItemPresentation.TransferRateLabelWidth);
        _diskReadItem.Title = _diskReadSpeed;

        _diskWriteItem ??= PerformanceMonitorDockItemPresentation.ConfigureValueLabel(
            new ListItem(_diskPage!)
            {
                Subtitle = Resources.GetResource("Disk_Write_Subtitle"),
                Icon = Icons.FileWriteIcon,
                MoreCommands = _diskPage!.Commands,
            },
            PerformanceMonitorDockItemPresentation.TransferRateLabelWidth);
        _diskWriteItem.Title = _diskWriteSpeed;

        return [_diskReadItem, _diskWriteItem, _diskItem!];
    }

    public void Dispose()
    {
        _overviewPage?.Dispose();
        _cpuPage?.Dispose();
        _memoryPage?.Dispose();
        _networkPage?.Dispose();
        _diskPage?.Dispose();
        _gpuPage?.Dispose();
        _batteryPage?.Dispose();
    }

    internal static string GetBandId(PerformanceMetricKind? metric)
    {
        return metric is null ? BaseId : $"{BaseId}.{GetMetricSuffix(metric.Value)}";
    }

    private bool IncludesMetric(PerformanceMetricKind metric)
    {
        if (_singleMetric is PerformanceMetricKind singleMetric)
        {
            // The overview shows every metric.
            return singleMetric == metric
                || singleMetric == PerformanceMetricKind.Overview
                || (singleMetric == PerformanceMetricKind.NetworkSpeed && metric == PerformanceMetricKind.Network);
        }

        return !_isBandPage || metric is PerformanceMetricKind.Cpu or PerformanceMetricKind.Memory;
    }

    private static string GetMetricSuffix(PerformanceMetricKind metric)
    {
        return metric switch
        {
            PerformanceMetricKind.Cpu => "cpu",
            PerformanceMetricKind.Memory => "memory",
            PerformanceMetricKind.Network => "network",
            PerformanceMetricKind.NetworkSpeed => "networkSpeed",
            PerformanceMetricKind.Disk => "disk",
            PerformanceMetricKind.Gpu => "gpu",
            PerformanceMetricKind.Battery => "battery",
            PerformanceMetricKind.Overview => "overview",
            _ => "unknown",
        };
    }
}

/// <summary>
/// Base class for all the performance monitor widget pages.
/// This handles common stuff like loading their widget JSON
/// and updating it when needed.
/// </summary>
internal abstract partial class WidgetPage : ContentPage, IPresentationLifecycle
{
    private readonly PresentationTracker _presentations;
    private readonly Lock _activationLock = new();
    private int _loadCount;
    private int _updating;

    // Each visible device gets its own lock so old chart updates cannot delay or overwrite it.
    private volatile Lock? _visibleChart;
    private bool _disposed;

    // null means that the last transition failed and the applied state is unknown.
    private bool? _isActive = false;

    internal event EventHandler? Updated;

    protected Dictionary<string, JsonNode> ContentData { get; } = new();

    protected WidgetPageState Page { get; set; } = WidgetPageState.Unknown;

    protected Dictionary<WidgetPageState, string> Template { get; set; } = new();

    protected JsonObject ContentDataJson
    {
        get
        {
            var json = new JsonObject();
            lock (ContentData)
            {
                foreach (var kvp in ContentData)
                {
                    if (kvp.Value is not null)
                    {
                        json[kvp.Key] = kvp.Value.DeepClone();
                    }
                }
            }

            return json;
        }
    }

    private readonly ChartFormContent _formContent = new();

    protected WidgetPage()
    {
        _presentations = new(() => SetViewActive(true), () => SetViewActive(false));
    }

    void IPresentationLifecycle.OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        _presentations.Start(presentationId);
    }

    void IPresentationLifecycle.OnPresentationEnded(Guid presentationId)
    {
        _presentations.End(presentationId);
    }

    public void UpdateWidget()
    {
        // Keep the label and overview current even while a chart subscriber is busy.
        if (Interlocked.Exchange(ref _updating, 1) != 0)
        {
            return;
        }

        try
        {
            RefreshSample();
        }
        finally
        {
            Volatile.Write(ref _updating, 0);
        }

        PublishVisibleChart();
    }

    protected void SelectDevice(Action select)
    {
        // A selection must refresh the sample even if a timer is updating the label.
        RefreshSample(select);
        lock (_activationLock)
        {
            if (_visibleChart is null)
            {
                return;
            }

            _visibleChart = new Lock();
        }

        PublishVisibleChart();
    }

    private void RefreshSample(Action? select = null)
    {
        lock (ContentData)
        {
            select?.Invoke();
            LoadContentData();
        }

        Updated?.Invoke(this, EventArgs.Empty);
    }

    private void PublishVisibleChart(bool activating = false)
    {
        var chart = _visibleChart;
        if (chart is null || !chart.TryEnter())
        {
            return;
        }

        try
        {
            var json = GetDataSnapshot().ToJsonString();
            lock (_activationLock)
            {
                if (chart != _visibleChart || !_formContent.TrySetData(json))
                {
                    return;
                }
            }

            // A subscriber can render synchronously. Keep it outside both lifecycle locks.
            _formContent.NotifyDataChanged(activating);
        }
        finally
        {
            chart.Exit();
        }
    }

    protected abstract void LoadContentData();

    protected abstract string GetTemplatePath(WidgetPageState page);

    protected string GetTemplateForPage(WidgetPageState page)
    {
        if (Template.TryGetValue(page, out var value))
        {
            CoreLogger.LogDebug($"Using cached template for {page}");
            return value;
        }

        try
        {
            var path = Path.Combine(Package.Current.EffectivePath, GetTemplatePath(page));
            var template = File.ReadAllText(path, Encoding.Default) ?? throw new FileNotFoundException(path);

            template = Resources.ReplaceIdentifersFast(template);
            CoreLogger.LogDebug($"Caching template for {page}");
            Template[page] = template;
            return template;
        }
        catch (Exception e)
        {
            CoreLogger.LogError("Error getting template.", e);
            return string.Empty;
        }
    }

    public override IContent[] GetContent()
    {
        _formContent.TemplateJson = GetTemplateForPage(WidgetPageState.Content);
        _formContent.DataJson = GetDataSnapshot().ToJsonString();

        return [_formContent];
    }

    // The list and overview can still need samples while this chart is hidden.
    private void SetViewActive(bool active)
    {
        (Exception Exception, bool Activating)? failure;
        lock (_activationLock)
        {
            if (_disposed)
            {
                return;
            }

            SetDetailVisibility(active);
            failure = ReconcileActivation();
        }

        LogTransitionFailure(failure);
        if (active)
        {
            PublishVisibleChart(activating: true);
        }
    }

    private void SetDetailVisibility(bool active)
    {
        if ((_visibleChart is not null) != active)
        {
            RequestDetails(active);
            _visibleChart = active ? new Lock() : null;
        }
    }

    protected virtual void RequestDetails(bool active)
    {
    }

    protected void StopActivations()
    {
        (Exception Exception, bool Activating)? failure;
        lock (_activationLock)
        {
            if (_disposed)
            {
                return;
            }

            SetDetailVisibility(false);
            _disposed = true;
            _loadCount = 0;
            failure = ReconcileActivation();
        }

        LogTransitionFailure(failure);
    }

    internal void PushActivate()
    {
        (Exception Exception, bool Activating)? failure;
        lock (_activationLock)
        {
            if (_disposed)
            {
                return;
            }

            _loadCount++;
            failure = ReconcileActivation();
        }

        LogTransitionFailure(failure);
    }

    internal void PopActivate()
    {
        (Exception Exception, bool Activating)? failure;
        lock (_activationLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_loadCount > 0)
            {
                _loadCount--;
            }

            failure = ReconcileActivation();
        }

        LogTransitionFailure(failure);
    }

    protected virtual void OnActivated()
    {
    }

    protected virtual void OnDeactivated()
    {
    }

    private (Exception Exception, bool Activating)? ReconcileActivation()
    {
        var shouldBeActive = _visibleChart is not null || _loadCount > 0;
        if (_isActive == shouldBeActive)
        {
            return null;
        }

        try
        {
            if (shouldBeActive)
            {
                OnActivated();
            }
            else
            {
                OnDeactivated();
            }

            _isActive = shouldBeActive;
            return null;
        }
        catch (Exception ex)
        {
            // The hook may have failed after doing some work. Keep the state
            // unknown so the next activation change reasserts the desired state.
            _isActive = null;
            return (ex, shouldBeActive);
        }
    }

    private void LogTransitionFailure((Exception Exception, bool Activating)? failure)
    {
        if (failure is not { } transitionFailure)
        {
            return;
        }

        var state = transitionFailure.Activating ? "active" : "inactive";
        CoreLogger.LogError(
            $"Failed to transition performance widget {GetType().Name} to the {state} state. A later activation change will retry the transition.",
            transitionFailure.Exception);
    }

    internal static string FloatToPercentString(float value)
    {
        return ((int)(value * 100)).ToString(CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>Gets a copy of the page's current template data, for the overview card.</summary>
    internal JsonObject GetDataSnapshot()
    {
        lock (ContentData)
        {
            var data = ContentDataJson;
            if (data.Count == 0 || data.ContainsKey("errorMessage"))
            {
                return data;
            }

            try
            {
                LoadChartData(data);
                return data;
            }
            catch (Exception ex)
            {
                return new JsonObject { ["errorMessage"] = ex.Message };
            }
        }
    }

    // Only a detail card or an overview needs chart payloads.
    protected virtual void LoadChartData(JsonObject data)
    {
    }

    /// <summary>Formats memory use against its size in binary units, as Task Manager does, such as <c>1.2 / 8.0 GB</c>.</summary>
    internal static string FormatUsedOfTotal(ulong used, ulong total)
    {
        const double BytesPerGigabyte = 1024.0 * 1024 * 1024;
        const double BytesPerMegabyte = 1024.0 * 1024;
        return total >= BytesPerGigabyte
            ? string.Format(CultureInfo.CurrentCulture, "{0:0.0} / {1:0.0} GB", used / BytesPerGigabyte, total / BytesPerGigabyte)
            : string.Format(CultureInfo.CurrentCulture, "{0:0} / {1:0} MB", used / BytesPerMegabyte, total / BytesPerMegabyte);
    }

    internal static double GetPercent(ulong used, ulong total) =>
        total > 0 ? Math.Round(Math.Min(used, total) * 100.0 / total, 1, MidpointRounding.AwayFromZero) : 0;

    private sealed partial class ChartFormContent : FormContent
    {
        private string _dataJson = string.Empty;
        private int _notifications;

        public override string DataJson
        {
            get => Volatile.Read(ref _dataJson);
            set
            {
                if (TrySetData(value))
                {
                    NotifyDataChanged();
                }
            }
        }

        // Commit the snapshot under the activation lock and raise the event after releasing it.
        internal bool TrySetData(string json)
        {
            return Interlocked.Exchange(ref _dataJson, json) != json;
        }

        internal void NotifyDataChanged(bool defer = false)
        {
            if (Interlocked.Increment(ref _notifications) != 1)
            {
                return;
            }

            if (defer)
            {
                _ = Task.Run(NotifySubscribers);
            }
            else
            {
                NotifySubscribers();
            }
        }

        private void NotifySubscribers()
        {
            // Subscribers read the latest value, so one notification covers all pending changes.
            do
            {
                Interlocked.Exchange(ref _notifications, 1);
                OnPropertyChanged(nameof(DataJson));
            }
            while (Interlocked.Decrement(ref _notifications) != 0);
        }
    }
}

internal sealed partial class SystemCPUUsageWidgetPage : WidgetPage, IDisposable
{
    public override string Title => Resources.GetResource("CPU_Usage_Title");

    public override string Id => "com.microsoft.cmdpal.cpu_widget";

    public override IconInfo Icon => Icons.CpuIcon;

    private readonly DataManager _dataManager;

    public SystemCPUUsageWidgetPage()
    {
        _dataManager = new(DataType.CPU, () => UpdateWidget());
        Commands = [
            new CommandContextItem(OpenTaskManagerCommand.Instance),
        ];
    }

    protected override void LoadContentData()
    {
        // CoreLogger.LogDebug("Getting CPU stats");
        try
        {
            ContentData.Clear();

            var timer = Stopwatch.StartNew();

            var currentData = _dataManager.GetCPUStats();

            var dataDuration = timer.ElapsedMilliseconds;

            ContentData["cpuUsage"] = FloatToPercentString(currentData.CpuUsage);
            ContentData["cpuSpeed"] = SpeedToString(currentData.CpuSpeed);
            ContentData["cpuBaseSpeed"] = SpeedToString(currentData.CpuBaseSpeed);
            ContentData["cpuName"] = CPUStats.ProcessorName;
            ContentData["cpuProcesses"] = currentData.ProcessCount.ToString("N0", CultureInfo.CurrentCulture);
            ContentData["cpuThreads"] = currentData.ThreadCount.ToString("N0", CultureInfo.CurrentCulture);
            ContentData["cpuHandles"] = currentData.HandleCount.ToString("N0", CultureInfo.CurrentCulture);
            ContentData["cpuUptime"] = UptimeToString(CPUStats.Uptime);
            ContentData["cpuLogicalProcessors"] = CPUStats.LogicalProcessorCount.ToString(CultureInfo.CurrentCulture);

            var contentDuration = timer.ElapsedMilliseconds - dataDuration;

            // CoreLogger.LogDebug($"CPU stats retrieved in {dataDuration} ms, content prepared in {contentDuration} ms. (Total {timer.ElapsedMilliseconds} ms)");
            // DataState = WidgetDataState.Okay;
        }
        catch (Exception e)
        {
            // Log.Error(e, "Error retrieving stats.");
            ContentData.Clear();
            ContentData["errorMessage"] = e.Message;

            // ContentData = content.ToJsonString();
            // DataState = WidgetDataState.Failed;
            return;
        }
    }

    protected override void LoadChartData(JsonObject data)
    {
        var currentData = _dataManager.GetCPUStats();
        data["cpuSeries"] = PerformanceChartData.Create(new PerformanceChartData.Series(
            Resources.GetResource("CPUUsage_Widget_Template/Chart_Legend"),
            PerformanceChartData.CpuColor,
            PerformanceChartData.Snapshot(currentData.CpuChartValues)));
        data["cpuCores"] = CreateCoreBars(currentData.CoreUsage);
        data["cpuTopProcesses"] = CreateTopProcesses(currentData.TopProcesses);
    }

    protected override string GetTemplatePath(WidgetPageState page)
    {
        return page switch
        {
            WidgetPageState.Content => @"DevHome\Templates\SystemCPUUsageTemplate.json",
            WidgetPageState.Loading => @"DevHome\Templates\SystemCPUUsageTemplate.json",
            _ => throw new NotImplementedException(),
        };
    }

    public string GetItemTitle(bool isBandPage)
    {
        if (ContentData.TryGetValue("cpuUsage", out var usage))
        {
            return isBandPage ? usage.GetValue<string>() : string.Format(CultureInfo.CurrentCulture, Resources.GetResource("CPU_Usage_Label"), usage);
        }
        else
        {
            return isBandPage ? Resources.GetResource("CPU_Usage_Unknown") : Resources.GetResource("CPU_Usage_Unknown_Label");
        }
    }

    private string SpeedToString(float cpuSpeed)
    {
        return string.Format(CultureInfo.InvariantCulture, "{0:0.00} GHz", cpuSpeed / 1000);
    }

    /// <summary>Formats uptime the way Task Manager does: days:hours:minutes:seconds.</summary>
    internal static string UptimeToString(TimeSpan uptime)
    {
        return string.Format(
            CultureInfo.CurrentCulture,
            "{0}:{1:00}:{2:00}:{3:00}",
            (int)uptime.TotalDays,
            uptime.Hours,
            uptime.Minutes,
            uptime.Seconds);
    }

    /// <summary>One bar per logical processor, as in Task Manager's logical processor view.</summary>
    internal static JsonArray CreateCoreBars(float[] cores)
    {
        var bars = new JsonArray();
        for (var i = 0; i < cores.Length; i++)
        {
            bars.Add((JsonNode)new JsonObject
            {
                ["x"] = i.ToString(CultureInfo.InvariantCulture),
                ["y"] = Math.Round((double)cores[i], 1, MidpointRounding.AwayFromZero),
            });
        }

        return bars;
    }

    /// <summary>
    /// One row per busy process, busiest first: its name, its share of all processors' time in
    /// percent (0 to 100, the range of a <c>ProgressBar</c>), and that share as text.
    /// </summary>
    internal static JsonArray CreateTopProcesses(ProcessCpuSampler.ProcessUsage[] processes)
    {
        var rows = new JsonArray();
        foreach (var process in processes)
        {
            var percent = Math.Round((double)process.Percent, 1, MidpointRounding.AwayFromZero);
            rows.Add((JsonNode)new JsonObject
            {
                ["name"] = process.Name,
                ["percent"] = percent,
                ["text"] = string.Format(CultureInfo.CurrentCulture, "{0:0.#}%", percent),
            });
        }

        return rows;
    }

    // The card shows per-processor utilization and the busiest processes, which the dock and the
    // overview don't need, so they're read only while the card is open.
    protected override void RequestDetails(bool active)
    {
        _dataManager.GetCPUStats().RequestDetails(active);
    }

    protected override void OnActivated() => _dataManager.Start();

    protected override void OnDeactivated() => _dataManager.Stop();

    public void Dispose()
    {
        StopActivations();
        _dataManager.Dispose();
    }
}

internal sealed partial class SystemMemoryUsageWidgetPage : WidgetPage, IDisposable
{
    public override string Id => "com.microsoft.cmdpal.memory_widget";

    public override string Title => Resources.GetResource("Memory_Usage_Title");

    public override IconInfo Icon => Icons.MemoryIcon;

    private readonly DataManager _dataManager;

    public SystemMemoryUsageWidgetPage()
    {
        _dataManager = new(DataType.Memory, () => UpdateWidget());
        Commands = [
            new CommandContextItem(OpenTaskManagerCommand.Instance),
        ];
    }

    protected override void LoadContentData()
    {
        // CoreLogger.LogDebug("Getting Memory stats");
        try
        {
            ContentData.Clear();

            var timer = Stopwatch.StartNew();

            var currentData = _dataManager.GetMemoryStats();

            var dataDuration = timer.ElapsedMilliseconds;

            ContentData["allMem"] = MemUlongToString(currentData.AllMem);
            ContentData["usedMem"] = MemUlongToString(currentData.UsedMem);
            ContentData["availableMem"] = MemUlongToString(currentData.MemAvailable);
            ContentData["memUsage"] = FloatToPercentString(currentData.MemUsage);
            ContentData["memUsageOfTotal"] = string.Format(
                CultureInfo.CurrentCulture,
                Resources.GetResource("Memory_Widget_Template/UsageOfTotal"),
                FloatToPercentString(currentData.MemUsage),
                MemUlongToString(currentData.AllMem));
            ContentData["memUsedOfTotal"] = FormatUsedOfTotal(currentData.UsedMem, currentData.AllMem);

            // Memory hardware, as on Task Manager's memory page.
            if (MemoryHardware.Modules is MemoryModules modules)
            {
                if (modules.SpeedMegaTransfers > 0)
                {
                    ContentData["memSpeed"] = string.Format(CultureInfo.CurrentCulture, "{0} MT/s", modules.SpeedMegaTransfers);
                }

                ContentData["memSlots"] = string.Format(CultureInfo.CurrentCulture, Resources.GetResource("Memory_Widget_Template/Slots_Used_Value"), modules.SlotsUsed, modules.SlotCount);
                if (MemoryHardware.GetFormFactorName(modules.FormFactor) is string formFactor)
                {
                    ContentData["memFormFactor"] = formFactor;
                }
            }

            if (MemoryHardware.InstalledBytes > currentData.AllMem)
            {
                ContentData["memReserved"] = MemUlongToString(MemoryHardware.InstalledBytes - currentData.AllMem);
            }

            ContentData["committedMem"] = MemUlongToString(currentData.MemCommitted);
            ContentData["committedLimitMem"] = MemUlongToString(currentData.MemCommitLimit);
            ContentData["cachedMem"] = MemUlongToString(currentData.MemCached);
            ContentData["pagedPoolMem"] = MemUlongToString(currentData.MemPagedPool);
            ContentData["nonPagedPoolMem"] = MemUlongToString(currentData.MemNonPagedPool);

            var contentDuration = timer.ElapsedMilliseconds - dataDuration;

            // CoreLogger.LogDebug($"Memory stats retrieved in {dataDuration} ms, content prepared in {contentDuration} ms. (Total {timer.ElapsedMilliseconds} ms)");
        }
        catch (Exception e)
        {
            ContentData.Clear();
            ContentData["errorMessage"] = e.Message;
            return;
        }
    }

    /// <summary>Builds a stacked bar of in use, modified, standby, and free memory, as in Task Manager.</summary>
    private JsonArray CreateComposition(MemoryStats stats)
    {
        static JsonObject Part(string legend, ulong bytes, string color) => new()
        {
            ["legend"] = legend,
            ["value"] = Math.Round(bytes / 1048576.0),
            ["color"] = color,
        };

        string Legend(string key, ulong bytes) => string.Format(
            CultureInfo.CurrentCulture,
            Resources.GetResource(key),
            MemUlongToString(bytes));

        var parts = new JsonArray
        {
            (JsonNode)Part(Legend("Memory_Widget_Template/Composition_InUse", stats.MemInUse), stats.MemInUse, PerformanceChartData.MemoryColor),
            (JsonNode)Part(Legend("Memory_Widget_Template/Composition_Modified", stats.MemModified), stats.MemModified, "categoricalMarigold"),
            (JsonNode)Part(Legend("Memory_Widget_Template/Composition_Standby", stats.MemStandby), stats.MemStandby, "categoricalLightBlue"),
            (JsonNode)Part(Legend("Memory_Widget_Template/Composition_Free", stats.MemFree), stats.MemFree, "neutral"),
        };

        return new JsonArray { (JsonNode)new JsonObject { ["data"] = parts } };
    }

    protected override void LoadChartData(JsonObject data)
    {
        var currentData = _dataManager.GetMemoryStats();
        data["memSeries"] = PerformanceChartData.Create(new PerformanceChartData.Series(
            Resources.GetResource("Memory_Widget_Template/Chart_Y_Axis"),
            PerformanceChartData.MemoryColor,
            PerformanceChartData.Snapshot(currentData.MemChartValues)));
        data["memComposition"] = CreateComposition(currentData);
    }

    protected override string GetTemplatePath(WidgetPageState page)
    {
        return page switch
        {
            WidgetPageState.Content => @"DevHome\Templates\SystemMemoryTemplate.json",
            WidgetPageState.Loading => @"DevHome\Templates\SystemMemoryTemplate.json",
            _ => throw new NotImplementedException(),
        };
    }

    public string GetItemTitle(bool isBandPage)
    {
        if (ContentData.TryGetValue("memUsage", out var usage))
        {
            return isBandPage ? usage.GetValue<string>() : string.Format(CultureInfo.CurrentCulture, Resources.GetResource("Memory_Usage_Label"), usage);
        }
        else
        {
            return isBandPage ? Resources.GetResource("Memory_Usage_Unknown") : Resources.GetResource("Memory_Usage_Unknown_Label");
        }
    }

    private string MemUlongToString(ulong memBytes)
    {
        if (memBytes < 1024)
        {
            return memBytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        var memSize = memBytes / 1024.0;
        if (memSize < 1024)
        {
            return memSize.ToString("0.00", CultureInfo.InvariantCulture) + " kB";
        }

        memSize /= 1024;
        if (memSize < 1024)
        {
            return memSize.ToString("0.00", CultureInfo.InvariantCulture) + " MB";
        }

        memSize /= 1024;
        return memSize.ToString("0.00", CultureInfo.InvariantCulture) + " GB";
    }

    protected override void OnActivated() => _dataManager.Start();

    protected override void OnDeactivated() => _dataManager.Stop();

    public void Dispose()
    {
        StopActivations();
        _dataManager.Dispose();
    }
}

internal sealed partial class SystemDiskUsageWidgetPage : WidgetPage, IDisposable
{
    public override string Id => "com.microsoft.cmdpal.disk_widget";

    public override string Title => Resources.GetResource("Disk_Usage_Title");

    public override IconInfo Icon => Icons.HardDriveIcon;

    private readonly DataManager _dataManager;
    private readonly SettingsManager _settingsManager;
    private int _diskIndex;

    public SystemDiskUsageWidgetPage(SettingsManager settingsManager)
    {
        _settingsManager = settingsManager;
        _dataManager = new(DataType.Disk, () => UpdateWidget());
        Commands = [
            new CommandContextItem(new PrevDiskCommand(this) { Name = Resources.GetResource("Previous_Disk_Title") }),
            new CommandContextItem(new NextDiskCommand(this) { Name = Resources.GetResource("Next_Disk_Title") }),
            new CommandContextItem(OpenTaskManagerCommand.Instance),
        ];
    }

    protected override void LoadContentData()
    {
        // CoreLogger.LogDebug("Getting Disk stats");
        try
        {
            ContentData.Clear();

            var timer = Stopwatch.StartNew();

            var currentData = _dataManager.GetDiskStats();

            var dataDuration = timer.ElapsedMilliseconds;

            var diskName = currentData.GetDiskName(_diskIndex);
            var diskStats = currentData.GetDiskUsage(_diskIndex);

            ContentData["diskUsage"] = FloatToPercentString(diskStats.Usage);
            ContentData["diskRead"] = SpeedToString(diskStats.Read);
            ContentData["diskWrite"] = SpeedToString(diskStats.Written);
            ContentData["diskName"] = diskName;
            ContentData["diskDisplayName"] = DiskVolumes.GetDisplayName(diskName);
            ContentData["diskResponseTime"] = ResponseTimeToString(diskStats.ResponseTime);
            if (DiskVolumes.TryGetDiskNumber(diskName, out var diskNumber)
                && DiskVolumes.GetTypeText(DiskDevices.Get(diskNumber)) is string diskType)
            {
                ContentData["diskType"] = diskType;
            }

            ContentData["volumes"] = DiskVolumes.Create(diskName);

            var contentDuration = timer.ElapsedMilliseconds - dataDuration;

            // CoreLogger.LogDebug($"Disk stats retrieved in {dataDuration} ms, content prepared in {contentDuration} ms. (Total {timer.ElapsedMilliseconds} ms)");
        }
        catch (Exception e)
        {
            ContentData.Clear();
            ContentData["errorMessage"] = e.Message;
            return;
        }
    }

    protected override void LoadChartData(JsonObject data)
    {
        var currentData = _dataManager.GetDiskStats();
        var history = currentData.GetHistory(_diskIndex);
        var read = history.Read.Snapshot();
        var written = history.Write.Snapshot();
        var (divisor, unit) = PerformanceChartData.GetRateScale(_settingsManager.DiskSpeedUnit, PerformanceChartData.Max(read, written));
        data["diskChartAxis"] = string.Format(CultureInfo.CurrentCulture, Resources.GetResource("DiskUsage_Widget_Template/Chart_Y_Axis"), unit);
        data["diskSeries"] = PerformanceChartData.Create(
            new PerformanceChartData.Series(Resources.GetResource("DiskUsage_Widget_Template/Read"), PerformanceChartData.InColor, PerformanceChartData.Scale(read, divisor)),
            new PerformanceChartData.Series(Resources.GetResource("DiskUsage_Widget_Template/Write"), PerformanceChartData.OutColor, PerformanceChartData.Scale(written, divisor)));
        data["diskActiveSeries"] = PerformanceChartData.Create(new PerformanceChartData.Series(
            Resources.GetResource("DiskUsage_Widget_Template/Disk_Usage"),
            PerformanceChartData.DiskColor,
            history.ActiveTime.Snapshot()));
    }

    protected override string GetTemplatePath(WidgetPageState page)
    {
        return page switch
        {
            WidgetPageState.Content => @"DevHome\Templates\SystemDiskUsageTemplate.json",
            WidgetPageState.Loading => @"DevHome\Templates\SystemDiskUsageTemplate.json",
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>Formats an average response time given in seconds, such as <c>0.4 ms</c>.</summary>
    internal static string ResponseTimeToString(float seconds) =>
        string.Format(CultureInfo.CurrentCulture, "{0:0.#} ms", Math.Max(0, seconds) * 1000);

    public string GetItemTitle(bool isBandPage)
    {
        if (ContentData.TryGetValue("diskName", out var name) && ContentData.TryGetValue("diskUsage", out var usage))
        {
            return isBandPage ? usage.GetValue<string>() : GetListTitle(name.GetValue<string>(), usage.GetValue<string>());
        }
        else
        {
            return isBandPage ? Resources.GetResource("Disk_Usage_Unknown") : Resources.GetResource("Disk_Usage_Unknown_Label");
        }
    }

    /// <summary>Names the disk in the list as the card does, such as <c>Disk 0 (C:): 3%</c>.</summary>
    internal static string GetListTitle(string instanceName, string usage) =>
        string.Format(CultureInfo.CurrentCulture, Resources.GetResource("Disk_Usage_Display_Label"), DiskVolumes.GetDisplayName(instanceName), usage);

    // read/write speed is always used for bands
    public string GetReadSpeed()
    {
        if (ContentData.TryGetValue("diskRead", out var readSpeed))
        {
            return readSpeed.GetValue<string>();
        }
        else
        {
            return "???";
        }
    }

    public string GetWriteSpeed()
    {
        if (ContentData.TryGetValue("diskWrite", out var writeSpeed))
        {
            return writeSpeed.GetValue<string>();
        }
        else
        {
            return "???";
        }
    }

    private string SpeedToString(float bytesPerSec)
    {
        return _settingsManager.DiskSpeedUnit switch
        {
            SpeedUnit.BytesPerSecond => FormatIncomingData.AsBytesPerSecString(bytesPerSec),
            SpeedUnit.BinaryBytesPerSecond => FormatIncomingData.AsBinaryBytesPerSecString(bytesPerSec),
            _ => FormatIncomingData.AsBitsPerSecString(bytesPerSec),
        };
    }

    protected override void OnActivated() => _dataManager.Start();

    protected override void OnDeactivated() => _dataManager.Stop();

    private void HandlePrevDisk()
    {
        SelectDevice(() => _diskIndex = _dataManager.GetDiskStats().GetPrevDiskIndex(_diskIndex));
    }

    private void HandleNextDisk()
    {
        SelectDevice(() => _diskIndex = _dataManager.GetDiskStats().GetNextDiskIndex(_diskIndex));
    }

    public void Dispose()
    {
        StopActivations();
        _dataManager.Dispose();
    }

    private sealed partial class PrevDiskCommand : InvokableCommand
    {
        private readonly SystemDiskUsageWidgetPage _page;

        public PrevDiskCommand(SystemDiskUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.disk_widget.prev";

        public override IconInfo Icon => Icons.NavigateBackwardIcon;

        public override ICommandResult Invoke()
        {
            _page.HandlePrevDisk();
            return CommandResult.KeepOpen();
        }
    }

    private sealed partial class NextDiskCommand : InvokableCommand
    {
        private readonly SystemDiskUsageWidgetPage _page;

        public NextDiskCommand(SystemDiskUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.disk_widget.next";

        public override IconInfo Icon => Icons.NavigateForwardIcon;

        public override ICommandResult Invoke()
        {
            _page.HandleNextDisk();
            return CommandResult.KeepOpen();
        }
    }
}

internal sealed partial class SystemNetworkUsageWidgetPage : WidgetPage, IDisposable
{
    public override string Id => "com.microsoft.cmdpal.network_widget";

    public override string Title => Resources.GetResource("Network_Usage_Title");

    public override IconInfo Icon => Icons.NetworkIcon;

    // Connection details change rarely and are slow to read, so they're refreshed at most every
    // few seconds, and when the card switches adapters.
    private const long ConnectionDetailsLifetimeMilliseconds = 15_000;

    private readonly DataManager _dataManager;
    private readonly SettingsManager _settingsManager;
    private int _networkIndex;
    private bool _defaultNetworkInitialized;
    private NetworkConnectionDetails? _connectionDetails;
    private string? _connectionDetailsAdapterId;
    private long _connectionDetailsTime;

    public SystemNetworkUsageWidgetPage(SettingsManager settingsManager)
    {
        _settingsManager = settingsManager;
        _dataManager = new(DataType.Network, () => UpdateWidget());
        Commands = [
            new CommandContextItem(new PrevNetworkCommand(this) { Name = Resources.GetResource("Previous_Network_Title") }),
            new CommandContextItem(new NextNetworkCommand(this) { Name = Resources.GetResource("Next_Network_Title") }),
            new CommandContextItem(new SetDefaultNetworkCommand(this) { Name = Resources.GetResource("Set_Default_Network_Title") }),
            new CommandContextItem(OpenTaskManagerCommand.Instance),
        ];
    }

    protected override void LoadContentData()
    {
        // CoreLogger.LogDebug("Getting Network stats");
        try
        {
            ContentData.Clear();

            var timer = Stopwatch.StartNew();

            var currentData = _dataManager.GetNetworkStats();

            if (!_defaultNetworkInitialized)
            {
                var defaultNetworkIndex = currentData.GetNetworkIndex(_settingsManager.DefaultNetworkAdapterId);
                if (defaultNetworkIndex >= 0)
                {
                    _networkIndex = defaultNetworkIndex;
                    _defaultNetworkInitialized = true;
                }
            }

            var dataDuration = timer.ElapsedMilliseconds;

            var netName = currentData.GetNetworkName(_networkIndex);
            var networkStats = currentData.GetNetworkUsage(_networkIndex);

            ContentData["networkUsage"] = FloatToPercentString(networkStats.Usage);
            ContentData["netSent"] = SpeedToString(networkStats.Sent);
            ContentData["netReceived"] = SpeedToString(networkStats.Received);
            ContentData["networkName"] = netName;
            ContentData["netLinkSpeed"] = LinkSpeedToString(currentData.GetLinkSpeed(_networkIndex));

            var connection = GetConnectionDetails(currentData.GetNetworkId(_networkIndex));
            ContentData["netIcon"] = NetworkConnectionDetails.GetTypeIconName(connection?.Type);
            if (connection is not null)
            {
                if (NetworkConnectionDetails.GetTypeResourceKey(connection.Type) is string typeKey)
                {
                    ContentData["netConnectionType"] = Resources.GetResource(typeKey);
                }

                if (connection.IPv4.Length > 0)
                {
                    ContentData["netIPv4"] = connection.IPv4;
                }

                if (connection.IPv6.Length > 0)
                {
                    ContentData["netIPv6"] = connection.IPv6;
                }
            }

            var contentDuration = timer.ElapsedMilliseconds - dataDuration;

            // CoreLogger.LogDebug($"Network stats retrieved in {dataDuration} ms, content prepared in {contentDuration} ms. (Total {timer.ElapsedMilliseconds} ms)");
        }
        catch (Exception e)
        {
            ContentData.Clear();
            ContentData["errorMessage"] = e.Message;
            return;
        }
    }

    /// <summary>Formats a link speed given in bits per second, such as <c>1 Gbps</c>.</summary>
    internal static string LinkSpeedToString(double bitsPerSecond) => bitsPerSecond switch
    {
        >= 1e9 => string.Format(CultureInfo.CurrentCulture, "{0:0.#} Gbps", bitsPerSecond / 1e9),
        >= 1e6 => string.Format(CultureInfo.CurrentCulture, "{0:0.#} Mbps", bitsPerSecond / 1e6),
        > 0 => string.Format(CultureInfo.CurrentCulture, "{0:0.#} Kbps", bitsPerSecond / 1e3),
        _ => "-",
    };

    /// <summary>
    /// Returns the connection details for an adapter id from <see cref="NetworkStats"/>. The
    /// all-adapters entry describes the connection with the default gateway.
    /// </summary>
    private NetworkConnectionDetails? GetConnectionDetails(string adapterId)
    {
        var now = Environment.TickCount64;
        if (string.Equals(adapterId, _connectionDetailsAdapterId, StringComparison.Ordinal)
            && now - _connectionDetailsTime < ConnectionDetailsLifetimeMilliseconds)
        {
            return _connectionDetails;
        }

        _connectionDetailsAdapterId = adapterId;
        _connectionDetailsTime = now;
        _connectionDetails = adapterId == NetworkStats.AllPhysicalAdaptersId
            ? NetworkConnectionDetails.Read(null)
            : TryGetInterfaceId(adapterId) is Guid interfaceId ? NetworkConnectionDetails.Read(interfaceId) : null;
        return _connectionDetails;
    }

    /// <summary>Reads the interface GUID from an adapter id such as <c>network-interface:{guid}</c>.</summary>
    internal static Guid? TryGetInterfaceId(string adapterId)
    {
        var separator = adapterId.LastIndexOf(':');
        return separator >= 0 && Guid.TryParse(adapterId.AsSpan(separator + 1), out var id) ? id : null;
    }

    protected override void LoadChartData(JsonObject data)
    {
        var currentData = _dataManager.GetNetworkStats();
        var history = currentData.GetHistory(_networkIndex);
        var sent = history.Sent.Snapshot();
        var received = history.Received.Snapshot();
        var (divisor, unit) = PerformanceChartData.GetRateScale(_settingsManager.NetworkSpeedUnit, PerformanceChartData.Max(sent, received));
        data["netChartAxis"] = string.Format(CultureInfo.CurrentCulture, Resources.GetResource("NetworkUsage_Widget_Template/Chart_Y_Axis"), unit);
        data["netSeries"] = PerformanceChartData.Create(
            new PerformanceChartData.Series(Resources.GetResource("NetworkUsage_Widget_Template/Received"), PerformanceChartData.InColor, PerformanceChartData.Scale(received, divisor)),
            new PerformanceChartData.Series(Resources.GetResource("NetworkUsage_Widget_Template/Sent"), PerformanceChartData.OutColor, PerformanceChartData.Scale(sent, divisor)));
    }

    protected override string GetTemplatePath(WidgetPageState page)
    {
        return page switch
        {
            WidgetPageState.Content => @"DevHome\Templates\SystemNetworkUsageTemplate.json",
            WidgetPageState.Loading => @"DevHome\Templates\SystemNetworkUsageTemplate.json",
            _ => throw new NotImplementedException(),
        };
    }

    public string GetItemTitle(bool isBandPage)
    {
        if (ContentData.TryGetValue("networkName", out var name) && ContentData.TryGetValue("networkUsage", out var usage))
        {
            return isBandPage ? usage.GetValue<string>() : string.Format(CultureInfo.CurrentCulture, Resources.GetResource("Network_Usage_Label"), name, usage);
        }
        else
        {
            return isBandPage ? Resources.GetResource("Network_Usage_Unknown") : Resources.GetResource("Network_Usage_Unknown_Label");
        }
    }

    public string GetUpSpeed()
    {
        return ContentData.TryGetValue("netSent", out var upSpeed) ? upSpeed.GetValue<string>() : "???";
    }

    public string GetDownSpeed()
    {
        return ContentData.TryGetValue("netReceived", out var downSpeed) ? downSpeed.GetValue<string>() : "???";
    }

    private string SpeedToString(float bytesPerSec)
    {
        return _settingsManager.NetworkSpeedUnit switch
        {
            SpeedUnit.BytesPerSecond => FormatIncomingData.AsBytesPerSecString(bytesPerSec),
            SpeedUnit.BinaryBytesPerSecond => FormatIncomingData.AsBinaryBytesPerSecString(bytesPerSec),
            _ => FormatIncomingData.AsBitsPerSecString(bytesPerSec),
        };
    }

    protected override void OnActivated() => _dataManager.Start();

    protected override void OnDeactivated() => _dataManager.Stop();

    private void HandlePrevNetwork()
    {
        SelectDevice(() =>
        {
            _defaultNetworkInitialized = true;
            _networkIndex = _dataManager.GetNetworkStats().GetPrevNetworkIndex(_networkIndex);
        });
    }

    private void HandleNextNetwork()
    {
        SelectDevice(() =>
        {
            _defaultNetworkInitialized = true;
            _networkIndex = _dataManager.GetNetworkStats().GetNextNetworkIndex(_networkIndex);
        });
    }

    private ICommandResult HandleSetDefaultNetwork()
    {
        _defaultNetworkInitialized = true;
        var networkStats = _dataManager.GetNetworkStats();
        var networkName = networkStats.GetNetworkName(_networkIndex);
        _settingsManager.SetDefaultNetworkAdapterId(networkStats.GetNetworkId(_networkIndex));

        return CommandResult.ShowToast(new ToastArgs
        {
            Message = string.Format(CultureInfo.CurrentCulture, Resources.GetResource("Set_Default_Network_Success"), networkName),
            Result = CommandResult.KeepOpen(),
        });
    }

    public void Dispose()
    {
        StopActivations();
        _dataManager.Dispose();
    }

    private sealed partial class PrevNetworkCommand : InvokableCommand
    {
        private readonly SystemNetworkUsageWidgetPage _page;

        public PrevNetworkCommand(SystemNetworkUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.network_widget.prev";

        public override IconInfo Icon => Icons.NavigateBackwardIcon;

        public override ICommandResult Invoke()
        {
            _page.HandlePrevNetwork();
            return CommandResult.KeepOpen();
        }
    }

    private sealed partial class NextNetworkCommand : InvokableCommand
    {
        private readonly SystemNetworkUsageWidgetPage _page;

        public NextNetworkCommand(SystemNetworkUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.network_widget.next";

        public override IconInfo Icon => Icons.NavigateForwardIcon;

        public override ICommandResult Invoke()
        {
            _page.HandleNextNetwork();
            return CommandResult.KeepOpen();
        }
    }

    private sealed partial class SetDefaultNetworkCommand : InvokableCommand
    {
        private readonly SystemNetworkUsageWidgetPage _page;

        public SetDefaultNetworkCommand(SystemNetworkUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.network_widget.setDefault";

        public override IconInfo Icon => Icons.SetDefaultIcon;

        public override ICommandResult Invoke()
        {
            return _page.HandleSetDefaultNetwork();
        }
    }
}

internal sealed partial class SystemGPUUsageWidgetPage : WidgetPage, IDisposable
{
    public override string Id => "com.microsoft.cmdpal.gpu_widget";

    public override string Title => Resources.GetResource("GPU_Usage_Title");

    public override IconInfo Icon => Icons.GpuIcon;

    private readonly DataManager _dataManager;
    private readonly string _gpuActiveEngType = "3D";
    private int _gpuActiveIndex;
    private GPUStats.DisplayInfo? _gpuDisplayInfo;

    public SystemGPUUsageWidgetPage()
    {
        _dataManager = new(DataType.GPU, () => UpdateWidget());

        Commands = [
            new CommandContextItem(new PrevGPUCommand(this) { Name = Resources.GetResource("Previous_GPU_Title") }),
            new CommandContextItem(new NextGPUCommand(this) { Name = Resources.GetResource("Next_GPU_Title") }),
            new CommandContextItem(OpenTaskManagerCommand.Instance),
        ];
    }

    protected override void LoadContentData()
    {
        // CoreLogger.LogDebug("Getting GPU stats");
        try
        {
            ContentData.Clear();

            var timer = Stopwatch.StartNew();

            var stats = _dataManager.GetGPUStats();

            var dataDuration = timer.ElapsedMilliseconds;

            _gpuDisplayInfo = stats.GetGPUDisplayInfo(_gpuActiveIndex);

            ContentData["gpuUsage"] = FloatToPercentString(stats.GetGPUUsage(_gpuActiveIndex, _gpuActiveEngType));
            ContentData["gpuName"] = _gpuDisplayInfo.Name;
            ContentData["gpuShortName"] = _gpuDisplayInfo.ShortName;
            ContentData["gpuTemp"] = stats.GetGPUTemperature(_gpuActiveIndex);

            var memory = stats.GetGPUMemory(_gpuActiveIndex);
            var dedicated = FormatUsedOfTotal(memory.DedicatedUsed, memory.DedicatedTotal);
            var shared = FormatUsedOfTotal(memory.SharedUsed, memory.SharedTotal);
            ContentData["hasDedicatedMemory"] = memory.DedicatedTotal > 0;
            ContentData["hasSharedMemory"] = memory.SharedTotal > 0;
            ContentData["gpuDedicatedMemory"] = dedicated;
            ContentData["gpuDedicatedPercent"] = GetPercent(memory.DedicatedUsed, memory.DedicatedTotal);
            ContentData["gpuSharedMemory"] = shared;
            ContentData["gpuSharedPercent"] = GetPercent(memory.SharedUsed, memory.SharedTotal);
            if (memory.DedicatedTotal > 0 || memory.SharedTotal > 0)
            {
                ContentData["gpuMemoryLabel"] = Resources.GetResource(memory.DedicatedTotal > 0
                    ? "GPUUsage_Widget_Template/Dedicated_Memory"
                    : "GPUUsage_Widget_Template/Shared_Memory");
                ContentData["gpuMemory"] = memory.DedicatedTotal > 0 ? dedicated : shared;
            }

            var contentDuration = timer.ElapsedMilliseconds - dataDuration;

            // CoreLogger.LogDebug($"GPU stats retrieved in {dataDuration} ms, content prepared in {contentDuration} ms. (Total {timer.ElapsedMilliseconds} ms)");
        }
        catch (Exception e)
        {
            ContentData.Clear();
            if (_gpuDisplayInfo is { } previous)
            {
                _gpuDisplayInfo = previous with { Name = string.Empty, ShortName = string.Empty };
            }

            ContentData["errorMessage"] = e.Message;
            return;
        }
    }

    protected override void LoadChartData(JsonObject data)
    {
        var stats = _dataManager.GetGPUStats();
        data["gpuSeries"] = PerformanceChartData.Create(new PerformanceChartData.Series(
            Resources.GetResource("CPUUsage_Widget_Template/Chart_Legend"),
            PerformanceChartData.GpuColor,
            stats.GetGPUHistory(_gpuActiveIndex)));
        data["gpuEngines"] = CreateEngines(stats, _gpuActiveIndex);
    }

    protected override string GetTemplatePath(WidgetPageState page)
    {
        return page switch
        {
            WidgetPageState.Content => @"DevHome\Templates\SystemGPUUsageTemplate.json",
            WidgetPageState.Loading => @"DevHome\Templates\SystemGPUUsageTemplate.json",
            _ => throw new NotImplementedException(),
        };
    }

    /// <summary>Lists each engine type, such as 3D and Copy, with its utilization and history, as in Task Manager.</summary>
    private static JsonArray CreateEngines(GPUStats stats, int gpuIndex)
    {
        var array = new JsonArray();
        foreach (var engine in stats.GetGPUEngines(gpuIndex))
        {
            array.Add((JsonNode)CreateEngine(
                Resources.GetResource($"GPUUsage_Widget_Template/Engine_{GPUStats.EngineTypes[engine.Type]}"),
                engine.Percent,
                stats.GetGPUEngineHistory(gpuIndex, engine.Type)));
        }

        return array;
    }

    /// <summary>One engine tile: its name, its utilization, and a sparkline of its history.</summary>
    internal static JsonObject CreateEngine(string name, float percent, float[] history) => new()
    {
        ["name"] = name,
        ["text"] = FloatToPercentString(percent / 100f),
        ["chartMax"] = PerformanceChartData.GetSparklineMax(PerformanceChartData.Max(history)),
        ["series"] = PerformanceChartData.Create(new PerformanceChartData.Series(name, PerformanceChartData.GpuColor, history)),
    };

    public string GetItemTitle(bool isBandPage)
    {
        if (ContentData.TryGetValue("gpuName", out var name) && ContentData.TryGetValue("gpuUsage", out var usage))
        {
            return isBandPage ? usage.GetValue<string>() : string.Format(CultureInfo.CurrentCulture, Resources.GetResource("GPU_Usage_Label"), name, usage);
        }
        else
        {
            return isBandPage ? Resources.GetResource("GPU_Usage_Unknown") : Resources.GetResource("GPU_Usage_Unknown_Label");
        }
    }

    public void ConfigureBandItem(ListItem item) => PerformanceMonitorDockItemPresentation.ConfigureGpuValueLabel(item, _gpuDisplayInfo);

    protected override void OnActivated() => _dataManager.Start();

    protected override void OnDeactivated() => _dataManager.Stop();

    private void HandlePrevGPU()
    {
        SelectDevice(() => _gpuActiveIndex = _dataManager.GetGPUStats().GetPrevGPUIndex(_gpuActiveIndex));
    }

    private void HandleNextGPU()
    {
        SelectDevice(() => _gpuActiveIndex = _dataManager.GetGPUStats().GetNextGPUIndex(_gpuActiveIndex));
    }

    public void Dispose()
    {
        StopActivations();
        _dataManager.Dispose();
    }

    private sealed partial class PrevGPUCommand : InvokableCommand
    {
        private readonly SystemGPUUsageWidgetPage _page;

        public PrevGPUCommand(SystemGPUUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.gpu_widget.prev";

        public override IconInfo Icon => Icons.NavigateBackwardIcon;

        public override ICommandResult Invoke()
        {
            _page.HandlePrevGPU();
            return CommandResult.KeepOpen();
        }
    }

    private sealed partial class NextGPUCommand : InvokableCommand
    {
        private readonly SystemGPUUsageWidgetPage _page;

        public NextGPUCommand(SystemGPUUsageWidgetPage page)
        {
            _page = page;
        }

        public override string Id => "com.microsoft.cmdpal.gpu_widget.next";

        public override IconInfo Icon => Icons.NavigateForwardIcon;

        public override ICommandResult Invoke()
        {
            _page.HandleNextGPU();
            return CommandResult.KeepOpen();
        }
    }
}

internal sealed partial class SystemBatteryUsageWidgetPage : WidgetPage, IDisposable
{
    public override string Id => "com.microsoft.cmdpal.battery_widget";

    public override string Title => Resources.GetResource("Battery_Usage_Title");

    public override IconInfo Icon => Icons.BatteryIcon;

    public IconInfo CurrentIcon { get; private set; } = Icons.BatteryIcon;

    private readonly DataManager _dataManager;

    public SystemBatteryUsageWidgetPage()
    {
        _dataManager = new(DataType.Battery, () => UpdateWidget());
    }

    protected override void LoadContentData()
    {
        try
        {
            ContentData.Clear();

            var stats = _dataManager.GetBatteryStats();

            CurrentIcon = Icons.BatteryGlyph(stats.ChargePercent, stats.IsCharging, stats.HasBattery);

            if (!stats.HasBattery)
            {
                ContentData["batteryCharge"] = "—";
                ContentData["batteryStatus"] = Resources.GetResource("Battery_Usage_Unknown");
                ContentData["batteryTimeRemaining"] = string.Empty;
                ContentData["batteryStatusStyle"] = "default";
                ContentData["batteryIcon"] = string.Empty;
                ContentData["batteryPercent"] = 0;
                ContentData["batteryColor"] = "accent";
                return;
            }

            ContentData["batteryCharge"] = stats.ChargePercent >= 0
                ? FloatToPercentString(stats.ChargePercent)
                : "—";

            ContentData["batteryStatus"] = GetStatusText(stats);
            ContentData["batteryTimeRemaining"] = GetTimeRemainingText(stats);
            ContentData["batteryStatusStyle"] = stats.IsCharging ? "good" : stats.IsOnAcPower ? "informative" : "accent";
            ContentData["batteryColor"] = GetChargeColor(stats.IsCharging, stats.ChargePercent);
            ContentData["batteryIcon"] = GetChargeIconName(stats.IsCharging, stats.ChargePercent);
            ContentData["batteryPercent"] = Math.Round(Math.Max(0, stats.ChargePercent) * 100);

            stats.ReadReport();
            if (GetDisplayedRate(stats.IsCharging, stats.IsOnAcPower, stats.ChargeRateMilliwatts) is int rate)
            {
                ContentData["batteryRateLabel"] = Resources.GetResource(rate > 0 ? "Battery_Widget_Template/Charge_Rate" : "Battery_Widget_Template/Discharge_Rate");
                ContentData["batteryRate"] = string.Format(CultureInfo.CurrentCulture, "{0:0.#} W", Math.Abs(rate) / 1000.0);
            }

            if (stats.FullChargeCapacityMilliwattHours is int full && full > 0)
            {
                ContentData["batteryFullCapacity"] = string.Format(CultureInfo.CurrentCulture, "{0:0.#} Wh", full / 1000.0);
                if (stats.DesignCapacityMilliwattHours is int design && design > 0)
                {
                    ContentData["batteryHealth"] = FloatToPercentString(Math.Min(1f, (float)full / design));
                    ContentData["batteryDesignCapacity"] = string.Format(CultureInfo.CurrentCulture, "{0:0.#} Wh", design / 1000.0);
                }
            }
        }
        catch (Exception e)
        {
            ContentData.Clear();
            ContentData["errorMessage"] = e.Message;
            CurrentIcon = Icons.BatteryGlyph(-1, false, false);
            return;
        }
    }

    /// <summary>
    /// Returns the rate to show in milliwatts: positive while charging, negative on battery power, and
    /// none while plugged in and idle, when small readings come and go.
    /// </summary>
    internal static int? GetDisplayedRate(bool isCharging, bool isOnAcPower, int? rateMilliwatts) => rateMilliwatts switch
    {
        > 0 when isCharging => rateMilliwatts,
        < 0 when !isOnAcPower => rateMilliwatts,
        _ => null,
    };

    /// <summary>
    /// Green while charging or above half, then warning, then attention when low. An unknown
    /// charge (-1) uses the accent color.
    /// </summary>
    internal static string GetChargeColor(bool isCharging, float chargePercent) => chargePercent switch
    {
        < 0 => "accent",
        _ when isCharging => "good",
        > 0.5f => "good",
        > 0.2f => "warning",
        _ => "attention",
    };

    /// <summary>
    /// Returns the Adaptive Cards icon for the charge: <c>BatteryCharge</c> while charging,
    /// otherwise <c>Battery0</c> to <c>Battery10</c>. An unknown charge has no icon.
    /// </summary>
    internal static string GetChargeIconName(bool isCharging, float chargePercent) => chargePercent switch
    {
        < 0 => string.Empty,
        _ when isCharging => "BatteryCharge",
        _ => "Battery" + ((int)Math.Round(Math.Min(chargePercent, 1) * 10)).ToString(CultureInfo.InvariantCulture),
    };

    protected override string GetTemplatePath(WidgetPageState page)
    {
        return page switch
        {
            WidgetPageState.Content => @"DevHome\Templates\SystemBatteryTemplate.json",
            WidgetPageState.Loading => @"DevHome\Templates\SystemBatteryTemplate.json",
            _ => throw new NotImplementedException(),
        };
    }

    public string GetItemTitle(bool isBandPage)
    {
        if (!ContentData.TryGetValue("batteryCharge", out var charge))
        {
            return isBandPage ? Resources.GetResource("Battery_Usage_Unknown") : Resources.GetResource("Battery_Usage_Unknown_Label");
        }

        if (charge.GetValue<string>() == "—")
        {
            return isBandPage ? Resources.GetResource("Battery_Usage_Unknown") : Resources.GetResource("Battery_Usage_Unknown_Label");
        }

        if (isBandPage)
        {
            return charge.GetValue<string>();
        }

        var isCharging = ContentData.TryGetValue("batteryStatus", out var status)
            && status.GetValue<string>() == Resources.GetResource("Battery_Status_Charging");

        var labelKey = isCharging ? "Battery_Usage_Charging_Label" : "Battery_Usage_Label";
        return string.Format(CultureInfo.CurrentCulture, Resources.GetResource(labelKey), charge);
    }

    private static string GetStatusText(BatteryStats stats)
    {
        if (stats.IsCharging)
        {
            return Resources.GetResource("Battery_Status_Charging");
        }

        return stats.IsOnAcPower
            ? Resources.GetResource("Battery_Status_OnAc")
            : Resources.GetResource("Battery_Status_OnBattery");
    }

    private static string GetTimeRemainingText(BatteryStats stats)
    {
        if (stats.IsCharging)
        {
            return Resources.GetResource("Battery_Time_Remaining_Charging");
        }

        if (stats.IsOnAcPower)
        {
            return Resources.GetResource("Battery_Time_Remaining_OnAc");
        }

        if (stats.SecondsRemaining < 0)
        {
            return Resources.GetResource("Battery_Time_Remaining_Unknown");
        }

        var totalMinutes = stats.SecondsRemaining / 60;
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;

        if (hours > 0)
        {
            return string.Format(
                CultureInfo.CurrentCulture,
                Resources.GetResource("Battery_Time_Remaining_Format"),
                hours,
                minutes);
        }

        return string.Format(
            CultureInfo.CurrentCulture,
            Resources.GetResource("Battery_Time_Remaining_Minutes_Format"),
            minutes);
    }

    protected override void OnActivated() => _dataManager.Start();

    protected override void OnDeactivated() => _dataManager.Stop();

    public void Dispose()
    {
        StopActivations();
        _dataManager.Dispose();
    }
}

internal sealed partial class OpenTaskManagerCommand : InvokableCommand
{
    internal static readonly OpenTaskManagerCommand Instance = new();

    public override string Id => "com.microsoft.cmdpal.open_task_manager";

    public override IconInfo Icon => Icons.StackedAreaIcon; // StackedAreaIcon looks like task manager's icon

    public override string Name => Resources.GetResource("Open_Task_Manager_Title");

    public override ICommandResult Invoke()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "taskmgr.exe",
                UseShellExecute = true,
            });
        }
        catch (Exception e)
        {
            CoreLogger.LogError("Error launching Task Manager.", e);
        }

        return CommandResult.Hide();
    }
}

internal static class FormatIncomingData
{
    public static string AsBitsPerSecString(float value)
    {
        // Bytes to bits
        value *= 8;

        // bits to Kbits (SI decimal, 1000-based, as network speeds are measured)
        value /= 1000;
        if (value < 1000)
        {
            if (value < 100)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} Kbps", value);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} Kbps", value);
        }

        // Kbits to Mbits
        value /= 1000;
        if (value < 1000)
        {
            if (value < 100)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} Mbps", value);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} Mbps", value);
        }

        // Mbits to Gbits
        value /= 1000;
        if (value < 100)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} Gbps", value);
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0} Gbps", value);
    }

    public static string AsBytesPerSecString(float value)
    {
        // Bytes to KB (SI decimal, 1000-based)
        value /= 1000;
        if (value < 1000)
        {
            if (value < 100)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB/s", value);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} KB/s", value);
        }

        // KB to MB
        value /= 1000;
        if (value < 1000)
        {
            if (value < 100)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MB/s", value);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} MB/s", value);
        }

        // MB to GB
        value /= 1000;
        if (value < 100)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB/s", value);
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0} GB/s", value);
    }

    public static string AsBinaryBytesPerSecString(float value)
    {
        // Bytes to KiB
        value /= 1024;
        if (value < 1024)
        {
            if (value < 100)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KiB/s", value);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} KiB/s", value);
        }

        // KiB to MiB
        value /= 1024;
        if (value < 1024)
        {
            if (value < 100)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} MiB/s", value);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} MiB/s", value);
        }

        // MiB to GiB
        value /= 1024;
        if (value < 100)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} GiB/s", value);
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0} GiB/s", value);
    }
}
