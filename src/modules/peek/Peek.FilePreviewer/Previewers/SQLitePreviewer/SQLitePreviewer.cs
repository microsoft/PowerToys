// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Dispatching;
using Peek.Common.Extensions;
using Peek.Common.Helpers;
using Peek.Common.Models;
using Peek.FilePreviewer.Models;
using Peek.FilePreviewer.Previewers.Interfaces;
using Peek.FilePreviewer.Previewers.SqlitePreviewer.Helpers;
using Peek.FilePreviewer.Previewers.SqlitePreviewer.Models;
using Windows.Foundation;

namespace Peek.FilePreviewer.Previewers.SqlitePreviewer
{
    public partial class SqlitePreviewer : ObservableObject, ISqlitePreviewer
    {
        private const int SqliteBusy = 5;
        private const int SqliteLocked = 6;
        private const int SqliteReadOnly = 8;
        private const int SqliteCantOpen = 14;
        private const int SqliteProtocol = 15;

        [ObservableProperty]
        private PreviewState _state;

        [ObservableProperty]
        private string? _tableCountText;

        public ObservableCollection<SqliteTableInfo> Tables { get; } = [];

        private IFileSystemItem Item { get; }

        private DispatcherQueue Dispatcher { get; }

        private static readonly HashSet<string> _supportedFileTypes = [".db", ".sqlite", ".sqlite3"];

        public SqlitePreviewer(IFileSystemItem file)
        {
            Item = file;
            Dispatcher = DispatcherQueue.GetForCurrentThread();
        }

        public static bool IsItemSupported(IFileSystemItem item)
        {
            if (!_supportedFileTypes.Contains(item.Extension.ToLowerInvariant()))
            {
                return false;
            }

            try
            {
                using var stream = new FileStream(item.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var buffer = new byte[16];
                int bytesRead = stream.Read(buffer, 0, 16);
                if (bytesRead == 16)
                {
                    var header = System.Text.Encoding.ASCII.GetString(buffer);
                    return header == "SQLite format 3\0";
                }
            }
            catch
            {
                // Ignored
            }

            return false;
        }

        public Task<PreviewSize> GetPreviewSizeAsync(CancellationToken cancellationToken)
        {
            var size = new Size(800, 500);
            return Task.FromResult(new PreviewSize { MonitorSize = size, UseEffectivePixels = true });
        }

        public async Task LoadPreviewAsync(CancellationToken cancellationToken)
        {
            State = PreviewState.Loading;

            var tables = await ExecuteReadOnlyAsync(
                async connection =>
                {
                    var tableNames = new List<string>();
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText = @"SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT LIKE 'sqlite\_%' ESCAPE '\' ORDER BY name;";
                        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            tableNames.Add(reader.GetString(0));
                        }
                    }

                    var result = new List<SqliteTableInfo>(tableNames.Count);
                    foreach (var tableName in tableNames)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var tableInfo = new SqliteTableInfo { Name = tableName };

                        using (var cmd = connection.CreateCommand())
                        {
                            cmd.CommandText = $"PRAGMA table_info({SqliteHelpers.QuoteIdentifier(tableName)});";
                            using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                            while (await reader.ReadAsync(cancellationToken))
                            {
                                tableInfo.Columns.Add(new SqliteColumnInfo
                                {
                                    Name = reader.GetString(1),
                                    Type = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                                    IsNotNull = reader.GetInt32(3) == 1,
                                    IsPrimaryKey = reader.GetInt32(5) > 0,
                                });
                            }
                        }

                        SqliteHelpers.AssignBindingKeys(tableInfo.Columns);
                        result.Add(tableInfo);
                    }

                    return result;
                },
                cancellationToken);

            await Dispatcher.RunOnUiThread(() =>
            {
                Tables.Clear();
                foreach (var tableInfo in tables)
                {
                    Tables.Add(tableInfo);
                }
            });

            TableCountText = string.Format(
                CultureInfo.CurrentCulture,
                ResourceLoaderInstance.ResourceLoader.GetString("Sqlite_Table_Count"),
                tables.Count);

