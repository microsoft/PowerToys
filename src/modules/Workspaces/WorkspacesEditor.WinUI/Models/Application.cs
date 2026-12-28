// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Text.Json.Serialization;

using CommunityToolkit.Mvvm.ComponentModel;

using Microsoft.UI.Xaml.Media.Imaging;

using WorkspacesCsharpLibrary.Models;
using WorkspacesEditor.Helpers;

namespace WorkspacesEditor.Models
{
    public enum WindowPositionKind
    {
        Custom = 0,
        Maximized = 1,
        Minimized = 2,
    }

    public partial class Application : BaseApplication, IDisposable
    {
        private bool _isInitialized;

        public Application()
        {
        }

        public Application(Application other)
        {
            Id = other.Id;
            AppName = other.AppName;
            AppPath = other.AppPath;
            AppTitle = other.AppTitle;
            PackageFullName = other.PackageFullName;
            AppUserModelId = other.AppUserModelId;
            PwaAppId = other.PwaAppId;
            CommandLineArguments = other.CommandLineArguments;
            IsElevated = other.IsElevated;
            CanLaunchElevated = other.CanLaunchElevated;
            Minimized = other.Minimized;
            Maximized = other.Maximized;
            Position = other.Position;
            MonitorNumber = other.MonitorNumber;
            Version = other.Version;

            IsNotFound = other.IsNotFound;
            IsHighlighted = other.IsHighlighted;
            RepeatIndex = other.RepeatIndex;
            PackagedId = other.PackagedId;
            PackagedName = other.PackagedName;
            PackagedPublisherID = other.PackagedPublisherID;
            Aumid = other.Aumid;
            IsExpanded = other.IsExpanded;
            IsIncluded = other.IsIncluded;
            Parent = other.Parent;
        }

        public Project Parent { get; set; }

        public struct WindowPosition
        {
            public int X { get; set; }

            public int Y { get; set; }

            public int Width { get; set; }

            public int Height { get; set; }

            public static bool operator ==(WindowPosition left, WindowPosition right)
            {
                return left.X == right.X && left.Y == right.Y && left.Width == right.Width && left.Height == right.Height;
            }

            public static bool operator !=(WindowPosition left, WindowPosition right)
            {
                return left.X != right.X || left.Y != right.Y || left.Width != right.Width || left.Height != right.Height;
            }

            public override readonly bool Equals(object obj)
            {
                if (obj == null || GetType() != obj.GetType())
                {
                    return false;
                }

                WindowPosition pos = (WindowPosition)obj;
                return X == pos.X && Y == pos.Y && Width == pos.Width && Height == pos.Height;
            }

            public override readonly int GetHashCode()
            {
                return HashCode.Combine(X, Y, Width, Height);
            }
        }

        public string Id { get; set; }

        internal string IdWithoutBraces => Guid.TryParseExact(Id, "B", out var guid) ? guid.ToString("D") : Id;

        public string AppName { get; set; }

        public string AppTitle { get; set; }

