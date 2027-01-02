// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;

// <summary>
//     Encrypt/decrypt implementation.
// </summary>
// <history>
//     2008 created by Truong Do (ductdo).
//     2009-... modified by Truong Do (TruongDo).
//     2023- Included in PowerToys.
// </history>
namespace MouseWithoutBorders.Core;

internal static class Encryption
{
#pragma warning disable SA1307 // Accessible fields should begin with upper-case letter
    internal static string myKey;
#pragma warning restore SA1307
    private static uint magicNumber;
    private static Random ran = new(); // Used for non encryption related functionality.

    internal static Random Ran
    {
        get => Encryption.ran ??= new Random();
        set => Encryption.ran = value;
    }

    internal static uint MagicNumber
    {
        get => Encryption.magicNumber;
        set => Encryption.magicNumber = value;
    }

    internal static string MyKey
    {
        get => Encryption.myKey;
        set => Encryption.myKey = value;
    }

    private static string KeyDisplayedText(string key)
    {
        string displayedValue = string.Empty;
        int i = 0;

        do
        {
            int length = Math.Min(4, key.Length - i);
            displayedValue += string.Concat(key.AsSpan(i, length), "  ");
            i += 4;
        }
        while (i < key.Length - 1);

        return displayedValue.Trim();
    }

    internal static bool GeneratedKey { get; set; }

    internal static bool KeyCorrupted { get; set; }

    internal static uint Get24BitHash(string st)
    {
        if (string.IsNullOrEmpty(st))
        {
            return 0;
        }

        byte[] bytes = new byte[Package.PACKAGE_SIZE];
        for (int i = 0; i < Package.PACKAGE_SIZE; i++)
        {
            if (i < st.Length)
            {
                bytes[i] = (byte)st[i];
            }
        }

        var hash = SHA512.Create();
        byte[] hashValue = hash.ComputeHash(bytes);

        for (int i = 0; i < 50000; i++)
        {
            hashValue = hash.ComputeHash(hashValue);
        }

        Logger.LogDebug(string.Format(CultureInfo.CurrentCulture, "magic: {0},{1},{2}", hashValue[0], hashValue[1], hashValue[^1]));
        hash.Clear();
        return (uint)((hashValue[0] << 23) + (hashValue[1] << 16) + (hashValue[^1] << 8) + hashValue[2]);
    }

    internal static string CreateDefaultKey()
    {
        return CreateRandomKey();
    }

    private const int PW_LENGTH = 16;

    internal static string CreateRandomKey()
    {
        // Not including characters like "'`O0& since they are confusing to users.
        string[] chars = new[] { "abcdefghjkmnpqrstuvxyz", "ABCDEFGHJKMNPQRSTUVXYZ", "123456789", "~!@#$%^*()_-+=:;<,>.?/\\|[]" };
        char[][] charactersUsedForKey = chars.Select(charset => Enumerable.Range(0, charset.Length - 1).Select(i => charset[i]).ToArray()).ToArray();
        byte[] randomData = new byte[1];
        string key = string.Empty;

        do
        {
            foreach (string set in chars)
            {
                randomData = RandomNumberGenerator.GetBytes(1);
                key += set[randomData[0] % set.Length];

                if (key.Length >= PW_LENGTH)
                {
                    break;
                }
            }
        }
        while (key.Length < PW_LENGTH);

        return key;
    }

    internal static bool IsKeyValid(string key, out string error)
    {
        error = string.IsNullOrEmpty(key) || key.Length < 16 || Class.PairingKeyCodec.IsEncryptedValue(key)
            ? "Key must have at least 16 characters in length (spaces are discarded). Key must be auto generated in one of the machines."
            : null;

        return error == null;
    }
}
