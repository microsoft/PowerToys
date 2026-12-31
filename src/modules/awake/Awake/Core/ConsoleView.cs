// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using Awake.Core.Models;
using Awake.Core.Native;
using Awake.Properties;

using Microsoft.PowerToys.Settings.UI.Library;

using static Awake.Core.Native.Constants;

namespace Awake.Core;

/// <summary>
/// What an Awake that runs on its own shows in a console: how things stand, and the choices of the tray menu.
/// </summary>
internal static unsafe class ConsoleView
{
    // The frame is as wide as the window Awake opens, or narrower in a smaller one.
    private const int Width = 80;

    private const string Accent = "\e[36m";
    private const string Dim = "\e[90m";
    private const string Plain = "\e[m";

    // Takes the invisible cursor along. Screen readers say what is on its line.
    private const string Highlight = "\e[s\e[30;46m";

    // One of the choices, or of their further choices.
    private static TrayCommands _selected;

    // What is on the screen, in a window of this size.
    private static string[] _lines = [];
    private static (int Width, int Height) _size;

    private static string _typed = string.Empty;
    private static Action? _leaveTerminal;

    internal static bool IsOpen { get; private set; }

    /// <summary>
    /// Opens in the terminal Awake is attached to, or in a window of its own.
    /// </summary>
    internal static void Open(bool inTerminal)
    {
        if (!inTerminal && !Bridge.AllocConsole())
        {
            return;
        }

        StopOnConsoleControl();

        nint input = UseForConsole("CONIN$", STD_INPUT_HANDLE);
        nint output = UseForConsole("CONOUT$", STD_OUTPUT_HANDLE);

        if (inTerminal)
        {
            string title = Console.Title;
            Bridge.GetConsoleMode(input, out uint inputMode);
            Bridge.GetConsoleMode(output, out uint outputMode);

            _leaveTerminal = () =>
            {
                Console.Write("\e[?7h\e[?25h\e[?1049l");
                Console.Title = title;
                Bridge.SetConsoleMode(input, inputMode);
                Bridge.SetConsoleMode(output, outputMode);
            };
        }

        // Selecting text with the mouse would bring Awake to a halt until the selection is gone.
        Bridge.SetConsoleMode(input, ENABLE_PROCESSED_INPUT | ENABLE_WINDOW_INPUT | ENABLE_EXTENDED_FLAGS);
        Bridge.SetConsoleMode(output, ENABLE_PROCESSED_OUTPUT | ENABLE_VIRTUAL_TERMINAL_PROCESSING);

        // Unlike UTF-8, this leaves the code page of the terminal alone.
        Console.OutputEncoding = Encoding.Unicode;

        if (!inTerminal)
        {
            // A window as large as it has to be.
            Console.Write($"\e[8;{GetLines(Width).Count + 1};{Width}t");
        }

        // A screen of its own, without a cursor, that cuts off lines that are too long.
        Console.Write("\e[?1049h\e[?25l\e[?7l");

        IsOpen = true;
        SelectCurrentMode();
        Manager.Tick();
        MessageLoop.WaitFor(input, OnInput);
    }

    /// <summary>
    /// Leaves the terminal the way it was.
    /// </summary>
    internal static void Close() => _leaveTerminal?.Invoke();

    /// <summary>
    /// Ends Awake on Ctrl+C, or when the console is closed.
    /// </summary>
    internal static void StopOnConsoleControl() => Bridge.SetConsoleCtrlHandler(&OnConsoleControl, true);

    internal static void Draw()
    {
        try
        {
            // For the taskbar.
            Console.Title = $"{Manager.State} - {Constants.FullAppName}";

            // A small window lacks the last lines.
            (int Width, int Height) size = (Console.WindowWidth, Console.WindowHeight);
            string[] lines = [.. GetLines(size.Width).Take(size.Height).Select((line, index) => $"\e[{index + 1}H{line}\e[K")];

            // Screen readers say whatever is written, so this leaves out what is there already. Another size or number of lines needs all of it again.
            Console.Write(string.Concat(size == _size && lines.Length == _lines.Length ? lines.Except(_lines) : lines.Prepend("\e[2J")) + $"\e[u{Plain}");
            (_lines, _size) = (lines, size);
        }
        catch (IOException)
        {
            // The console has ended. Awake goes on without it.
            IsOpen = false;
        }
    }

