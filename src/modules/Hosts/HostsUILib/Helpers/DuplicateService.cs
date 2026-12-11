// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

using HostsUILib.Models;
using HostsUILib.Settings;
using Microsoft.UI.Dispatching;

namespace HostsUILib.Helpers
{
    public partial class DuplicateService : IDuplicateService, IDisposable
    {
        private sealed record EntrySnapshot(Entry Entry, string Address, string[] Hosts, AddressType Type, bool Duplicate);

        private record struct Check(string Address, string[] Hosts, EntrySnapshot[] Entries, bool LoopbackDuplicates, EntrySnapshot EntryToReset = null);

        private readonly IUserSettings _userSettings;
        private readonly Action<Action> _postToUI;
        private readonly ConcurrentQueue<Check> _checkQueue;
        private readonly AutoResetEvent _checkEvent;
        private readonly Thread _queueThread;
        private readonly ConditionalWeakTable<Entry, StrongBox<bool>> _postedDuplicates = new();

        private readonly string[] _loopbackAddresses =
        {
            "0.0.0.0",
            "::",
            "::0",
            "0:0:0:0:0:0:0:0",
            "127.0.0.1",
            "::1",
            "0:0:0:0:0:0:0:1",
        };

        // Only Initialize and CheckDuplicates access the source, on the UI thread. The worker
        // receives copies of both collection membership and the values used by each check.
        private IList<Entry> _sourceEntries;
        private volatile bool _disposed;

        public DuplicateService(IUserSettings userSettings)
            : this(userSettings, CreateDispatcherCallback())
        {
        }

        internal DuplicateService(IUserSettings userSettings, Action<Action> postToUI)
        {
            _userSettings = userSettings;
            _postToUI = postToUI;

            _checkQueue = new ConcurrentQueue<Check>();
            _checkEvent = new AutoResetEvent(false);

            _queueThread = new Thread(ProcessQueue);
            _queueThread.IsBackground = true;
            _queueThread.Start();
        }

        public void Initialize(IList<Entry> entries)
        {
            _sourceEntries = entries;
            var snapshot = CaptureEntries();
            var loopbackDuplicates = _userSettings.LoopbackDuplicates;

            _checkQueue.Clear();

            foreach (var entry in snapshot)
            {
                if (!loopbackDuplicates && _loopbackAddresses.Contains(entry.Address))
                {
                    _checkQueue.Enqueue(new Check(entry.Address, entry.Hosts, snapshot, loopbackDuplicates, entry));
                    continue;
                }

                _checkQueue.Enqueue(new Check(entry.Address, entry.Hosts, snapshot, loopbackDuplicates));
            }

            _checkEvent.Set();
        }

        public void CheckDuplicates(string address, string[] hosts)
        {
            _checkQueue.Enqueue(new Check(address, hosts.ToArray(), CaptureEntries(), _userSettings.LoopbackDuplicates));
            _checkEvent.Set();
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        private EntrySnapshot[] CaptureEntries()
        {
            return _sourceEntries.Select(entry => new EntrySnapshot(entry, entry.Address, entry.SplittedHosts.ToArray(), entry.Type, entry.Duplicate)).ToArray();
        }

        private void ProcessQueue()
        {
            while (true)
            {
                _checkEvent.WaitOne();

                if (_disposed)
                {
                    return;
                }

                while (!_disposed && _checkQueue.TryDequeue(out var check))
                {
                    if (check.EntryToReset is EntrySnapshot entry)
                    {
                        PostDuplicate(entry, false);
                    }
                    else
                    {
                        FindDuplicates(check);
                    }
                }
            }
        }

        private void FindDuplicates(Check check)
        {
            var entries = check.Entries.Where(e =>
                string.Equals(e.Address, check.Address, StringComparison.OrdinalIgnoreCase)
                || check.Hosts.Intersect(e.Hosts, StringComparer.OrdinalIgnoreCase).Any());

            foreach (var entry in entries)
            {
                if (_disposed)
                {
                    return;
                }

                SetDuplicate(entry, check);
            }
        }

        private void SetDuplicate(EntrySnapshot entry, Check check)
        {
            if (!check.LoopbackDuplicates && _loopbackAddresses.Contains(entry.Address))
            {
                PostDuplicate(entry, false);
                return;
            }

            var duplicate = false;

            /*
             * Duplicate are based on the following criteria:
             * Entries with the same type and at least one host in common
             * Entries with the same type and address, except when there is only one entry with less than 9 hosts for that type and address
             */
            if (check.Entries.Any(e => e != entry
                && e.Type == entry.Type
                && entry.Hosts.Intersect(e.Hosts, StringComparer.OrdinalIgnoreCase).Any()))
            {
                duplicate = true;
            }
            else if (check.Entries.Any(e => e != entry
                && e.Type == entry.Type
                && string.Equals(e.Address, entry.Address, StringComparison.OrdinalIgnoreCase)))
            {
                duplicate = entry.Hosts.Length < Consts.MaxHostsCount
                    && check.Entries.Count(e => e.Type == entry.Type
                        && string.Equals(e.Address, entry.Address, StringComparison.OrdinalIgnoreCase)
                        && e.Hosts.Length < Consts.MaxHostsCount) > 1;
            }

            PostDuplicate(entry, duplicate);
        }

        // Most checks leave an entry's state unchanged, so only changes are posted to the UI thread.
        // The last posted value is tracked here because the UI thread may not have applied it yet.
        private void PostDuplicate(EntrySnapshot entry, bool duplicate)
        {
            var posted = _postedDuplicates.GetValue(entry.Entry, _ => new StrongBox<bool>(entry.Duplicate));
            if (posted.Value == duplicate)
            {
                return;
            }

            posted.Value = duplicate;
            _postToUI(() => entry.Entry.Duplicate = duplicate);
        }

        private static Action<Action> CreateDispatcherCallback()
        {
            var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
            return action => dispatcherQueue.TryEnqueue(() => action());
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _disposed = true;
                    _checkEvent.Set();
                    _queueThread.Join();
                    _checkEvent.Dispose();
                }
            }
        }
    }
}
