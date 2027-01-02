// Isolate the compiled resize settings from GPO initialization and the live runner.
using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.PowerToys.Settings.UI.Library;

internal static class GestureSwitchTests
{
    private static void Main()
    {
        var type = Assembly.LoadFrom("PowerToys.Settings.dll")
            .GetType("Microsoft.PowerToys.Settings.UI.ViewModels.GrabAndMoveViewModel", true);
        var vm = RuntimeHelpers.GetUninitializedObject(type);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var settings = new GrabAndMoveSettings();
        type.GetField("_moduleSettings", flags).SetValue(vm, settings);
        int messages = 0;
        int notifications = 0;
        string payload = null;
        Func<string, int> send = json =>
        {
            payload = json;
            return ++messages;
        };
        type.GetField("<SendConfigMSG>k__BackingField", flags).SetValue(vm, send);
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == "ResizeGestureIndex")
            {
                ++notifications;
            }
        };
        var gesture = type.GetProperty("ResizeGestureIndex");
        int ReadGesture() => (int)gesture.GetValue(vm);
        bool ReadSwitch(string name) => (bool)type.GetProperty(name).GetValue(vm);
        void Set(string name, bool value) => type.GetProperty(name).SetValue(vm, value);

        void SelectGesture(int index, int expected, int expectedMessages)
        {
            bool move = ReadSwitch("OneFingerMove");
            bool resize = ReadSwitch("TwoFingerResize");
            messages = notifications = 0;
            gesture.SetValue(vm, index);
            bool pinch = expected == 1;
            if (ReadGesture() != expected || settings.Properties.SeparatePinch.Value != pinch ||
                ReadSwitch("OneFingerMove") != move || ReadSwitch("TwoFingerResize") != resize ||
                messages != expectedMessages || notifications != expectedMessages)
            {
                throw new InvalidOperationException($"Unexpected response to gesture index {index}");
            }

            if (expectedMessages != 0)
            {
                using var data = JsonDocument.Parse(payload);
                var props = data.RootElement.GetProperty("powertoys").GetProperty("GrabAndMove").GetProperty("properties");
                if (props.GetProperty("separatePinch").GetProperty("value").GetBoolean() != pinch)
                {
                    throw new InvalidOperationException(payload);
                }
            }
        }

        foreach (bool move in new[] { false, true })
        {
            Set("OneFingerMove", move);
            Set("TwoFingerResize", true);
            SelectGesture(1, 1, 1);
            SelectGesture(1, 1, 0);
            SelectGesture(-1, 1, 0);
            SelectGesture(2, 1, 0);

            Set("TwoFingerResize", false);
            if (ReadGesture() != 1 || ReadSwitch("OneFingerMove") != move)
            {
                throw new InvalidOperationException("Disabling resize changed another choice");
            }

            Set("TwoFingerResize", true);
            if (ReadGesture() != 1)
            {
                throw new InvalidOperationException("Re-enabling resize did not restore the selected gesture");
            }

            SelectGesture(0, 0, 1);
        }

        Console.WriteLine("PASS resize gesture selection, notifications, IPC and independent master switches");
    }
}