        public string CommandLineArguments { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AppMainParams))]
        [NotifyPropertyChangedFor(nameof(IsAppMainParamVisible))]
        public partial bool IsElevated { get; set; }

        public bool CanLaunchElevated { get; set; }

        internal void SwitchDeletion()
        {
            IsIncluded = !IsIncluded;
            RedrawPreviewImage();
        }

        private void RedrawPreviewImage()
        {
            if (_isInitialized)
            {
                Parent?.InitializePreview();
            }
        }

        private bool _minimized;
        private bool _maximized;

        public bool Minimized
        {
            get => _minimized;
            set => UpdateWindowState(_maximized, value);
        }

        public bool Maximized
        {
            get => _maximized;
            set => UpdateWindowState(value, _minimized);
        }

        public bool EditPositionEnabled => !_minimized && !_maximized;

        public int PositionComboboxIndex
        {
            get => _maximized ? (int)WindowPositionKind.Maximized : _minimized ? (int)WindowPositionKind.Minimized : (int)WindowPositionKind.Custom;
            set
            {
                if (value is < (int)WindowPositionKind.Custom or > (int)WindowPositionKind.Minimized)
                {
                    return;
                }

                bool maximized = value == (int)WindowPositionKind.Maximized;
                bool minimized = value == (int)WindowPositionKind.Minimized;
                if (!UpdateWindowState(maximized, minimized))
                {
                    return;
                }

                RedrawPreviewImage();
            }
        }

        private bool UpdateWindowState(bool maximized, bool minimized)
        {
            if (_maximized == maximized && _minimized == minimized)
            {
                return false;
            }

            bool wasEditPositionEnabled = EditPositionEnabled;
            bool maximizedChanged = _maximized != maximized;
            bool minimizedChanged = _minimized != minimized;

            _maximized = maximized;
            _minimized = minimized;

            if (maximizedChanged)
            {
                OnPropertyChanged(nameof(Maximized));
            }

            if (minimizedChanged)
            {
                OnPropertyChanged(nameof(Minimized));
            }

            OnPropertyChanged(nameof(PositionComboboxIndex));

            if (wasEditPositionEnabled != EditPositionEnabled)
            {
                OnPropertyChanged(nameof(EditPositionEnabled));
                if (IsIncluded)
                {
                    Parent?.NotifyCanBeSavedChanged();
                }
            }

            return true;
        }

        public string AppMainParams
        {
            get
            {
                string adminStr = ResourceLoaderInstance.ResourceLoader?.GetString("Admin") ?? "Admin";
                string argsStr = ResourceLoaderInstance.ResourceLoader?.GetString("Args") ?? "Args";

                string result = IsElevated ? adminStr : string.Empty;
                if (!string.IsNullOrWhiteSpace(CommandLineArguments))
                {
                    result += (result == string.Empty ? string.Empty : " | ") + argsStr + ": " + CommandLineArguments;
                }

                return result;
            }
        }

        public bool IsAppMainParamVisible => !string.IsNullOrWhiteSpace(AppMainParams);

        [JsonIgnore]
        public string NotFoundTooltip => ResourceLoaderInstance.ResourceLoader?.GetString("NotFoundTooltip") ?? "The application cannot be found";

        [JsonIgnore]
        public bool IsHighlighted { get; set; }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(RepeatIndexString))]
        [JsonIgnore]
        public partial int RepeatIndex { get; set; }

        [JsonIgnore]
        public string RepeatIndexString => RepeatIndex <= 1 ? string.Empty : RepeatIndex.ToString(CultureInfo.InvariantCulture);

        private WindowPosition _position;

        public WindowPosition Position
        {
            get => _position;
            set
            {
                bool sizeChanged = value.Width != _position.Width || value.Height != _position.Height;
                _position = value;
                _scaledPosition = null;
                if (sizeChanged && IsIncluded && EditPositionEnabled)
                {
                    Parent?.NotifyCanBeSavedChanged();
                }
            }
        }

        private WindowPosition? _scaledPosition;

        public WindowPosition ScaledPosition
        {
            get
            {
                if (_scaledPosition == null)
                {
                    double scaleFactor = MonitorSetup.Dpi / 96.0;
                    _scaledPosition = new WindowPosition()
                    {
                        X = (int)(scaleFactor * Position.X),
                        Y = (int)(scaleFactor * Position.Y),
                        Height = (int)(scaleFactor * Position.Height),
                        Width = (int)(scaleFactor * Position.Width),
                    };
                }

                return _scaledPosition.Value;
            }
        }

        private int _monitorNumber;

        public int MonitorNumber
        {
            get => _monitorNumber;
            set
            {
                if (_monitorNumber != value)
                {
                    _monitorNumber = value;
                    _monitorSetup = null;
                    _scaledPosition = null;
                    Parent?.NotifyApplicationsChanged();
                }
            }
        }

        private MonitorSetup _monitorSetup;

        public MonitorSetup MonitorSetup
        {
            get
            {
                _monitorSetup ??= Parent.GetMonitorForApp(this);

                return _monitorSetup;
            }
        }

        public void InitializationFinished()
        {
            _isInitialized = true;
        }

        [ObservableProperty]
        public partial bool IsExpanded { get; set; }

        public string DeleteButtonContent
        {
            get
            {
                string removeStr = ResourceLoaderInstance.ResourceLoader?.GetString("Remove") ?? "Remove";
                string addBackStr = ResourceLoaderInstance.ResourceLoader?.GetString("AddBack") ?? "Add back";
                return IsIncluded ? removeStr : addBackStr;
            }
        }

        public string DeleteButtonAccessibleName => $"{DeleteButtonContent} {AppName}";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DeleteButtonContent))]
        [NotifyPropertyChangedFor(nameof(DeleteButtonAccessibleName))]
        public partial bool IsIncluded { get; set; } = true;

        partial void OnIsIncludedChanged(bool oldValue, bool newValue)
        {
            if (!newValue)
            {
                IsExpanded = false;
            }

            Parent?.NotifyMonitorReferencesChanged();
        }

        private BitmapImage _iconImage;
        private bool _isIconImageLoaded;

        [JsonIgnore]
        public BitmapImage IconImage
        {
            get
            {
                // Create WinUI images only when the UI requests them, not during model initialization.
                if (!_isIconImageLoaded)
                {
                    _iconImage = IconHelper.TryGetApplicationIcon(this);
                    _isIconImageLoaded = true;
                }

                return _iconImage;
            }
        }

        internal void CommandLineTextChanged(string newCommandLineValue)
        {
            CommandLineArguments = newCommandLineValue;
            OnPropertyChanged(nameof(AppMainParams));
            OnPropertyChanged(nameof(IsAppMainParamVisible));
        }

        internal void ApplyDraftSettings(Application beforeCapture, Application current)
        {
            CommandLineArguments = current.CommandLineArguments;
            IsElevated = current.IsElevated;
            CanLaunchElevated |= current.CanLaunchElevated;
            IsIncluded = current.IsIncluded;
            if (ReferenceEquals(beforeCapture, current))
            {
                return;
            }

            if (beforeCapture.PositionComboboxIndex != current.PositionComboboxIndex)
            {
                UpdateWindowState(current.Maximized, current.Minimized);
            }

            // The snapshot owns the new layout except for fields edited while it was running.
            var before = beforeCapture.Position;
            var edited = current.Position;
            if (before != edited)
            {
                Position = new WindowPosition
                {
                    X = before.X == edited.X ? Position.X : edited.X,
                    Y = before.Y == edited.Y ? Position.Y : edited.Y,
                    Width = before.Width == edited.Width ? Position.Width : edited.Width,
                    Height = before.Height == edited.Height ? Position.Height : edited.Height,
                };
            }
        }

        internal void UpdatePositionX(string text)
        {
            if (!int.TryParse(text, out int value))
            {
                value = 0;
            }

            if (Position.X == value)
            {
                return;
            }

            Position = new WindowPosition { X = value, Y = Position.Y, Width = Position.Width, Height = Position.Height };
            MarkPositionChanged();
        }

        internal void UpdatePositionY(string text)
        {
            if (!int.TryParse(text, out int value))
            {
                value = 0;
            }

            if (Position.Y == value)
            {
                return;
            }

            Position = new WindowPosition { X = Position.X, Y = value, Width = Position.Width, Height = Position.Height };
            MarkPositionChanged();
        }

        internal void UpdatePositionWidth(string text)
        {
            if (!int.TryParse(text, out int value))
            {
                value = 0;
            }

            if (Position.Width == value)
            {
                return;
            }

            Position = new WindowPosition { X = Position.X, Y = Position.Y, Width = value, Height = Position.Height };
            MarkPositionChanged();
        }

        internal void UpdatePositionHeight(string text)
        {
            if (!int.TryParse(text, out int value))
            {
                value = 0;
            }

            if (Position.Height == value)
            {
                return;
            }

            Position = new WindowPosition { X = Position.X, Y = Position.Y, Width = Position.Width, Height = value };
            MarkPositionChanged();
        }

        private void MarkPositionChanged()
        {
            if (Parent != null)
            {
                Parent.IsPositionChangedManually = true;
                Parent.InitializePreview();
            }
        }

        public new void Dispose()
        {
            base.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
