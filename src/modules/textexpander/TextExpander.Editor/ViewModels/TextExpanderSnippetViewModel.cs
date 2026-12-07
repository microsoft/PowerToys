// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using Microsoft.PowerToys.Settings.UI.Library.Helpers;
using Microsoft.PowerToys.TextExpander.Editor.Helpers;

namespace Microsoft.PowerToys.TextExpander.Editor.ViewModels
{
    /// <summary>One row in the snippet list.</summary>
    public sealed class TextExpanderSnippetViewModel : Observable
    {
        private string _summary;
        private TextExpanderRowDescription _description;
        private bool _caseSensitive = true;
        private string _caseVariantAutomationName = string.Empty;

        public TextExpanderSnippetViewModel(int id, string trigger, string replacement)
        {
            Id = id;
            Trigger = trigger;
            Replacement = replacement;
        }

        /// <summary>
        /// Gets or sets what the row shows besides its trigger. Set by the page's view model, which knows the other
        /// triggers and the matching mode.
        /// </summary>
        public TextExpanderRowDescription Description
        {
            get => _description;
            set
            {
                TextExpanderRowDescription previous = _description;
                if (ReferenceEquals(previous, value))
                {
                    return;
                }

                bool kindGlyphChanged = !string.Equals(previous?.KindGlyph, value?.KindGlyph, StringComparison.Ordinal);
                bool leadChanged = !SegmentsEqual(previous?.Lead, value?.Lead);
                bool chipChanged = !SegmentsEqual(previous?.Chip, value?.Chip);
                bool warningChanged = !string.Equals(previous?.Warning, value?.Warning, StringComparison.Ordinal);
                bool hasWarningChanged = (previous?.Warning != null) != (value?.Warning != null);
                bool variableWarningChanged = !string.Equals(previous?.VariableWarning, value?.VariableWarning, StringComparison.Ordinal);
                bool hasVariableWarningChanged = (previous?.VariableWarning != null) != (value?.VariableWarning != null);
                bool automationNameChanged = !string.Equals(previous?.AutomationName, value?.AutomationName, StringComparison.Ordinal);

                if (!kindGlyphChanged && !leadChanged && !chipChanged && !warningChanged
                    && !variableWarningChanged && !automationNameChanged)
                {
                    return;
                }

                _description = value;
                OnPropertyChanged(nameof(Description));
                if (kindGlyphChanged)
                {
                    OnPropertyChanged(nameof(KindGlyph));
                }

                if (leadChanged)
                {
                    OnPropertyChanged(nameof(LeadSegments));
                }

                if (chipChanged)
                {
                    OnPropertyChanged(nameof(ChipSegments));
                }

                if (warningChanged)
                {
                    OnPropertyChanged(nameof(Warning));
                }

                if (hasWarningChanged)
                {
                    OnPropertyChanged(nameof(HasWarning));
                }

                if (variableWarningChanged)
                {
                    OnPropertyChanged(nameof(VariableWarning));
                }

                if (hasVariableWarningChanged)
                {
                    OnPropertyChanged(nameof(HasVariableWarning));
                }

                if (automationNameChanged)
                {
                    OnPropertyChanged(nameof(AutomationName));
                }
            }
        }

        /// <summary>Gets the icon of the chip that shows what the snippet inserts.</summary>
        public string KindGlyph => _description?.KindGlyph ?? TextExpanderRowDescriber.TextGlyph;

        /// <summary>Gets the words before the chip: "inserts", or the questions the snippet asks first, as bubbles.</summary>
        public IReadOnlyList<TextExpanderPreviewSegment> LeadSegments => _description?.Lead ?? Array.Empty<TextExpanderPreviewSegment>();

        /// <summary>Gets what the snippet inserts, as its real lines with bubbles: at most three, then "…".</summary>
        public IReadOnlyList<TextExpanderPreviewSegment> ChipSegments => _description?.Chip ?? Array.Empty<TextExpanderPreviewSegment>();

        /// <summary>Gets why the snippet never expands, or empty.</summary>
        public string Warning => _description?.Warning ?? string.Empty;

        public bool HasWarning => _description?.Warning != null;

        /// <summary>Gets what in the snippet looks like a variable but is typed as written, such as {{Date}}, or empty.</summary>
        public string VariableWarning => _description?.VariableWarning ?? string.Empty;

        public bool HasVariableWarning => _description?.VariableWarning != null;

        /// <summary>Gets what a screen reader says for the row: the trigger, its text, and any warning.</summary>
        public string AutomationName => string.IsNullOrEmpty(_caseVariantAutomationName)
            ? _description?.AutomationName ?? Trigger
            : string.Concat(_description?.AutomationName ?? Trigger, ". ", _caseVariantAutomationName);

        public bool CaseSensitive
        {
            get => _caseSensitive;
            set
            {
                if (_caseSensitive != value)
                {
                    _caseSensitive = value;
                    OnPropertyChanged(nameof(CaseSensitive));
                    OnPropertyChanged(nameof(TriggerDisplay));
                    OnPropertyChanged(nameof(ShowsCaseVariants));
                }
            }
        }

        public string CaseVariantAutomationName
        {
            get => _caseVariantAutomationName;
            set
            {
                value ??= string.Empty;
                if (_caseVariantAutomationName != value)
                {
                    _caseVariantAutomationName = value;
                    OnPropertyChanged(nameof(CaseVariantAutomationName));
                    OnPropertyChanged(nameof(AutomationName));
                }
            }
        }

        public bool ShowsCaseVariants => !CaseSensitive
            && !string.Equals(Trigger.ToLowerInvariant(), Trigger.ToUpperInvariant(), StringComparison.Ordinal);

        public string TriggerDisplay => ShowsCaseVariants
            ? string.Concat(Trigger.ToLowerInvariant(), " / ", Trigger.ToUpperInvariant())
            : Trigger;

        /// <summary>
        /// Gets the stable handle for the underlying entry. Rows are addressed by this, never by trigger, because a
        /// file may contain duplicate triggers.
        /// </summary>
        public int Id { get; }

        public string Trigger { get; }

        public string Replacement { get; }

        /// <summary>
        /// Gets the replacement with \n line breaks, for the search. Cached on first access, because the
        /// search reads it for every row on every keystroke.
        /// </summary>
        public string Summary => _summary ??= SnippetFile.NormaliseNewlines(Replacement ?? string.Empty);

        /// <summary>Gets <see cref="AutomationName"/>, which the list reads as the row's name.</summary>
        public override string ToString() => AutomationName;

        public bool HasChanges(string trigger, string replacement)
            => !string.Equals(Trigger, trigger, StringComparison.Ordinal)
                || !string.Equals(
                    Summary,
                    SnippetFile.NormaliseNewlines(replacement ?? string.Empty),
                    StringComparison.Ordinal);

        private static bool SegmentsEqual(IReadOnlyList<TextExpanderPreviewSegment> first, IReadOnlyList<TextExpanderPreviewSegment> second)
        {
            if (ReferenceEquals(first, second))
            {
                return true;
            }

            if (first == null || second == null || first.Count != second.Count)
            {
                return false;
            }

            for (int i = 0; i < first.Count; i++)
            {
                if (first[i] != second[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
