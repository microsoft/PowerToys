// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.PowerToys.Settings.UI.Views;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Windows.Devices.Geolocation;

namespace Microsoft.PowerToys.Settings.UI.UnitTests
{
    [TestClass]
    public sealed class LightSwitchLocationDialogTests
    {
        private const int EAsyncOperationNotStarted = unchecked((int)0x80000019);

        private static readonly string[] ExpectedDialogEvents = new[] { "prepare", "show", "closed" };

        [TestMethod]
        [DataRow(false, true, false)]
        [DataRow(true, false, false)]
        [DataRow(true, true, true)]
        public async Task TryOpenRejectsWhenPageIsNotReadyAsync(bool isLoaded, bool hasXamlRoot, bool isDisposed)
        {
            var controller = new LightSwitchPage.LocationDialogController();
            int prepareCount = 0;
            int showCount = 0;
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task ShowDialogAsync()
            {
                showCount++;
                return Task.CompletedTask;
            }

            bool opened = await controller.TryOpenAsync(
                isLoaded: isLoaded,
                hasXamlRoot: hasXamlRoot,
                isDisposed: isDisposed,
                prepareDialog: () => prepareCount++,
                showDialogAsync: ShowDialogAsync,
                onDialogClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsFalse(opened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(0, prepareCount);
            Assert.AreEqual(0, showCount);
            Assert.AreEqual(0, closedCount);
            Assert.IsEmpty(loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryOpenRejectsConcurrentReEntrantInvocationAndAllowsReopenAfterCloseAsync()
        {
            var controller = new LightSwitchPage.LocationDialogController();
            var firstDialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int prepareCount = 0;
            int showCount = 0;
            int closedCount = 0;

            Task ShowFirstDialogAsync()
            {
                showCount++;
                return firstDialogCompletion.Task;
            }

            Task ShowSubsequentDialogAsync()
            {
                showCount++;
                return Task.CompletedTask;
            }

            var firstOpenTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => prepareCount++,
                showDialogAsync: ShowFirstDialogAsync,
                onDialogClosed: () => closedCount++);

            Assert.IsTrue(controller.IsDialogOpen);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual(0, closedCount);

            bool secondOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => prepareCount++,
                showDialogAsync: ShowSubsequentDialogAsync,
                onDialogClosed: () => closedCount++);

            Assert.IsFalse(secondOpened);
            Assert.IsTrue(controller.IsDialogOpen);
            Assert.AreEqual(1, prepareCount);
            Assert.AreEqual(1, showCount);
            Assert.AreEqual(0, closedCount);

            firstDialogCompletion.SetResult();
            bool firstOpened = await firstOpenTask;

            Assert.IsTrue(firstOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(1, closedCount);

            bool thirdOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => prepareCount++,
                showDialogAsync: ShowSubsequentDialogAsync,
                onDialogClosed: () => closedCount++);

            Assert.IsTrue(thirdOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(2, prepareCount);
            Assert.AreEqual(2, showCount);
            Assert.AreEqual(2, closedCount);
        }

        [TestMethod]
        public async Task TryOpenCatchesComExceptionAndRecoversForSubsequentOpenAsync()
        {
            var controller = new LightSwitchPage.LocationDialogController();
            int closedCount = 0;
            var loggedErrors = new List<(string Message, Exception Exception)>();

            Task ThrowComExceptionAsync()
            {
                return Task.FromException(CreateComException("A method was called at an unexpected time.", EAsyncOperationNotStarted));
            }

            bool firstOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => { },
                showDialogAsync: ThrowComExceptionAsync,
                onDialogClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsFalse(firstOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(1, closedCount);
            Assert.HasCount(1, loggedErrors);
            Assert.IsInstanceOfType<COMException>(loggedErrors[0].Exception);
            Assert.AreEqual(EAsyncOperationNotStarted, loggedErrors[0].Exception.HResult);

            bool secondOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => { },
                showDialogAsync: () => Task.CompletedTask,
                onDialogClosed: () => closedCount++,
                logError: (message, ex) => loggedErrors.Add((message, ex)));

            Assert.IsTrue(secondOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(2, closedCount);
            Assert.HasCount(1, loggedErrors);
        }

        [TestMethod]
        public async Task TryOpenPreparesAndShowsImmediatelyAndInvokesOnDialogClosedOnNormalCloseAndExceptionAsync()
        {
            var controller = new LightSwitchPage.LocationDialogController();
            var events = new List<string>();

            Task ShowNormalAsync()
            {
                events.Add("show");
                return Task.CompletedTask;
            }

            bool normalOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => events.Add("prepare"),
                showDialogAsync: ShowNormalAsync,
                onDialogClosed: () => events.Add("closed"));

            Assert.IsTrue(normalOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            CollectionAssert.AreEqual(ExpectedDialogEvents, events);

            events.Clear();
            var loggedErrors = new List<Exception>();

            Task ThrowInvalidOperationAsync()
            {
                events.Add("show");
                return Task.FromException(new InvalidOperationException("Dialog open failed."));
            }

            bool failedOpened = await controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => events.Add("prepare"),
                showDialogAsync: ThrowInvalidOperationAsync,
                onDialogClosed: () => events.Add("closed"),
                logError: (_, ex) => loggedErrors.Add(ex));

            Assert.IsFalse(failedOpened);
            Assert.IsFalse(controller.IsDialogOpen);
            CollectionAssert.AreEqual(ExpectedDialogEvents, events);
            Assert.HasCount(1, loggedErrors);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryHideOpenDialogSkipsWhenClosedAndHidesWhenOpenAsync()
        {
            var controller = new LightSwitchPage.LocationDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int hideCount = 0;
            int closedCount = 0;
            var warnings = new List<string>();

            Assert.IsFalse(controller.IsDialogOpen);

            bool hiddenBeforeOpen = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () => hideCount++,
                logWarning: warnings.Add);

            Assert.IsFalse(hiddenBeforeOpen);
            Assert.AreEqual(0, hideCount);
            Assert.IsEmpty(warnings);

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => { },
                showDialogAsync: () => dialogCompletion.Task,
                onDialogClosed: () => closedCount++);

            Assert.IsTrue(controller.IsDialogOpen);

            bool hiddenWhileOpen = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () =>
                {
                    hideCount++;
                    dialogCompletion.TrySetResult();
                },
                logWarning: warnings.Add);

            Assert.IsTrue(hiddenWhileOpen);
            Assert.AreEqual(1, hideCount);
            Assert.IsEmpty(warnings);

            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(1, closedCount);

            bool hiddenAfterClose = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () => hideCount++,
                logWarning: warnings.Add);

            Assert.IsFalse(hiddenAfterClose);
            Assert.AreEqual(1, hideCount);
            Assert.IsEmpty(warnings);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryHideOpenDialogSkipsWhenXamlRootIsUnavailableAsync()
        {
            var controller = new LightSwitchPage.LocationDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int hideCount = 0;
            int closedCount = 0;
            var warnings = new List<string>();

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => { },
                showDialogAsync: () => dialogCompletion.Task,
                onDialogClosed: () => closedCount++);

            Assert.IsTrue(controller.IsDialogOpen);

            bool hidden = controller.TryHideOpenDialog(
                hasXamlRoot: false,
                hideDialog: () => hideCount++,
                logWarning: warnings.Add);

            Assert.IsFalse(hidden);
            Assert.AreEqual(0, hideCount);
            Assert.IsTrue(controller.IsDialogOpen);
            Assert.IsEmpty(warnings);

            dialogCompletion.SetResult();
            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(1, closedCount);
        }

