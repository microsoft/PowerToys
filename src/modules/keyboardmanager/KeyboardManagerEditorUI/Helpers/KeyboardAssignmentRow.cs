// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Collections.Generic;
using System.ComponentModel;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>One row in the auto-switch dialog: a detected keyboard and its assigned profile.</summary>
    public sealed class KeyboardAssignmentRow : INotifyPropertyChanged
    {
        private bool _isTyping;
        private string _displayName = string.Empty;

        public string DisplayName
        {
            get => _displayName;
            set
            {
                if (_displayName != value)
                {
                    _displayName = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                }
            }
        }

        /// <summary>
        /// The name saved with the assignment: the keyboard's own name, or empty when it has none.
        /// <see cref="DisplayName"/> is then a label in the user's language, which is not saved.
        /// </summary>
        public string SavedName { get; set; } = string.Empty;

        public string DevicePath { get; set; } = string.Empty;

        public IReadOnlyList<ProfileChoice> Profiles { get; set; } = new List<ProfileChoice>();

        /// <summary>
        /// The choice shown in the row's ComboBox: one of <see cref="Profiles"/>, the unassigned
        /// choice included. Bound as SelectedItem, not as SelectedValue with a path to the id: a
        /// ComboBox takes a null SelectedValue for "nothing selected", which would leave the box
        /// empty for the unassigned choice (null id). The dialog sets it for every row it builds;
        /// <see langword="null"/> only while the ComboBox has no selection.
        /// </summary>
        public ProfileChoice? SelectedProfile { get; set; }

        /// <summary>
        /// Stable id of the assigned profile, or <see langword="null"/> when unassigned. Not compared
        /// against a localized label.
        /// </summary>
        public string? SelectedProfileId => SelectedProfile?.Id;

        /// <summary>True while this keyboard is the one currently being typed on (for a highlight).</summary>
        public bool IsTyping
        {
            get => _isTyping;
            set
            {
                if (_isTyping != value)
                {
                    _isTyping = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsTyping)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(TypingHelpText)));
                }
            }
        }

        /// <summary>
        /// Localized text saying that this is the keyboard that was typed on; set by the dialog.
        /// </summary>
        public string TypedStatusText { get; set; } = string.Empty;

        /// <summary>
        /// <see cref="TypedStatusText"/> while <see cref="IsTyping"/>, otherwise empty. Bound as the
        /// help text of the row's profile box: the glyph that marks the row is only visible, and a
        /// screen reader reads this instead.
        /// </summary>
        public string TypingHelpText => _isTyping ? TypedStatusText : string.Empty;

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
