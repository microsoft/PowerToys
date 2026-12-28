// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;

using Awake.Core;
using Awake.Core.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Awake.UnitTests;

/// <summary>
/// Awake reads the command lines it is started with nearly every time without the command line
/// library. System.CommandLine still defines what a command line means; these tests hold the
/// quick way against it.
/// </summary>
[TestClass]
public class FastArgumentParserTests
{
    private static readonly string[] OptionNames =
    [
        LaunchOptions.UsePtConfigName,
        LaunchOptions.UsePtConfigAlias,
        LaunchOptions.DisplayOnName,
        LaunchOptions.DisplayOnAlias,
        LaunchOptions.TimeLimitName,
        LaunchOptions.TimeLimitAlias,
        LaunchOptions.PidName,
        LaunchOptions.PidAlias,
        LaunchOptions.ExpireAtName,
        LaunchOptions.ExpireAtAlias,
        LaunchOptions.UseParentPidName,
        LaunchOptions.UseParentPidAlias,
    ];

    private static readonly string[] Values =
    [
        "true", "false", "True", "FALSE", " true",
        "0", "1", "60", "3600", "007", "4294967295", "4294967296", "2147483647", "2147483648", "99999999999",
        "-1", "+1", "1.5", "1e3", "0x10", " 5", "5 ", "\uFF11\uFF12", string.Empty, "abc",
        "2030-01-01", "2030-01-01T10:00:00", "2030-01-01T10:00:00+02:00", "2030-01-01 10:00", "01/02/2030 10:00", "10:00", "tomorrow", "not-a-date",
        "--help", "-h", "-?", "/?", "--version", "--", "@arguments.rsp", "[parse]",
        "--pid=5", "--pid:5", "-t:5", "-p5", "-cd", "-dc", "--unknown", "-x", "--PID", "--Display-On", "extra",
    ];

    private static readonly string[] Switches = ["true", "false", "True", "FALSE"];
    private static readonly string[] TimeLimits = ["0", "1", "60", "1800", "3600", "007", "4294967295"];
    private static readonly string[] ProcessIds = ["1", "4", "4242", "65536", "2147483647"];
    private static readonly string[] Dates = ["2030-01-01", "2030-01-01T10:00:00", "2030-01-01T10:00:00+02:00", "2030-01-01 10:00", "10:00"];

    [TestMethod]
    public void TryParse_WithoutArguments_YieldsTheDefaults()
    {
        Assert.IsTrue(FastArgumentParser.TryParse([], out LaunchOptions options));

        AssertOptions(options, usePtConfig: false, displayOn: false, timeLimit: 0, pid: 0, expireAt: string.Empty, useParentPid: false);
    }

    [TestMethod]
    public void TryParse_UnderstandsTheCommandLineOfTheRunner()
    {
        // What AwakeModuleInterface starts Awake with.
        Assert.IsTrue(FastArgumentParser.TryParse(["--use-pt-config", "--pid", "4242"], out LaunchOptions options));

        AssertOptions(options, usePtConfig: true, displayOn: false, timeLimit: 0, pid: 4242, expireAt: string.Empty, useParentPid: false);
    }

    [TestMethod]
    public void TryParse_UnderstandsEveryOption()
    {
        Assert.IsTrue(FastArgumentParser.TryParse(["--display-on", "--time-limit", "3600", "--use-parent-pid"], out LaunchOptions options));
        AssertOptions(options, usePtConfig: false, displayOn: true, timeLimit: 3600, pid: 0, expireAt: string.Empty, useParentPid: true);

        Assert.IsTrue(FastArgumentParser.TryParse(["--expire-at", "2030-01-01T10:00:00", "--display-on"], out options));
        AssertOptions(options, usePtConfig: false, displayOn: true, timeLimit: 0, pid: 0, expireAt: "2030-01-01T10:00:00", useParentPid: false);

        Assert.IsTrue(FastArgumentParser.TryParse(["-c", "-d", "-t", "60", "-p", "7", "-e", "2030-01-01", "-u"], out options));
        AssertOptions(options, usePtConfig: true, displayOn: true, timeLimit: 60, pid: 7, expireAt: "2030-01-01", useParentPid: true);
    }

    [TestMethod]
    public void TryParse_UnderstandsSwitchesWithAValue()
    {
        Assert.IsTrue(FastArgumentParser.TryParse(["--display-on", "false", "--use-pt-config", "TRUE", "-u", "False"], out LaunchOptions options));

        AssertOptions(options, usePtConfig: true, displayOn: false, timeLimit: 0, pid: 0, expireAt: string.Empty, useParentPid: false);
    }

    [TestMethod]
    public void TryParse_TakesTheLargestNumbers()
    {
        Assert.IsTrue(FastArgumentParser.TryParse(["--time-limit", "4294967295", "--pid", "2147483647"], out LaunchOptions options));

        AssertOptions(options, usePtConfig: false, displayOn: false, timeLimit: uint.MaxValue, pid: int.MaxValue, expireAt: string.Empty, useParentPid: false);
    }

