// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.CompilerServices;
using Microsoft.CmdPal.Ext.Shell;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Foundation;
using Windows.Storage.Streams;
using static Microsoft.CommandPalette.Extensions.Toolkit.ShellHelpers;
using DrawingGraphics = System.Drawing.Graphics;
using Point = System.Drawing.Point;

namespace Microsoft.CmdPal.Ext.Run;

internal sealed partial class ShellIconWithBadge : IRandomAccessStreamReference
{
    // Reuse the same stream references across results without retaining old shell catalogs.
    private static readonly ConditionalWeakTable<RunShell, Badges> Cache = new();

    private readonly Lazy<Task<RandomAccessStreamReference>> _icon;

    private ShellIconWithBadge(Lazy<Task<byte[]?>> source, bool admin, Action onFailure)
    {
        _icon = new(() => Task.Run(async () =>
        {
            try
            {
                if (await source.Value.ConfigureAwait(false) is { } bytes)
                {
                    return Render(bytes, admin);
                }
            }
            catch (Exception)
            {
                // A failed thumbnail read or decode should still leave the action identifiable.
            }

            onFailure();
            return Render(null, admin);
        }));
    }

    internal static IconInfo For(RunShell shell, ShellRunAsType runAs, TimeProvider? clock = null)
    {
        // The host caches by stream identity. Replace both references after a failed lookup.
        lock (Cache)
        {
            if (!Cache.TryGetValue(shell, out var badges) || badges.CanRetry)
            {
                badges = new Badges(shell, clock ?? TimeProvider.System);
                Cache.AddOrUpdate(shell, badges);
            }

            return runAs == ShellRunAsType.Administrator ? badges.Admin : badges.User;
        }
    }

    public IAsyncOperation<IRandomAccessStreamWithContentType> OpenReadAsync()
    {
        return OpenStreamAsync().AsAsyncOperation();
    }

    private async Task<IRandomAccessStreamWithContentType> OpenStreamAsync()
    {
        var icon = await _icon.Value.ConfigureAwait(false);
        return await icon.OpenReadAsync();
    }

    private static async Task<byte[]?> LoadIconAsync(string[] paths)
    {
        foreach (var path in paths)
        {
            using var thumbnail = await ThumbnailHelper.GetThumbnail(path).ConfigureAwait(false);
            if (thumbnail is not null)
            {
                using var input = thumbnail.AsStreamForRead();
                using var buffer = new MemoryStream();
                await input.CopyToAsync(buffer).ConfigureAwait(false);
                return buffer.ToArray();
            }
        }

        return null;
    }

    private static RandomAccessStreamReference Render(byte[]? source, bool admin)
    {
        // Draw at 4x the menu size, with a 12 px badge on a 16 px shell icon.
        const int iconSize = 64;
        const int badgeSize = 48;
        using var bitmap = new Bitmap(iconSize, iconSize);
        using (var graphics = DrawingGraphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            if (source is not null)
            {
                using var input = new MemoryStream(source);
                using var icon = Image.FromStream(input);
                graphics.DrawImage(icon, 0, 0, iconSize, iconSize);
                graphics.TranslateTransform(iconSize - badgeSize, iconSize - badgeSize);
            }
            else
            {
                // A missing executable should still show which Run as action this is.
                const float scale = (float)iconSize / badgeSize;
                graphics.ScaleTransform(scale, scale);
            }

            if (admin)
            {
                DrawShield(graphics);
            }
            else
            {
                DrawUser(graphics);
            }
        }

        // The host can open the same icon repeatedly. It needs a cloneable WinRT stream.
        var png = new InMemoryRandomAccessStream();
        using (var output = png.GetOutputStreamAt(0).AsStreamForWrite())
        {
            bitmap.Save(output, ImageFormat.Png);
        }

        return RandomAccessStreamReference.CreateFromStream(png);
    }

    private static void DrawShield(DrawingGraphics graphics)
    {
        Point[] outline = [new(24, 2), new(46, 8), new(46, 24), new(40, 36), new(24, 46), new(8, 36), new(2, 24), new(2, 8)];
        using var blue = new SolidBrush(Color.FromArgb(0, 83, 166));
        graphics.FillPolygon(blue, outline);
        graphics.FillPolygon(Brushes.Gold, [outline[0], outline[1], outline[2], new Point(24, 24)]);
        graphics.FillPolygon(Brushes.Gold, [outline[4], outline[5], outline[6], new Point(24, 24)]);
        using var border = new Pen(Color.White, 4) { LineJoin = LineJoin.Round };
        graphics.DrawPolygon(border, outline);
    }

    private static void DrawUser(DrawingGraphics graphics)
    {
        graphics.FillEllipse(Brushes.White, 0, 0, 48, 48);
        graphics.FillEllipse(Brushes.DarkSlateBlue, 4, 4, 40, 40);
        graphics.FillEllipse(Brushes.White, 16, 9, 16, 16);
        graphics.FillEllipse(Brushes.White, 11, 28, 26, 12);
    }

    private sealed class Badges
    {
        private readonly TimeProvider _clock;
        private long _failedAt = -1;

        internal IconInfo Admin { get; }

        internal IconInfo User { get; }

        internal bool CanRetry
        {
            get
            {
                var failedAt = Volatile.Read(ref _failedAt);
                return failedAt != -1 && _clock.GetElapsedTime(failedAt) >= TimeSpan.FromSeconds(5);
            }
        }

        internal Badges(RunShell shell, TimeProvider clock)
        {
            _clock = clock;
            if (!AppIconProtocol.TryParse(Icons.ForShell(shell).Light.Icon, out var paths, out _))
            {
                Admin = Icons.AdminIcon;
                User = Icons.UserIcon;
                return;
            }

            // Do no file or rendering work until the host requests a stream.
            var source = new Lazy<Task<byte[]?>>(() => LoadIconAsync(paths));
            Admin = new IconInfo(new IconData(new ShellIconWithBadge(source, admin: true, OnFailure)));
            User = new IconInfo(new IconData(new ShellIconWithBadge(source, admin: false, OnFailure)));
        }

        private void OnFailure()
        {
            Interlocked.CompareExchange(ref _failedAt, _clock.GetTimestamp(), -1);
        }
    }
}
