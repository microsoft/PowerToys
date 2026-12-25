// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CmdPal.Common.Services;
using Microsoft.CmdPal.Ext.Shell.Properties;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;

namespace Microsoft.CmdPal.Ext.Shell.Helpers;

internal sealed partial class RunSettingsPage : ContentPage, IDynamicCommandSettings
{
    private readonly Settings _settings;
    private readonly Lock _gate;
    private readonly Action _ensureDiscovery;
    private readonly List<WeakReference<RunDiscoveryStatus>> _statuses = [];

    internal RunDiscoveryState State { get; private set; }

    public IContentPage SettingsPage => this;

    public bool RefreshOnOpen => true;

    internal RunSettingsPage(Settings settings, Lock gate, Action ensureDiscovery)
    {
        Name = Resources.settings_page_name;
        Icon = new IconInfo("\uE713");
        _settings = settings;
        _gate = gate;
        _ensureDiscovery = ensureDiscovery;
    }

    public override IContent[] GetContent()
    {
        _ensureDiscovery();
        lock (_gate)
        {
            if (State == RunDiscoveryState.Complete)
            {
                return [new RunSettingsForm(this, null)];
            }

            var status = new RunDiscoveryStatus(_ensureDiscovery);
            status.Update(State);
            _statuses.RemoveAll(reference => !reference.TryGetTarget(out _));
            _statuses.Add(new(status));
            return [status, new RunSettingsForm(this, status)];
        }
    }

    // The provider serializes state changes with form creation and submission.
    internal void SetState(RunDiscoveryState state)
    {
        State = state;
        foreach (var reference in _statuses)
        {
            if (reference.TryGetTarget(out var status))
            {
                status.Update(state);
            }
        }

        if (state == RunDiscoveryState.Complete)
        {
            _statuses.Clear();
        }
    }

    // Replacing an Adaptive Card discards edits. Snapshot its choices on open and only
    // refresh the submitted form on Save, even if discovery finishes in the meantime.
    private sealed partial class RunSettingsForm : FormContent
    {
        private readonly RunSettingsPage _page;
        private readonly RunDiscoveryStatus? _status;
        private readonly SettingsForm _form;

        internal RunSettingsForm(RunSettingsPage page, RunDiscoveryStatus? status)
        {
            _page = page;
            _status = status;
            _form = (SettingsForm)page._settings.ToContent()[0];
            TemplateJson = _form.TemplateJson;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            lock (_page._gate)
            {
                var result = _form.SubmitForm(inputs, data);
                TemplateJson = ((SettingsForm)_page._settings.ToContent()[0]).TemplateJson;
                if (_page.State == RunDiscoveryState.Complete)
                {
                    _status?.Update(_page.State, saved: true);
                }

                return result;
            }
        }
    }
}
