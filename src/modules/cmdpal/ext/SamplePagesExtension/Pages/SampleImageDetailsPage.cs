// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using Windows.Storage.Streams;

namespace SamplePagesExtension;

internal sealed partial class SampleImageDetailsPage : ListPage
{
    private const string KeyboardHint = "Tab to the preview, then try Enter, Space, and Shift+F10 / the Menu key.";

    public SampleImageDetailsPage()
    {
        Icon = new IconInfo(""); // Photo2
        Name = Title = "Image previews in details";
        ShowDetails = true;
    }

    public override IListItem[] GetItems() =>
    [
        Item(
            "16 × 16 image",
            "Too small for the zoom button, so the preview itself takes keyboard focus. " + KeyboardHint,
            Image(FromFile("RedRectangle.png"), 16)),
        Item(
            "32 × 32 image",
            "As big as the zoom button: the button stays hidden until you hover the picture or Tab to it.",
            Image(FromFile("FluentEmojiChipmunk.svg"), 32)),
        Item(
            "63 × 63 image",
            "Just under twice the button size: the button still only appears on hover or keyboard focus.",
            Image(FromFile("FluentEmojiChipmunk.svg"), 63)),
        Item(
            "64 × 64 image",
            "Twice the button size: the button is always visible, collapsed with a tooltip.",
            Image(FromFile("FluentEmojiChipmunk.svg"), 64)),
        Item(
            "Photo capped at 200 × 200",
            "The button expands to show its label on hover or keyboard focus.",
            Image(FromFile("win-11-bloom-6k.jpg"), 200)),
        Item(
            "Unbounded 4500 × 3000 photo",
            "No size limit: the preview fits the details pane and follows its width.",
            Image(FromFile("win-11-bloom-6k.jpg"))),
        Item(
            "16 × 16 SVG",
            "Tiny vector image: same keyboard behavior as the tiny bitmap.",
            Image(FromFile("FluentEmojiChipmunk.svg"), 16)),
        Item(
            "16 × 16 stream-backed image",
            "Loaded from a stream rather than a file path. " + KeyboardHint,
            Image(StreamImage("RedRectangle.png"), 16)),
        Item(
            "No image",
            "Image content without an image: nothing in the preview should take focus.",
            new ImageContent()),
        new ListItem(new NoOpCommand())
        {
            Title = "Tiny image between links",
            Subtitle = "Tab order: link, preview, link",
            Icon = Icon,
            Details = new Details
            {
                Title = "Tiny image between links",
                Body = "Tab from the list into the details pane: focus should go to the first link, then the preview, then the second link.",
                Content =
                [
                    new MarkdownContent { Body = "[Link before the image](https://learn.microsoft.com/windows/powertoys/command-palette/overview)" },
                    Image(FromFile("RedRectangle.png"), 16),
                    new MarkdownContent { Body = "[Link after the image](https://learn.microsoft.com/windows/powertoys/command-palette/overview)" },
                ],
            },
        },
    ];

    private ListItem Item(string title, string body, ImageContent image) =>
        new(new NoOpCommand())
        {
            Title = title,
            Icon = Icon,
            Details = new Details
            {
                Title = title,
                Body = body,
                Content = [image],
            },
        };

    private static ImageContent Image(IconInfo image, int maxSize = ImageContent.Unlimited) =>
        new(image) { MaxWidth = maxSize, MaxHeight = maxSize };

    private static string ImagePath(string fileName) =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Images", fileName);

    private static IconInfo FromFile(string fileName) => new(ImagePath(fileName));

    private static IconInfo StreamImage(string fileName) => Task.Run(async () =>
    {
        var bytes = await File.ReadAllBytesAsync(ImagePath(fileName));
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }

        stream.Seek(0);
        return new IconInfo(new IconData(RandomAccessStreamReference.CreateFromStream(stream)));
    }).GetAwaiter().GetResult();
}
