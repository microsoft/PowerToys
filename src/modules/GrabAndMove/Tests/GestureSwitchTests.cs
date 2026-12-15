// Isolate the compiled switch handlers from GPO initialization and the live runner.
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
            if (e.PropertyName == "TwoFingerDrag" || e.PropertyName == "PinchResize")
            {
                ++notifications;
            }
        };
        bool Read(string name) => (bool)type.GetProperty(name).GetValue(vm);
        void Set(string name, bool value) => type.GetProperty(name).SetValue(vm, value);
        foreach (bool move in new[] { false, true })
        {
            Set("OneFingerMove", move);
            Set("TwoFingerResize", true);
            foreach (var toggle in new[] { "PinchResize", "TwoFingerDrag" })
            {
                foreach (bool value in new[] { true, false, true })
                {
                    bool change = Read(toggle) != value;
                    messages = notifications = 0;
                    Set(toggle, value);
                    if (Read(toggle) != value || Read("PinchResize") == Read("TwoFingerDrag") ||
                        Read("OneFingerMove") != move || !Read("TwoFingerResize") ||
                        messages != (change ? 1 : 0) || notifications != 2 * messages)
                    {
                        throw new InvalidOperationException(toggle);
                    }

                    using var data = JsonDocument.Parse(payload);
                    var props = data.RootElement.GetProperty("powertoys").GetProperty("GrabAndMove").GetProperty("properties");
                    if (props.GetProperty("separatePinch").GetProperty("value").GetBoolean() != Read("PinchResize"))
                    {
                        throw new InvalidOperationException(payload);
                    }
                }

                Set("TwoFingerResize", false);
                if (!Read(toggle) || Read("OneFingerMove") != move)
                {
                    throw new InvalidOperationException("Parent switch changed another choice");
                }
                Set("TwoFingerResize", true);
            }
        }
        Console.WriteLine("PASS exclusive toggles, notifications, IPC and independent master switches");
    }
}
