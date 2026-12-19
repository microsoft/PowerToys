// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Linq;
using KeyboardManagerEditorUI.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace KeyboardManagerEditorUI.UnitTests
{
    /// <summary>
    /// The profile box of a keyboard row is bound to the selected choice itself. A row must
    /// therefore select an item of the list the box shows, also for a keyboard without a profile:
    /// a selection that is not in the list (or none) leaves the box empty.
    /// </summary>
    [TestClass]
    public class ProfileChoiceListTests
    {
        private const string NotAssignedLabel = "(not assigned)";

        private static readonly string[] DefaultAndWork = { "default", "Work" };
        private static readonly string[] DefaultAndLabelName = { "default", NotAssignedLabel };
        private static readonly string[] DefaultOnly = { "default" };
        private static readonly string[] WorkOnly = { "Work" };

        [TestMethod]
        public void Choices_AreTheUnassignedChoiceFirst_ThenTheProfiles()
        {
            var list = new ProfileChoiceList(DefaultAndWork, NotAssignedLabel);

            Assert.AreSame(list.NotAssigned, list.Choices[0]);
            Assert.IsNull(list.NotAssigned.Id);
            Assert.AreEqual(NotAssignedLabel, list.NotAssigned.Display);
            CollectionAssert.AreEqual(DefaultAndWork, list.Choices.Skip(1).Select(c => c.Id).ToArray());
        }

        [TestMethod]
        public void Find_WithoutAProfile_IsTheUnassignedChoiceOfTheList()
        {
            var list = new ProfileChoiceList(DefaultAndWork, NotAssignedLabel);

            Assert.AreSame(list.NotAssigned, list.Find(null));
            Assert.AreSame(list.NotAssigned, list.Find(string.Empty));
        }

        // The saved profile was deleted meanwhile: the row shows "(not assigned)", not an empty box.
        [TestMethod]
        public void Find_ProfileThatNoLongerExists_IsTheUnassignedChoiceOfTheList()
        {
            var list = new ProfileChoiceList(DefaultAndWork, NotAssignedLabel);

            Assert.AreSame(list.NotAssigned, list.Find("Gaming"));
        }

        [TestMethod]
        public void Find_ComparesIdsWithoutCase_AndGivesAnItemOfTheList()
        {
            var list = new ProfileChoiceList(DefaultAndWork, NotAssignedLabel);

            ProfileChoice found = list.Find("work");

            Assert.AreEqual("Work", found.Id);
            Assert.IsTrue(list.Choices.Any(c => ReferenceEquals(c, found)));
        }

        // A profile named like the label is another choice than the unassigned one, and is saved by its id.
        [TestMethod]
        public void Find_ProfileNamedLikeTheUnassignedLabel_IsThatProfile()
        {
            var list = new ProfileChoiceList(DefaultAndLabelName, NotAssignedLabel);

            ProfileChoice found = list.Find(NotAssignedLabel);

            Assert.AreNotSame(list.NotAssigned, found);
            Assert.AreEqual(NotAssignedLabel, found.Id);
            Assert.AreEqual(NotAssignedLabel, new KeyboardAssignmentRow { SelectedProfile = found }.SelectedProfileId);
        }

        [TestMethod]
        public void Row_SelectedProfileId_IsNullForTheUnassignedChoiceAndForNoSelection()
        {
            var list = new ProfileChoiceList(DefaultOnly, NotAssignedLabel);

            Assert.IsNull(new KeyboardAssignmentRow { SelectedProfile = list.NotAssigned }.SelectedProfileId);
            Assert.IsNull(new KeyboardAssignmentRow().SelectedProfileId);
            Assert.AreEqual("default", new KeyboardAssignmentRow { SelectedProfile = list.Find("DEFAULT") }.SelectedProfileId);
        }

        // UI Automation falls back to ToString for the name of an item.
        [TestMethod]
        public void Choice_ToString_IsItsDisplayText()
        {
            var list = new ProfileChoiceList(WorkOnly, NotAssignedLabel);

            Assert.AreEqual(NotAssignedLabel, list.NotAssigned.ToString());
            Assert.AreEqual("Work", list.Find("Work").ToString());
        }
    }
}
