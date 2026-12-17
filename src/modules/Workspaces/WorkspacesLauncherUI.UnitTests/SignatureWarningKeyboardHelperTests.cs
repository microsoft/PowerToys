// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WorkspacesLauncherUI.Helpers;

namespace WorkspacesLauncherUI.UnitTests
{
    [TestClass]
    public sealed class SignatureWarningKeyboardHelperTests
    {
        private static readonly Type[] BodyTextBlockChain =
            [typeof(TextBlock), typeof(StackPanel), typeof(ScrollViewer), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] ExpandedDetailsTextBlockChain =
            [typeof(TextBlock), typeof(StackPanel), typeof(ContentPresenter), typeof(Border), typeof(Border), typeof(Grid), typeof(Expander), typeof(StackPanel), typeof(ScrollViewer), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] ScrollViewerChain =
            [typeof(ScrollViewer), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] RootPanelChain =
            [typeof(SignatureWarningRootPanel)];

        private static readonly Type[] StackPanelChain =
            [typeof(StackPanel)];

        private static readonly Type[] DirectButtonChain =
            [typeof(Button), typeof(Grid), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] WrappedButtonTextChain =
            [typeof(TextBlock), typeof(ContentPresenter), typeof(Grid), typeof(Button), typeof(Grid), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] DirectExpanderChain =
            [typeof(Expander), typeof(StackPanel), typeof(ScrollViewer), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] ExpanderHeaderToggleChain =
            [typeof(ToggleButton), typeof(Grid), typeof(Expander), typeof(StackPanel), typeof(ScrollViewer), typeof(SignatureWarningRootPanel)];

        private static readonly Type[] ExpanderHeaderTextChain =
            [typeof(TextBlock), typeof(ContentPresenter), typeof(Grid), typeof(ToggleButton), typeof(Grid), typeof(Expander), typeof(StackPanel)];

        private static readonly Type[] ContentDialogSubtreeChain =
            [typeof(TextBlock), typeof(ContentDialog)];

        [TestMethod]
        public void EnterOnReadOnlyBodyTextBlockTriggersDefaultSkip()
        {
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                BodyTextBlockChain,
                BodyTextBlockChain,
                isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterOnTextBlockInsideExpandedDetailsContentTriggersDefaultSkip()
        {
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                ExpandedDetailsTextBlockChain,
                ExpandedDetailsTextBlockChain,
                isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterOnScrollViewerRootStackPanelOrNullTriggersDefaultSkip()
        {
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(ScrollViewerChain, ScrollViewerChain, isCopyErrorOpen: false));
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(RootPanelChain, RootPanelChain, isCopyErrorOpen: false));
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(StackPanelChain, StackPanelChain, isCopyErrorOpen: false));
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter((Type[])null, (Type[])null, isCopyErrorOpen: false));
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(Array.Empty<Type>(), Array.Empty<Type>(), isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterOnActionButtonOrWrappedButtonTextDoesNotTriggerDefaultSkip()
        {
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(DirectButtonChain, DirectButtonChain, isCopyErrorOpen: false));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(WrappedButtonTextChain, DirectButtonChain, isCopyErrorOpen: false));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(WrappedButtonTextChain, RootPanelChain, isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterOnExpanderOrExpanderToggleButtonHeaderDoesNotTriggerDefaultSkip()
        {
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(DirectExpanderChain, DirectExpanderChain, isCopyErrorOpen: false));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(ExpanderHeaderToggleChain, ExpanderHeaderToggleChain, isCopyErrorOpen: false));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(ExpanderHeaderTextChain, ExpanderHeaderToggleChain, isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterBlockedWhenFocusedElementIsInteractiveEvenIfOriginalSourceIsRoot()
        {
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                RootPanelChain,
                DirectButtonChain,
                isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterBlockedWhenCopyErrorDialogIsOpenOrInContentDialogSubtree()
        {
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                ScrollViewerChain,
                RootPanelChain,
                isCopyErrorOpen: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                ContentDialogSubtreeChain,
                RootPanelChain,
                isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EnterBlockedWhenHandledRepeatModifiedOrWindowClosed()
        {
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(RootPanelChain, RootPanelChain, isCopyErrorOpen: false, isHandled: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(RootPanelChain, RootPanelChain, isCopyErrorOpen: false, isKeyRepeat: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(RootPanelChain, RootPanelChain, isCopyErrorOpen: false, hasModifierKeys: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(RootPanelChain, RootPanelChain, isCopyErrorOpen: false, isDismissedOrClosed: true));
        }

        [DataTestMethod]
        [DataRow(typeof(HyperlinkButton))]
        [DataRow(typeof(CheckBox))]
        [DataRow(typeof(RepeatButton))]
        [DataRow(typeof(TextBox))]
        [DataRow(typeof(RichEditBox))]
        [DataRow(typeof(PasswordBox))]
        [DataRow(typeof(ComboBox))]
        [DataRow(typeof(MenuFlyoutItem))]
        [DataRow(typeof(SplitButton))]
        [DataRow(typeof(Hyperlink))]
        public void EnterBlockedOnOtherInteractiveControlTypes(Type interactiveType)
        {
            Type[] chain = [interactiveType, typeof(SignatureWarningRootPanel)];
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerDefaultSkipOnEnter(
                chain,
                chain,
                isCopyErrorOpen: false));
        }

        [TestMethod]
        public void EscapeRespectsCopyErrorDialogAndWindowGuards()
        {
            Assert.IsTrue(SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(isCopyErrorOpen: false, isDismissedOrClosed: false));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(isCopyErrorOpen: true, isDismissedOrClosed: false));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(isCopyErrorOpen: false, isDismissedOrClosed: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(isCopyErrorOpen: false, isDismissedOrClosed: false, isHandled: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(isCopyErrorOpen: false, isDismissedOrClosed: false, isKeyRepeat: true));
            Assert.IsFalse(SignatureWarningKeyboardHelper.ShouldTriggerSkipOnEscape(isCopyErrorOpen: false, isDismissedOrClosed: false, hasModifierKeys: true));
        }
    }
}
