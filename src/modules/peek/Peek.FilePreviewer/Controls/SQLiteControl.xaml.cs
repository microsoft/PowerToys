// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;

using CommunityToolkit.WinUI.UI.Controls;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Peek.Common.Helpers;
using Peek.FilePreviewer.Previewers;
using Peek.FilePreviewer.Previewers.Interfaces;
using Peek.FilePreviewer.Previewers.SqlitePreviewer.Models;
using VirtualKey = Windows.System.VirtualKey;

namespace Peek.FilePreviewer.Controls
{
    public sealed partial class SqliteControl : UserControl, IDisposable
    {
        public static readonly DependencyProperty TablesProperty = DependencyProperty.Register(
            nameof(Tables),
            typeof(ObservableCollection<SqliteTableInfo>),
            typeof(SqliteControl),
            new PropertyMetadata(null, OnTablesPropertyChanged));

        public static readonly DependencyProperty LoadingStateProperty = DependencyProperty.Register(
            nameof(LoadingState),
            typeof(PreviewState),
            typeof(SqliteControl),
            new PropertyMetadata(PreviewState.Uninitialized));

        public static readonly DependencyProperty TableCountProperty = DependencyProperty.Register(
            nameof(TableCount),
            typeof(string),
            typeof(SqliteControl),
            new PropertyMetadata(null));

        public static readonly DependencyProperty PreviewerProperty = DependencyProperty.Register(
            nameof(Previewer),
            typeof(ISqlitePreviewer),
            typeof(SqliteControl),
            new PropertyMetadata(null));

        private double _lastColumnAutoWidth = double.NaN;

        private SqliteTableInfo? _currentTable;

        private Action? _cancelTableDataLoad;

        private bool _disposed;

        public ObservableCollection<SqliteTableInfo>? Tables
        {
            get => (ObservableCollection<SqliteTableInfo>?)GetValue(TablesProperty);
            set => SetValue(TablesProperty, value);
        }

        public PreviewState? LoadingState
        {
            get => (PreviewState)GetValue(LoadingStateProperty);
            set => SetValue(LoadingStateProperty, value);
        }

        public string? TableCount
        {
            get => (string?)GetValue(TableCountProperty);
            set => SetValue(TableCountProperty, value);
        }

        public ISqlitePreviewer? Previewer
        {
            get => (ISqlitePreviewer?)GetValue(PreviewerProperty);
            set => SetValue(PreviewerProperty, value);
        }

        public SqliteControl()
        {
            this.InitializeComponent();
        }

        private static void OnTablesPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var control = (SqliteControl)d;

            if (e.OldValue is ObservableCollection<SqliteTableInfo> oldCollection)
            {
                oldCollection.CollectionChanged -= control.OnTablesCollectionChanged;
            }

            control.TableTreeView.RootNodes.Clear();
            control.ClearDataView();

            if (e.NewValue is ObservableCollection<SqliteTableInfo> newCollection)
            {
                newCollection.CollectionChanged += control.OnTablesCollectionChanged;
                foreach (var table in newCollection)
                {
                    control.AddTableNode(table);
                }
            }
        }