    private static List<string> GetLines(int windowWidth)
    {
        // The column of the right side. A window too narrow for the frame cuts it off.
        int width = Math.Max(windowWidth, 40);
        int right = Math.Min(width, Width) - 2;

        List<string> lines =
        [
            string.Empty,
            FormatEdge('╭', '╮') + $"\e[5G {Constants.Title} \e[{right + 1}G",
            FormatRow(string.Empty),
            FormatRow($"\e[1m  {Shorten(Manager.State, right - 7)}"),
            FormatRow(FormatRemainingShare(right - 8)),
            FormatRow(string.Empty),
        ];

        foreach (Choice[] group in Manager.Choices)
        {
            // Where the further choices begin.
            int middle = Math.Max(20, right - 7 - group.SelectMany(choice => choice.Choices).Select(value => value.Text.Length).Append(10).Max());

            lines.Add(FormatEdge('├', '┤'));
            lines.AddRange(group.Select(choice => FormatRow(Format(choice, middle))));
        }

        lines.AddRange([FormatEdge('├', '┤'), FormatRow(FormatTyped()), FormatEdge('╰', '╯'), $"     {Dim}{Shorten(Resources.AWAKE_CONSOLE_HINT, width - 6)}{Plain}"]);
        return lines;

        string FormatEdge(char start, char end) => $"  {Dim}{start}{new string('─', right - 4)}{end}{Plain}";

        // Its right side cuts off what is too long.
        string FormatRow(string text) => $"  {Dim}│{Plain}{text}{MoveTo(right)}{Plain}{Dim}│{Plain}";

        string Format(Choice choice, int middle)
        {
            Choice value = GetValue(choice);
            bool isSelected = _typed.Length == 0 && value.Command == _selected;
            string style = !choice.IsEnabled ? Dim : isSelected ? Highlight : Plain;

            char mark = (choice.IsChecked, choice.IsSwitch) switch
            {
                (true, true) => '■',
                (false, true) => '□',
                (true, false) => '●',
                (false, false) => '○',
                _ => ' ',
            };

            bool hasChoices = choice.Choices.Length > 0;
            string label = Shorten(choice.Text, (hasChoices ? middle : right - 1) - 8);
            string text = $"{(style == Plain && choice.IsChecked == true ? Accent : style)}  {mark}{style} {label}";

            if (hasChoices)
            {
                string valueText = value.Command == choice.Command ? FormatCurrentValue() : value.Text;
                text += isSelected ? $"{MoveTo(middle)} ‹ {valueText}{MoveTo(right - 3)}›" : $"{MoveTo(middle)}   {valueText}";
            }

            return text;
        }
    }

    private static string Shorten(string text, int length) => text.Length > length ? $"{text[..(length - 1)]}…" : text;

    // Leaves nothing of an earlier picture between here and there.
    private static string MoveTo(int column) => $"\e[K\e[{column}G";

    // Awake may have the input and output of the program that started it, such as a file.
    private static nint UseForConsole(string name, int standardHandle)
    {
        nint handle = Bridge.CreateFileW(name, GENERIC_READ | GENERIC_WRITE, FileShare.ReadWrite, 0, FileMode.Open, 0, 0);
        Bridge.SetStdHandle(standardHandle, handle);
        return handle;
    }

    private static string FormatRemainingShare(int width)
    {
        if (Manager.RemainingShare is not double share)
        {
            return string.Empty;
        }

        int filled = (int)Math.Ceiling(Math.Clamp(share, 0, 1) * width);
        return $"{Accent}  {new string('━', filled)}{Dim}{new string('━', width - filled)}";
    }

    // The line for a time, and what Awake makes of it.
    private static string FormatTyped()
    {
        string examples = $"45m, 1h30m, {new TimeOnly(18, 30):t}";

        return _typed.Length == 0
            ? $"{Dim}  › {Resources.AWAKE_CONSOLE_TYPE} {examples}"
            : $"{Highlight}  › {_typed}\e[s_{MoveTo(32)} {(ParseTyped() is var (_, _, end) ? Manager.FormatEnd(end) : examples)}";
    }

