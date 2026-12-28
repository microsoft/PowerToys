// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Microsoft.CommandPalette.Extensions;
using Microsoft.CommandPalette.Extensions.Toolkit;
using SamplePagesExtension.Pages;
using SamplePagesExtension.Pages.IssueSpecificPages;

namespace SamplePagesExtension;

public partial class SamplesListPage : ListPage
{
    private readonly IListItem[] _commands = [

        // List pages
        new ListItem(new SampleListPage())
        {
            Title = "List Page Sample Command",
            Subtitle = "Display a list of items",
        },
        new ListItem(new SampleToastsPage())
        {
            Title = "Toast Notification Samples",
            Subtitle = "Demonstrates CommandResult.ShowToast and lets you send custom toasts",
        },
        new ListItem(new SampleListPageWithDetails())
        {
            Title = "List Page With Details",
            Subtitle = "A list of items, each with additional details to display",
        },
        new ListItem(new SampleLiveDetailsPage())
        {
            Title = "Live Updating Details",
            Subtitle = "Details pane updates in real time without reselecting",
        },
        new ListItem(new SectionsIndexPage())
        {
            Title = "List Pages With Sections",
            Subtitle = "A list of items, with sections header",
        },
        new ListItem(new SampleUpdatingItemsPage())
        {
            Title = "List page with items that change",
            Subtitle = "The items on the list update themselves in real time",
        },
        new ListItem(new SampleDynamicListPage())
        {
            Title = "Dynamic List Page Command",
            Subtitle = "Changes the list of items in response to the typed query",
        },
        new ListItem(new SampleIncrementalLoadingPage(useGrid: false))
        {
            Title = "Small-batch incremental loading (list)",
            Subtitle = "Starts with one item and loads up to eight per batch, up to 512. Type to reset; use Ctrl+K to restart or switch layouts.",
        },
        new ListItem(new SampleIncrementalLoadingPage(useGrid: true))
        {
            Title = "Small-batch incremental loading (grid)",
            Subtitle = "Starts with one tile and loads up to eight per batch, up to 512. Check keyboard navigation, viewport resizing, and switching layouts.",
        },
        new ListItem(new SampleIncrementalLoadingPage(useGrid: true, initialItemCount: 0))
        {
            Title = "Incremental loading from an empty grid",
            Subtitle = "Starts empty and loads up to eight items per batch, up to 512. The first batch should appear without input.",
        },
        new ListItem(new SampleGridsListPage())
        {
            Title = "Grid views and galleries",
            Subtitle = "Displays items as a gallery",
        },
        new ListItem(new SampleLifecyclePage())
        {
            Title = "Presentation lifecycle",
            Subtitle = "Shows each visible visit, including when you reopen the palette",
        },
        new ListItem(new OnLoadPage())
        {
            Title = "ItemsChanged subscriptions",
            Subtitle = "Tracks event subscriptions, which can remain active while the palette is hidden",
        },
        new ListItem(new SampleIconPage())
        {
            Title = "Sample Icon Page",
            Subtitle = "A demo of using icons in various ways",
        },
        new ListItem(new SampleSwatchIconPage())
        {
            Title = "Swatch Icon Palette",
            Subtitle = "A 256-color circle and square swatch stress sample",
        },
        new ListItem(new SampleSvgIconPage())
        {
            Title = "SVG Icon Protocols",
            Subtitle = "Plain, themed, semantic, and custom-color SVG icon samples",
        },
        new ListItem(new SampleShellItemIconPage())
        {
            Title = "System32 Shell Icons",
            Subtitle = "A large real-world list for Shell icon identity and cache testing",
        },
        new ListItem(new SampleShellItemIconPage(useLegacyIndexerIcons: true))
        {
            Title = "System32 Legacy Indexer Icons",
            Subtitle = "The same System32 list using pre-protocol ThumbnailHelper streams",
        },
        new ListItem(new SlowListPage())
        {
            Title = "Slow loading list page",
            Subtitle = "A demo of a list page that takes a while to load",
        },
        new ListItem(new SampleSuggestionsPage())
        {
            Title = "Sample Prefix Suggestions",
            Subtitle = "A demo of using 'nested' pages to provide 'suggestions' as the user types",
        },

        // Content pages
        new ListItem(new SampleContentPage())
        {
            Title = "Sample content page",
            Subtitle = "Display mixed forms, markdown, and other types of content",
        },
        new ListItem(new SamplePlainTextContentPage())
        {
            Title = "Sample plain text content page",
            Subtitle = "Display a page of plain text content",
        },
        new ListItem(new SampleImageContentPage())
        {
            Title = "Sample image content page",
            Subtitle = "Display a page with an image",
        },
        new ListItem(new SampleImageDetailsPage())
        {
            Title = "Image previews in details",
            Subtitle = "Image content in the details pane, from tiny to unbounded",
        },
        new ListItem(new SampleTreeContentPage())
        {
            Title = "Sample nested content",
            Subtitle = "Example of nesting a tree of content",
        },
        new ListItem(new SampleCommentsPage())
        {
            Title = "Sample of nested comments",
            Subtitle = "Demo of using nested trees of content to create a comment thread-like experience",
            Icon = new IconInfo("\uE90A"), // Comment
        },
        new ListItem(new SampleMarkdownPage())
        {
            Title = "Markdown Page Sample Command",
            Subtitle = "Display a page of rendered markdown",
        },
            new ListItem(new SampleMarkdownManyBodies())
        {
            Title = "Markdown with multiple blocks",
            Subtitle = "A page with multiple blocks of rendered markdown",
        },
        new ListItem(new SampleMarkdownDetails())
        {
            Title = "Markdown with details",
            Subtitle = "A page with markdown and details",
        },
        new ListItem(new SampleMarkdownImagesPage())
        {
            Title = "Markdown with images",
            Subtitle = "A page with rendered markdown and images",
            Icon = new IconInfo("\uee71"),
        },
        new ListItem(new SampleChartsPage())
        {
            Title = "Charts and visuals",
            Subtitle = "Charts, gauges, progress bars, badges, and icons, with a live line chart and gauge",
        },

        // Settings helpers
        new ListItem(new SampleSettingsPage())
        {
            Title = "Sample settings page",
            Subtitle = "A demo of the settings helpers",
        },
        new ListItem(new SampleListSettingsPage())
        {
            Title = "Path and list settings controls",
            Subtitle = "Manage strings, file paths, and escaped key/value pairs",
        },

        // Data package samples
        new ListItem(new SampleClipboardPage())
        {
            Title = "Clipboard Helper Samples",
            Subtitle = "Test text, RTF, images, and custom data packages with ClipboardHelper",
        },
        new ListItem(new SampleDataTransferPage())
        {
            Title = "Clipboard and Drag-and-Drop Demo",
            Subtitle = "Demonstrates clipboard integration and drag-and-drop functionality",
        },

        // Parameter pages
        new ListItem(new SimpleParameterTest())
        {
            Title = "Sample parameters page",
            Subtitle = "A demo of a command that takes simple parameters",
        },
        new ListItem(new ButtonParameterTest())
        {
            Title = "Button parameters page",
            Subtitle = "A demo of a command that takes simple parameters",
        },
        new ListItem(new MixedParamTestPage(stringFirst: true))
        {
            Title = "Mixed parameter types (string first)",
            Subtitle = "A demo of a command that takes multiple types of parameters",
        },
        new ListItem(new MixedParamTestPage(stringFirst: false))
        {
            Title = "Mixed parameter types (file first)",
            Subtitle = "A demo of a command that takes multiple types of parameters",
        },

        // List parameters
        new ListItem(new CreateNoteParametersPage())
        {
            Title = "Create note sample",
            Subtitle = "A parameter page with both a string and list parameter",
        },
        new ListItem(new CreateNoteParametersPage(gridProperties: new MediumGridLayout { ShowTitle = true }))
        {
            Title = "Create note sample (grid view)",
            Subtitle = "A parameter page with a string and a grid of folders",
        },

        // Evil edge cases
        // Anything weird that might break the palette - put that in here.
        new ListItem(new EvilSamplesPage())
        {
            Title = "Evil samples",
            Subtitle = "Samples designed to break the palette in many different evil ways",
        },
        new ListItem(new AllIssueSamplesIndexPage())
        {
            Title = "Issue-specific samples",
            Subtitle = "Samples designed to reproduce specific issues",
        }
    ];

    public SamplesListPage()
    {
        Name = "Samples";
        Icon = new IconInfo("\ue946"); // Info
    }

    public override IListItem[] GetItems() => _commands;
}
