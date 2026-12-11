// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
        private record struct Check(string Address, string[] Hosts, Entry EntryToReset = null);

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

        private ReadOnlyCollection<Entry> _entries;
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
            _entries = entries.AsReadOnly();

            _checkQueue.Clear();

            foreach (var entry in _entries)
            {
                if (!_userSettings.LoopbackDuplicates && _loopbackAddresses.Contains(entry.Address))
                {
                    _checkQueue.Enqueue(new Check(entry.Address, entry.SplittedHosts, entry));
                    continue;
                }

                _checkQueue.Enqueue(new Check(entry.Address, entry.SplittedHosts));
            }

            _checkEvent.Set();
        }

        public void CheckDuplicates(string address, string[] hosts)
        {
            _checkQueue.Enqueue(new Check(address, hosts));
            _checkEvent.Set();
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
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

                while (_checkQueue.TryDequeue(out var check))
                {
                    if (check.EntryToReset is Entry entry)
                    {
                        PostDuplicate(entry, false);
                    }
                    else
                    {
                        FindDuplicates(check.Address, check.Hosts);
                    }
                }
            }
        }

        private void FindDuplicates(string address, string[] hosts)
        {
            var entries = _entries.Where(e =>
                string.Equals(e.Address, address, StringComparison.OrdinalIgnoreCase)
                || hosts.Intersect(e.SplittedHosts, StringComparer.OrdinalIgnoreCase).Any());

            foreach (var entry in entries)
            {
                SetDuplicate(entry);
            }
        }

        private void SetDuplicate(Entry entry)
        {
            if (!_userSettings.LoopbackDuplicates && _loopbackAddresses.Contains(entry.Address))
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
            if (_entries.Any(e => e != entry
                && e.Type == entry.Type
                && entry.SplittedHosts.Intersect(e.SplittedHosts, StringComparer.OrdinalIgnoreCase).Any()))
            {
                duplicate = true;
            }
            else if (_entries.Any(e => e != entry
                && e.Type == entry.Type
                && string.Equals(e.Address, entry.Address, StringComparison.OrdinalIgnoreCase)))
            {
                duplicate = entry.SplittedHosts.Length < Consts.MaxHostsCount
                    && _entries.Count(e => e.Type == entry.Type
                        && string.Equals(e.Address, entry.Address, StringComparison.OrdinalIgnoreCase)
                        && e.SplittedHosts.Length < Consts.MaxHostsCount) > 1;
            }

            PostDuplicate(entry, duplicate);
        }

        // Most checks leave an entry's state unchanged, so only changes are posted to the UI thread.
        // The last posted value is tracked here because the UI thread may not have applied it yet.
        private void PostDuplicate(Entry entry, bool duplicate)
        {
            var posted = _postedDuplicates.GetValue(entry, e => new StrongBox<bool>(e.Duplicate));
            if (posted.Value == duplicate)
            {
                return;
            }

            posted.Value = duplicate;
            _postToUI(() => entry.Duplicate = duplicate);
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
