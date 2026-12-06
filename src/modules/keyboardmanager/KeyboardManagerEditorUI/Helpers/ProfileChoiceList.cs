// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

namespace KeyboardManagerEditorUI.Helpers
{
    /// <summary>
    /// The choices of the profile box of a keyboard row in the auto-switch dialog: the unassigned
    /// choice first, then one choice per profile. Every row of the dialog shares one list, and the
    /// choice a row selects is always an item of it, so the box never has an empty selection.
    /// </summary>
    public sealed class ProfileChoiceList
    {
        private readonly List<ProfileChoice> _choices;
        private readonly Dictionary<string, ProfileChoice> _choiceByProfileId = new(StringComparer.OrdinalIgnoreCase);

        public ProfileChoiceList(IEnumerable<string> profileIds, string notAssignedLabel)
        {
            NotAssigned = new ProfileChoice(null, notAssignedLabel);
            _choices = new List<ProfileChoice> { NotAssigned };
            foreach (string id in profileIds)
            {
                var choice = new ProfileChoice(id, id);
                _choices.Add(choice);
                _choiceByProfileId.TryAdd(id, choice);
            }
        }

        /// <summary>The choice of a keyboard without a profile. Its id is <see langword="null"/>.</summary>
        public ProfileChoice NotAssigned { get; }

        public IReadOnlyList<ProfileChoice> Choices => _choices;

        /// <summary>
        /// The choice for a saved profile id. Ids are compared without case, like the engine does: an
        /// assignment written as "work" selects the profile listed as "Work". No id, or the id of a
        /// profile that no longer exists, gives <see cref="NotAssigned"/>.
        /// </summary>
        public ProfileChoice Find(string? profileId) =>
            !string.IsNullOrEmpty(profileId) && _choiceByProfileId.TryGetValue(profileId, out ProfileChoice? choice) ? choice : NotAssigned;
    }
}
