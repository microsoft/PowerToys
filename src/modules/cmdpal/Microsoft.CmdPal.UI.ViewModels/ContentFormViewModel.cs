// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using AdaptiveCards.ObjectModel.WinUI3;
using AdaptiveCards.Templating;
using CommunityToolkit.Mvvm.Messaging;
using ManagedCommon;
using Microsoft.CmdPal.UI.ViewModels;
using Microsoft.CmdPal.UI.ViewModels.Messages;
using Microsoft.CmdPal.UI.ViewModels.Models;
using Microsoft.CommandPalette.Extensions;
using Windows.Data.Json;

namespace Microsoft.CmdPal.UI.ViewModels;

public partial class ContentFormViewModel(IFormContent form, WeakReference<IPageContext> context)
    : ContentViewModel(context)
{
    private readonly ExtensionObject<IFormContent> _formModel = new(form);
    private ExtensionPropertySubscription _modelSubscription;

    // Remember - "observable" properties from the model (via PropChanged)
    // cannot be marked [ObservableProperty]
    public string TemplateJson { get; protected set; } = "{}";

    public string StateJson { get; protected set; } = "{}";

    public string DataJson { get; protected set; } = "{}";

    public AdaptiveCardParseResult? Card { get; private set; }

    private static string Serialize(string? s) =>
        JsonSerializer.Serialize(s, JsonSerializationContext.Default.String);

    private static bool TryBuildCard(
        string templateJson,
        string dataJson,
        out AdaptiveCardParseResult? card,
        out Exception? error)
    {
        card = null;
        error = null;

        try
        {
            var template = new AdaptiveCardTemplate(templateJson);
            var cardJson = template.Expand(dataJson);
            card = AdaptiveCard.FromJsonString(
                cardJson,
                AdaptiveCardParserRegistrations.ElementParsers,
                AdaptiveCardParserRegistrations.ActionParsers);

            foreach (var warning in card.Warnings)
            {
                Logger.LogWarning($"Adaptive Card parse warning ({warning.StatusCode}): {warning.Message}");
            }

            return true;
        }
        catch (Exception ex)
        {
            Logger.LogError("Error building card from template", ex);
            error = ex;
            return false;
        }
    }

    public override void InitializeProperties()
    {
        var model = _formModel.Unsafe;
        if (model is null || _modelSubscription.IsClosed)
        {
            return;
        }

        TemplateJson = model.TemplateJson;
        StateJson = model.StateJson;
        DataJson = model.DataJson;

        RenderCard();

        UpdateProperty(nameof(Card));

        _modelSubscription.TrySubscribe(model, Model_PropChanged);
    }

    private void RenderCard()
    {
        if (TryBuildCard(TemplateJson, DataJson, out var builtCard, out var renderingError))
        {
            Card = builtCard;
            UpdateProperty(nameof(Card));
            return;
        }

        var errorPayload = $$"""
    {
        "error_message": {{Serialize(renderingError!.Message)}},
        "error_stack":   {{Serialize(renderingError.StackTrace)}},
        "inner_exception": {{Serialize(renderingError.InnerException?.Message)}},
        "template_json": {{Serialize(TemplateJson)}},
        "data_json":     {{Serialize(DataJson)}}
    }
    """;

        if (TryBuildCard(ErrorCardJson, errorPayload, out var errorCard, out var _))
        {
            Card = errorCard;
            UpdateProperty(nameof(Card));
            return;
        }
    }

    private void Model_PropChanged(object sender, IPropChangedEventArgs args)
    {
        // The extension may have captured the handler before cleanup.
        if (_modelSubscription.IsClosed)
        {
            return;
        }

        try
        {
            FetchProperty(args.PropertyName);
        }
        catch (Exception ex)
        {
            ShowException(ex);
        }
    }

    protected virtual void FetchProperty(string propertyName)
    {
        var model = this._formModel.Unsafe;
        if (model is null)
        {
            return; // throw?
        }

        switch (propertyName)
        {
            case nameof(DataJson):
                DataJson = model.DataJson;
                RenderCard();
                break;
            case nameof(TemplateJson):
                TemplateJson = model.TemplateJson;
                RenderCard();
                break;
        }

        UpdateProperty(propertyName);
    }

    protected override void UnsafeCleanup()
    {
        base.UnsafeCleanup();
        if (_modelSubscription.Close() && _formModel.Unsafe is { } model)
        {
            ExtensionPropertySubscription.Detach(model, Model_PropChanged);
        }
    }

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(AdaptiveOpenUrlAction))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(AdaptiveSubmitAction))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(AdaptiveExecuteAction))]
    public void HandleSubmit(IAdaptiveActionElement action, JsonObject inputs)
    {
        if (FallbackContext?.CanInvoke == false)
        {
            return;
        }

        if (action is AdaptiveOpenUrlAction openUrlAction)
        {
            IDisposable? openUrlLease = null;
            if (FallbackContext is not null && !FallbackContext.TryAcquireSnapshotLease(out openUrlLease))
            {
                return;
            }

            using (openUrlLease)
            {
                WeakReferenceMessenger.Default.Send<LaunchUriMessage>(new(openUrlAction.Url));
            }

            return;
        }

        if (action is AdaptiveSubmitAction or AdaptiveExecuteAction)
        {
            // Get the data and inputs
            var dataString = (action as AdaptiveSubmitAction)?.DataJson.Stringify() ?? string.Empty;
            var inputString = inputs.Stringify();
            var sourcePage = PageContext.TryGetTarget(out var pageContext) && pageContext is PageViewModel page
                ? page
                : null;

            // The submit runs on a pool thread, so the reference has to outlive this
            // method. The task releases it.
            IDisposable? operationLease = null;
            if (FallbackContext is not null && !FallbackContext.TryAcquireSnapshotLease(out operationLease))
            {
                return;
            }

            _ = Task.Run(() =>
            {
                try
                {
                    if (FallbackContext?.CanInvoke == false)
                    {
                        return;
                    }

                    var model = _formModel.Unsafe!;
                    if (model != null)
                    {
                        var result = model is IFormContent2 form2
                            ? form2.SubmitAction(action.Id, inputString, dataString)
                            : model.SubmitForm(inputString, dataString);
                        var message = new HandleCommandResultMessage(new(result), sourcePage, FallbackContext);
                        WeakReferenceMessenger.Default.Send(message);
                    }
                }
                catch (Exception ex)
                {
                    ShowException(ex);
                }
                finally
                {
                    operationLease?.Dispose();
                }
            });
        }
    }

    private static readonly string ErrorCardJson = """
{
    "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
    "type": "AdaptiveCard",
    "version": "1.5",
    "body": [
        {
            "type": "TextBlock",
            "text": "Error parsing form from extension",
            "wrap": true,
            "style": "heading",
            "size": "ExtraLarge",
            "weight": "Bolder",
            "color": "Attention"
        },
        {
            "type": "TextBlock",
            "wrap": true,
            "text": "${error_message}",
            "color": "Attention"
        },
        {
            "type": "TextBlock",
            "text": "${error_stack}",
            "fontType": "Monospace"
        },
        {
            "type": "TextBlock",
            "wrap": true,
            "text": "Inner exception:"
        },
        {
            "type": "TextBlock",
            "wrap": true,
            "text": "${inner_exception}",
            "color": "Attention"
        }
    ]
}
""";
}