        [TestMethod]
        public void TryHideOpenDialogThrowsWhenHideCallbackIsNull()
        {
            var controller = new LightSwitchPage.LocationDialogController();

            var exception = Assert.ThrowsExactly<ArgumentNullException>(() =>
                controller.TryHideOpenDialog(true, null));

            Assert.AreEqual("hideDialog", exception.ParamName);
            Assert.IsFalse(controller.IsDialogOpen);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task TryHideOpenDialogCatchesAndLogsWarningWhenHideThrowsAsync()
        {
            var controller = new LightSwitchPage.LocationDialogController();
            var dialogCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int hideCount = 0;
            int closedCount = 0;
            var warnings = new List<string>();

            Assert.IsFalse(controller.IsDialogOpen);

            var openTask = controller.TryOpenAsync(
                isLoaded: true,
                hasXamlRoot: true,
                isDisposed: false,
                prepareDialog: () => { },
                showDialogAsync: () => dialogCompletion.Task,
                onDialogClosed: () => closedCount++);

            Assert.IsTrue(controller.IsDialogOpen);

            bool hidden = controller.TryHideOpenDialog(
                hasXamlRoot: true,
                hideDialog: () =>
                {
                    hideCount++;
                    throw CreateComException("Hide failed.", EAsyncOperationNotStarted);
                },
                logWarning: warnings.Add);

            Assert.IsFalse(hidden);
            Assert.AreEqual(1, hideCount);
            Assert.IsTrue(controller.IsDialogOpen);
            Assert.HasCount(1, warnings);
            StringAssert.Contains(warnings[0], "Hide failed.");

            dialogCompletion.SetResult();
            bool opened = await openTask;

            Assert.IsTrue(opened);
            Assert.IsFalse(controller.IsDialogOpen);
            Assert.AreEqual(1, closedCount);
        }

        [TestMethod]
        public async Task DetectGeoLocationReturnsRoundedCoordinatesWhenAllowedAsync()
        {
            var result = await LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(GeolocationAccessStatus.Allowed),
                getPositionAsync: _ => Task.FromResult((47.6062, -122.3321)),
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: CancellationToken.None);

            Assert.IsTrue(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.None, result.ErrorKind);
            Assert.AreEqual(48, result.Latitude);
            Assert.AreEqual(-122, result.Longitude);
        }

