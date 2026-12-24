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
            return [new RunSettingsForm(_settings, _gate)];
        }
    }

    // Replacing an Adaptive Card discards edits. Snapshot its choices on open and only
    // refresh the submitted form on Save, even if discovery finishes in the meantime.
    private sealed partial class RunSettingsForm : FormContent
    {
        private readonly Settings _settings;
        private readonly Lock _gate;
        private readonly SettingsForm _form;

        internal RunSettingsForm(Settings settings, Lock gate)
        {
            _settings = settings;
            _gate = gate;
            _form = (SettingsForm)settings.ToContent()[0];
            TemplateJson = _form.TemplateJson;
        }

        public override ICommandResult SubmitForm(string inputs, string data)
        {
            lock (_gate)
            {
                var result = _form.SubmitForm(inputs, data);
                TemplateJson = ((SettingsForm)_settings.ToContent()[0]).TemplateJson;
                return result;
            }
        }
    }
}