    [TestMethod]
    [DataRow("--help")]
    [DataRow("-h")]
    [DataRow("-?")]
    [DataRow("/?")]
    [DataRow("--version")]
    [DataRow("--display-on --help")]
    [DataRow("--time-limit")]
    [DataRow("--time-limit abc")]
    [DataRow("--time-limit -5")]
    [DataRow("--time-limit +5")]
    [DataRow("--time-limit 1.5")]
    [DataRow("--time-limit 4294967296")]
    [DataRow("--time-limit 60 --time-limit 60")]
    [DataRow("--time-limit=60")]
    [DataRow("--time-limit:60")]
    [DataRow("-t60")]
    [DataRow("--pid")]
    [DataRow("--pid abc")]
    [DataRow("--pid 2147483648")]
    [DataRow("--pid -1")]
    [DataRow("--expire-at")]
    [DataRow("--expire-at not-a-date")]
    [DataRow("--expire-at @arguments.rsp")]
    [DataRow("--expire-at --display-on")]
    [DataRow("--display-on maybe")]
    [DataRow("--display-on --display-on")]
    [DataRow("-d --display-on")]
    [DataRow("-cd")]
    [DataRow("--Display-On")]
    [DataRow("--unknown-option")]
    [DataRow("extra")]
    [DataRow("--use-pt-config extra")]
    [DataRow("--")]
    [DataRow("@arguments.rsp")]
    [DataRow("[parse] --display-on")]
    public void TryParse_LeavesEverythingElseToTheCommandLineLibrary(string commandLine)
    {
        Assert.IsFalse(FastArgumentParser.TryParse(commandLine.Split(' '), out _));
    }

    [TestMethod]
    public void TryParse_LeavesValuesWithSpacesToTheCommandLineLibrary()
    {
        Assert.IsFalse(FastArgumentParser.TryParse(["--time-limit", " 60"], out _));
        Assert.IsFalse(FastArgumentParser.TryParse(["--pid", "7 "], out _));
        Assert.IsFalse(FastArgumentParser.TryParse(["--display-on", " true"], out _));
        Assert.IsFalse(FastArgumentParser.TryParse(["--expire-at", " 2030-01-01"], out _));
        Assert.IsFalse(FastArgumentParser.TryParse(["--time-limit", string.Empty], out _));
        Assert.IsFalse(FastArgumentParser.TryParse([string.Empty], out _));
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    public void TryParse_AgreesWithTheCommandLineLibraryOnEverythingItTakes(int seed)
    {
        const int Rounds = 15000;

        Random random = new(seed);
        int taken = 0;

        for (int round = 0; round < Rounds; round++)
        {
            string[] args = (round % 2) == 0 ? CreatePlausibleArguments(random) : CreateArbitraryArguments(random);

            if (!FastArgumentParser.TryParse(args, out LaunchOptions quick))
            {
                // The command line library has the say, as it always had.
                continue;
            }

            taken++;
            string commandLine = "Command line: \"" + string.Join("\" \"", args) + "\"";

            Assert.IsTrue(CommandLineFallback.TryParse(args, out LaunchOptions expected, out int exitCode), commandLine);
            Assert.AreEqual(0, exitCode, commandLine);

            Assert.AreEqual(expected.UsePtConfig, quick.UsePtConfig, commandLine);
            Assert.AreEqual(expected.DisplayOn, quick.DisplayOn, commandLine);
            Assert.AreEqual(expected.TimeLimit, quick.TimeLimit, commandLine);
            Assert.AreEqual(expected.Pid, quick.Pid, commandLine);
            Assert.AreEqual(expected.ExpireAt, quick.ExpireAt, commandLine);
            Assert.AreEqual(expected.UseParentPid, quick.UseParentPid, commandLine);
        }

        // Enough of them to mean something.
        Assert.IsGreaterThan(Rounds / 5, taken);
    }

    private static void AssertOptions(LaunchOptions options, bool usePtConfig, bool displayOn, uint timeLimit, int pid, string expireAt, bool useParentPid)
    {
        Assert.AreEqual(usePtConfig, options.UsePtConfig);
        Assert.AreEqual(displayOn, options.DisplayOn);
        Assert.AreEqual(timeLimit, options.TimeLimit);
        Assert.AreEqual(pid, options.Pid);
        Assert.AreEqual(expireAt, options.ExpireAt);
        Assert.AreEqual(useParentPid, options.UseParentPid);
    }

    // Options in the form Awake is usually started with, each at most once, now and then with a
    // value that is not quite right.
    private static string[] CreatePlausibleArguments(Random random)
    {
        List<string> args = [];
        int[] order = [0, 1, 2, 3, 4, 5];
        random.Shuffle(order);

        int count = random.Next(0, order.Length + 1);

        for (int i = 0; i < count; i++)
        {
            int option = order[i];
            args.Add(OptionNames[(option * 2) + random.Next(2)]);

            bool odd = random.Next(12) == 0;

            switch (option)
            {
                case 2:
                    args.Add(Pick(random, odd ? Values : TimeLimits));
                    break;

                case 3:
                    args.Add(Pick(random, odd ? Values : ProcessIds));
                    break;

                case 4:
                    args.Add(Pick(random, odd ? Values : Dates));
                    break;

                default:
                    if (random.Next(3) == 0)
                    {
                        args.Add(Pick(random, odd ? Values : Switches));
                    }

                    break;
            }
        }

        return args.ToArray();
    }

    // Anything at all.
    private static string[] CreateArbitraryArguments(Random random)
    {
        string[] args = new string[random.Next(0, 6)];

        for (int i = 0; i < args.Length; i++)
        {
            args[i] = random.Next(5) < 3 ? Pick(random, OptionNames) : Pick(random, Values);
        }

        return args;
    }

    private static string Pick(Random random, string[] choices)
    {
        return choices[random.Next(choices.Length)];
    }
}