        [TestMethod]
        [DataRow(GeolocationAccessStatus.Denied)]
        [DataRow(GeolocationAccessStatus.Unspecified)]
        public async Task DetectGeoLocationReturnsUnavailableWithoutQueryingPositionWhenAccessNotAllowedAsync(GeolocationAccessStatus accessStatus)
        {
            bool getPositionCalled = false;
            var warnings = new List<string>();

            var result = await LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(accessStatus),
                getPositionAsync: _ =>
                {
                    getPositionCalled = true;
                    return Task.FromResult((0d, 0d));
                },
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: CancellationToken.None,
                logWarning: warnings.Add);

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.Unavailable, result.ErrorKind);
            Assert.IsFalse(getPositionCalled);
            Assert.HasCount(1, warnings);
        }

        [TestMethod]
        public async Task DetectGeoLocationReturnsUnavailableWithoutQueryingPositionWhenRequestAccessThrowsAsync()
        {
            var exceptions = new Exception[]
            {
                CreateComException("Access request failed.", EAsyncOperationNotStarted),
                new UnauthorizedAccessException("Location access denied."),
            };

            foreach (var exception in exceptions)
            {
                bool getPositionCalled = false;
                var warnings = new List<string>();

                var result = await LightSwitchPage.DetectGeoLocationAsync(
                    requestAccessAsync: () => Task.FromException<GeolocationAccessStatus>(exception),
                    getPositionAsync: _ =>
                    {
                        getPositionCalled = true;
                        return Task.FromResult((0d, 0d));
                    },
                    timeout: TimeSpan.FromSeconds(5),
                    cancellationToken: CancellationToken.None,
                    logWarning: warnings.Add);

                Assert.IsFalse(result.Succeeded);
                Assert.IsFalse(result.Cancelled);
                Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.Unavailable, result.ErrorKind);
                Assert.IsFalse(getPositionCalled);
                Assert.HasCount(1, warnings);
            }
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task DetectGeoLocationReturnsTimeoutWhenGetPositionExceedsTimeoutAsync()
        {
            static async Task<(double Latitude, double Longitude)> SlowPositionAsync(CancellationToken token)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), token);
                return (47.6, -122.3);
            }

            var result = await LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(GeolocationAccessStatus.Allowed),
                getPositionAsync: SlowPositionAsync,
                timeout: TimeSpan.FromMilliseconds(50),
                cancellationToken: CancellationToken.None);

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.Timeout, result.ErrorKind);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task DetectGeoLocationReturnsCancelledWhenCancelledDuringRequestAccessAsync()
        {
            using var cts = new CancellationTokenSource();
            var accessCompletion = new TaskCompletionSource<GeolocationAccessStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool getPositionCalled = false;

            var detectTask = LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => accessCompletion.Task,
                getPositionAsync: _ =>
                {
                    getPositionCalled = true;
                    return Task.FromResult((47.6, -122.3));
                },
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: cts.Token);

            await cts.CancelAsync();
            accessCompletion.SetResult(GeolocationAccessStatus.Allowed);

            var result = await detectTask;

            Assert.IsFalse(result.Succeeded);
            Assert.IsTrue(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.None, result.ErrorKind);
            Assert.IsFalse(getPositionCalled);
        }

        [TestMethod]
        [Timeout(15000)]
        public async Task DetectGeoLocationReturnsCancelledWhenCancelledDuringGetPositionAsync()
        {
            using var cts = new CancellationTokenSource();
            var positionStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<(double Latitude, double Longitude)> WaitingPositionAsync(CancellationToken token)
            {
                positionStarted.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(30), token);
                return (47.6, -122.3);
            }

            var detectTask = LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(GeolocationAccessStatus.Allowed),
                getPositionAsync: WaitingPositionAsync,
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: cts.Token);

            await positionStarted.Task;
            await cts.CancelAsync();

            var result = await detectTask;

            Assert.IsFalse(result.Succeeded);
            Assert.IsTrue(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.None, result.ErrorKind);
        }

        [TestMethod]
        public async Task DetectGeoLocationReturnsUnavailableWhenGetPositionThrowsUnauthorizedAccessAsync()
        {
            var warnings = new List<string>();

            var result = await LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(GeolocationAccessStatus.Allowed),
                getPositionAsync: _ => Task.FromException<(double Latitude, double Longitude)>(new UnauthorizedAccessException("Location access denied.")),
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: CancellationToken.None,
                logWarning: warnings.Add);

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.Unavailable, result.ErrorKind);
            Assert.HasCount(1, warnings);
        }

        [TestMethod]
        public async Task DetectGeoLocationReturnsTimeoutWhenGetPositionThrowsOtherExceptionAsync()
        {
            var infos = new List<string>();

            var result = await LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(GeolocationAccessStatus.Allowed),
                getPositionAsync: _ => Task.FromException<(double Latitude, double Longitude)>(new InvalidOperationException("Location provider failed.")),
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: CancellationToken.None,
                logInfo: infos.Add);

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.Timeout, result.ErrorKind);
            Assert.HasCount(1, infos);
        }

        [TestMethod]
        [DataRow(double.NaN, -122.3321)]
        [DataRow(47.6062, double.NaN)]
        [DataRow(double.PositiveInfinity, -122.3321)]
        [DataRow(double.NegativeInfinity, -122.3321)]
        [DataRow(47.6062, double.PositiveInfinity)]
        [DataRow(47.6062, double.NegativeInfinity)]
        public async Task DetectGeoLocationReturnsTimeoutWhenCoordinatesAreNotFiniteAsync(double latitude, double longitude)
        {
            var infos = new List<string>();

            var result = await LightSwitchPage.DetectGeoLocationAsync(
                requestAccessAsync: () => Task.FromResult(GeolocationAccessStatus.Allowed),
                getPositionAsync: _ => Task.FromResult((latitude, longitude)),
                timeout: TimeSpan.FromSeconds(5),
                cancellationToken: CancellationToken.None,
                logInfo: infos.Add);

            Assert.IsFalse(result.Succeeded);
            Assert.IsFalse(result.Cancelled);
            Assert.AreEqual(LightSwitchPage.GeoLocationErrorKind.Timeout, result.ErrorKind);
            Assert.HasCount(1, infos);
        }

        [SuppressMessage("Usage", "CA2201:Do not raise reserved exception types", Justification = "Tests simulate COM exceptions returned by WinUI ContentDialog and WinRT geolocation APIs.")]
        private static COMException CreateComException(string message, int hresult)
        {
            return new COMException(message, hresult);
        }
    }
}