        private void OnTablesCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null)
            {
                foreach (SqliteTableInfo table in e.NewItems)
                {
                    AddTableNode(table);
                }
            }
            else if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                TableTreeView.RootNodes.Clear();
                ClearDataView();
            }
        }

        private void AddTableNode(SqliteTableInfo table)
        {
            var tableNode = new TreeViewNode
            {
                Content = new SqliteTreeNode { Name = table.Name, Glyph = "\uE8B3", Table = table, },
            };
            foreach (var col in table.Columns)
            {
                tableNode.Children.Add(new TreeViewNode
                {
                    Content = new SqliteTreeNode { Name = col.DisplayText, Column = col, },
                });
            }

            TableTreeView.RootNodes.Add(tableNode);
        }

        private async void TableTreeView_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
        {
            if (_disposed)
            {
                return;
            }

            if (args.InvokedItem is TreeViewNode { Content: SqliteTreeNode { Table: SqliteTableInfo table } })
            {
                _cancelTableDataLoad?.Invoke();

                using var cts = new System.Threading.CancellationTokenSource();
                Action cancelCurrentLoad = cts.Cancel;
                _cancelTableDataLoad = cancelCurrentLoad;
                var token = cts.Token;

                var previewer = Previewer;
                try
                {
                    if (previewer != null)
                    {
                        await System.Threading.Tasks.Task.Run(() => previewer.LoadTableDataAsync(table, token), token);
                    }

                    if (!_disposed && !token.IsCancellationRequested)
                    {
                        ShowTableData(table);
                    }
                }
                catch (System.OperationCanceledException)
                {
                    // Superseded by a newer selection, file switch, or control disposal.
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // A malformed / locked / unsupported table would otherwise crash Peek from this async void handler.
                }
                finally
                {
                    if (ReferenceEquals(_cancelTableDataLoad, cancelCurrentLoad))
                    {
                        _cancelTableDataLoad = null;
                    }
                }
            }
        }

        private void ShowTableData(SqliteTableInfo table)
        {
            _currentTable = table;
            _lastColumnAutoWidth = double.NaN;
            TableDataGrid.Columns.Clear();
            foreach (var col in table.Columns)
            {
                TableDataGrid.Columns.Add(new DataGridTextColumn
                {
                    Header = col.Name,
                    Binding = new Binding { Path = new PropertyPath($"[{col.BindingKey}]") },
                    IsReadOnly = true,
                    Tag = col,
                    Visibility = col.IsIncluded ? Visibility.Visible : Visibility.Collapsed,
                });
            }

            TableDataGrid.ItemsSource = table.Rows;

            RecordCountText.Text = table.RowCount > table.Rows.Count
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    ResourceLoaderInstance.ResourceLoader.GetString("Sqlite_Row_Count_Truncated"),
                    table.Rows.Count,
                    table.RowCount)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    ResourceLoaderInstance.ResourceLoader.GetString("Sqlite_Row_Count"),
                    table.RowCount);

            RecordCountFooter.Visibility = Visibility.Visible;
            NoSelectionText.Visibility = Visibility.Collapsed;
            UpdateDataGridVisibility();
        }

        private void ColumnCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is not CheckBox checkBox || checkBox.Tag is not SqliteColumnInfo column)
            {
                return;
            }

            column.IsIncluded = checkBox.IsChecked == true;

            if (_currentTable == null || !_currentTable.Columns.Contains(column))
            {
                return;
            }

            var gridColumn = TableDataGrid.Columns.FirstOrDefault(c => ReferenceEquals(c.Tag, column));
            gridColumn?.Visibility = column.IsIncluded ? Visibility.Visible : Visibility.Collapsed;

            foreach (var col in TableDataGrid.Columns)
            {
                if (col.Width.IsStar)
                {
                    col.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
                }
            }

            _lastColumnAutoWidth = double.NaN;
            UpdateDataGridVisibility();
        }

        private void UpdateDataGridVisibility()
        {
            bool hasVisibleColumns = TableDataGrid.Columns.Any(c => c.Visibility == Visibility.Visible);
            TableDataGrid.Visibility = hasVisibleColumns ? Visibility.Visible : Visibility.Collapsed;
            NoColumnsSelectedText.Visibility = hasVisibleColumns ? Visibility.Collapsed : Visibility.Visible;

            if (hasVisibleColumns)
            {
                // Defer measurement until layout has completed so ActualWidth values are valid
                // when deciding whether to stretch the last visible column.
                TableDataGrid.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, AdjustLastColumnWidth);
            }
        }

        private void SchemaPaneSplitter_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // GridSplitter resizes on Left/Right but leaves the event unhandled, which would also
            // trigger the Peek window's Left/Right accelerators and navigate to another file.
            if (e.Key is VirtualKey.Left or VirtualKey.Right)
            {
                e.Handled = true;
            }
        }

        private void TableDataGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            AdjustLastColumnWidth();
        }

        private void AdjustLastColumnWidth()
        {
            if (_disposed || TableDataGrid.ActualWidth <= 0)
            {
                return;
            }

            var visibleColumns = TableDataGrid.Columns.Where(c => c.Visibility == Visibility.Visible).ToList();
            if (visibleColumns.Count == 0)
            {
                return;
            }

            var lastCol = visibleColumns[^1];

            // Reset any Star-stretched column that is no longer the last visible column,
            // or the last column itself if its natural auto-width has not been captured yet.
            bool needsRelayout = false;
            foreach (var col in TableDataGrid.Columns)
            {
                bool isLastVisible = ReferenceEquals(col, lastCol);
                if (col.Width.IsStar && (!isLastVisible || double.IsNaN(_lastColumnAutoWidth)))
                {
                    col.Width = new DataGridLength(1, DataGridLengthUnitType.Auto);
                    if (col.Visibility == Visibility.Visible)
                    {
                        needsRelayout = true;
                    }
                }
            }

            if (needsRelayout)
            {
                TableDataGrid.DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, AdjustLastColumnWidth);
                return;
            }

            // Capture the last column's natural auto-width the first time it is measured.
            // Once the column is Star-stretched we keep using the stored value so that
            // window resizes can correctly revert to Auto when the grid becomes too narrow.
            if (!lastCol.Width.IsStar && lastCol.ActualWidth > 0)
            {
                _lastColumnAutoWidth = lastCol.ActualWidth;
            }

            if (double.IsNaN(_lastColumnAutoWidth) || _lastColumnAutoWidth <= 0)
            {
                return;
            }

            double otherColumnsWidth = 0;
            for (int i = 0; i < visibleColumns.Count - 1; i++)
            {
                otherColumnsWidth += visibleColumns[i].ActualWidth;
            }

            lastCol.Width = otherColumnsWidth + _lastColumnAutoWidth < TableDataGrid.ActualWidth
                ? new DataGridLength(1, DataGridLengthUnitType.Star)
                : new DataGridLength(1, DataGridLengthUnitType.Auto);
        }

        private void ClearDataView()
        {
            _cancelTableDataLoad?.Invoke();
            _cancelTableDataLoad = null;
            _lastColumnAutoWidth = double.NaN;
            TableDataGrid.Columns.Clear();
            TableDataGrid.ItemsSource = null;
            _currentTable = null;
            RecordCountFooter.Visibility = Visibility.Collapsed;
            TableDataGrid.Visibility = Visibility.Collapsed;
            NoColumnsSelectedText.Visibility = Visibility.Collapsed;
            NoSelectionText.Visibility = Visibility.Visible;
        }

        public void Dispose()
        {
            _disposed = true;
            _cancelTableDataLoad?.Invoke();
            _cancelTableDataLoad = null;
        }

        public sealed class SqliteTreeNode
        {
            public string Name { get; set; } = string.Empty;

            public string Glyph { get; set; } = string.Empty;

            public SqliteTableInfo? Table { get; set; }

            public SqliteColumnInfo? Column { get; set; }
        }
    }
}