            State = PreviewState.Loaded;
        }

        public async Task LoadTableDataAsync(SqliteTableInfo tableInfo, CancellationToken cancellationToken)
        {
            if (tableInfo.Rows.Count > 0)
            {
                return;
            }

            var (rowCount, rows) = await ExecuteReadOnlyAsync(
                async connection =>
                {
                    long count;
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText = $"SELECT COUNT(*) FROM {SqliteHelpers.QuoteIdentifier(tableInfo.Name)};";
                        count = (long)(await cmd.ExecuteScalarAsync(cancellationToken) ?? 0L);
                    }

                    var fetchedRows = new List<Dictionary<string, string?>>();
                    using (var cmd = connection.CreateCommand())
                    {
                        cmd.CommandText = $"SELECT * FROM {SqliteHelpers.QuoteIdentifier(tableInfo.Name)} LIMIT 200;";
                        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                        while (await reader.ReadAsync(cancellationToken))
                        {
                            var ordinalByName = new Dictionary<string, int>(reader.FieldCount, StringComparer.Ordinal);
                            for (int i = 0; i < reader.FieldCount; i++)
                            {
                                ordinalByName[reader.GetName(i)] = i;
                            }

                            var row = new Dictionary<string, string?>(tableInfo.Columns.Count, StringComparer.Ordinal);
                            foreach (var col in tableInfo.Columns)
                            {
                                if (!ordinalByName.TryGetValue(col.Name, out int i) || reader.IsDBNull(i))
                                {
                                    row[col.BindingKey] = null;
                                }
                                else if (reader.GetFieldType(i) == typeof(byte[]))
                                {
                                    using var blobStream = reader.GetStream(i);
                                    row[col.BindingKey] = string.Format(CultureInfo.CurrentCulture, ResourceLoaderInstance.ResourceLoader.GetString("Sqlite_Blob_Value"), blobStream.Length);
                                }
                                else
                                {
                                    row[col.BindingKey] = reader.GetValue(i)?.ToString();
                                }
                            }

                            fetchedRows.Add(row);
                        }
                    }

                    return (count, fetchedRows);
                },
                cancellationToken);

            tableInfo.RowCount = rowCount;
            tableInfo.Rows.AddRange(rows);
        }

        public async Task CopyAsync()
        {
            await Dispatcher.RunOnUiThread(async () =>
            {
                var storageItem = await Item.GetStorageItemAsync();
                ClipboardHelper.SaveToClipboard(storageItem);
            });
        }

        public void Dispose()
        {
            GC.SuppressFinalize(this);
        }

        private static string BuildConnectionString(string path, bool immutable)
        {
            return new SqliteConnectionStringBuilder
            {
                DataSource = immutable
                    ? $"{new Uri(Path.GetFullPath(path)).AbsoluteUri}?immutable=1"
                    : path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 2,
            }.ToString();
        }

        private static bool ShouldFallbackToImmutable(SqliteException ex)
        {
            return ex.SqliteErrorCode is SqliteBusy or SqliteLocked or SqliteReadOnly or SqliteCantOpen or SqliteProtocol;
        }

        // Try standard read-only access first so committed WAL changes are visible.
        // If blocked by an exclusive lock or read-only directory/WAL error, fall back
        // to an immutable snapshot (which skips locking and ignores uncheckpointed -wal frames).
        private async Task<T> ExecuteReadOnlyAsync<T>(Func<SqliteConnection, Task<T>> operation, CancellationToken cancellationToken)
        {
            try
            {
                using var connection = new SqliteConnection(BuildConnectionString(Item.Path, immutable: false));
                await connection.OpenAsync(cancellationToken);
                return await operation(connection);
            }
            catch (SqliteException ex) when (!cancellationToken.IsCancellationRequested && ShouldFallbackToImmutable(ex))
            {
                using var connection = new SqliteConnection(BuildConnectionString(Item.Path, immutable: true));
                await connection.OpenAsync(cancellationToken);
                return await operation(connection);
            }
        }
    }
}