    private static string FormatCurrentValue() => Manager.Settings switch
    {
        { Mode: AwakeMode.EXPIRABLE } settings => $"{settings.ExpirationDateTime.LocalDateTime:t}",
        { IntervalHours: 0 } settings => $"{settings.IntervalMinutes}m",
        { IntervalMinutes: 0 } settings => $"{settings.IntervalHours}h",
        var settings => $"{settings.IntervalHours}h{settings.IntervalMinutes}m",
    };

    // What a row stands for: the selected one of its further choices, the current one or the first. It is the choice itself
    // when there are none, or when the current value is another one.
    private static Choice GetValue(Choice choice) =>
        choice.Choices.Append(choice).MaxBy(value => (value.Command == _selected, value.IsChecked == true));

    // The mode, its value for the command, and the end.
    private static (TrayCommands Mode, long Value, DateTimeOffset End)? ParseTyped()
    {
        DateTimeOffset now = DateTimeOffset.Now;

        if (CommandLine.TryParseDuration(_typed, out uint seconds))
        {
            return (TrayCommands.TC_MODE_TIMED, seconds, now.AddSeconds(seconds));
        }

        return CommandLine.TryParseEnd(_typed, now, out DateTimeOffset end) && end > now
            ? (TrayCommands.TC_MODE_EXPIRABLE, end.ToUnixTimeSeconds(), end)
            : null;
    }

    private static void OnInput()
    {
        while (Console.KeyAvailable)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);

            if (!Type(key))
            {
                Pick(key.Key);
            }
        }

        // Also when the window has another size now.
        Draw();
    }

    // Takes the keys that belong to the line for a time.
    private static bool Type(ConsoleKeyInfo key)
    {
        switch (key.Key)
        {
            case ConsoleKey.Enter when _typed.Length > 0:
                if (ParseTyped() is var (mode, value, _))
                {
                    _typed = string.Empty;
                    Manager.OnTrayCommand(mode, value);
                    SelectCurrentMode();
                }

                return true;

            case ConsoleKey.Backspace when _typed.Length > 0:
                _typed = _typed[..^1];
                return true;

            case ConsoleKey.Spacebar when _typed.Length == 0:
                return false;

            case var _ when !char.IsControl(key.KeyChar):
                _typed += key.KeyChar;
                return true;

            default:
                _typed = string.Empty;
                return false;
        }
    }

    private static void Pick(ConsoleKey key)
    {
        Choice[] rows = [.. Manager.Choices.SelectMany(group => group).Where(choice => choice.IsEnabled)];
        int row = Array.FindIndex(rows, choice => GetValue(choice).Command == _selected);
        Choice[] values = row < 0 ? [] : rows[row].Choices;

        switch (key)
        {
            case ConsoleKey.UpArrow or ConsoleKey.DownArrow:
                _selected = GetValue(Step(rows, row, isBack: key == ConsoleKey.UpArrow)).Command;
                break;

            case ConsoleKey.LeftArrow or ConsoleKey.RightArrow when values.Length > 0:
                _selected = Step(values, Array.FindIndex(values, value => value.Command == _selected), isBack: key == ConsoleKey.LeftArrow).Command;
                break;

            case ConsoleKey.Enter or ConsoleKey.Spacebar when row >= 0 && (values.Length == 0 || _selected != rows[row].Command):
                Manager.OnTrayCommand(_selected);
                break;
        }

        static Choice Step(Choice[] choices, int index, bool isBack) =>
            choices[(isBack ? Math.Max(index, 0) + choices.Length - 1 : index + 1) % choices.Length];
    }

    private static void SelectCurrentMode()
    {
        // There is no row for an app that keeps the computer awake. The last one turns Awake off.
        Choice[] modes = Manager.Choices[0];
        _selected = default;
        _selected = GetValue(modes.FirstOrDefault(choice => choice.IsChecked == true, modes[^1])).Command;
    }

    // Windows ends Awake when this returns, so it leaves that to the main thread.
    [UnmanagedCallersOnly]
    private static int OnConsoleControl(uint controlType)
    {
        Bridge.PostMessageW(MessageLoop.Window, WM_CLOSE, 0, 0);
        Thread.Sleep(Timeout.Infinite);
        return 1;
    }
}
