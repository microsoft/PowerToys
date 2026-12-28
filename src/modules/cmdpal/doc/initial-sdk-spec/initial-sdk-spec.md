---
author: Mike Griese
created on: 2024-07-19
last updated: 2026-10-29
issue id: n/a
---

# Run v2 Extensions SDK

_aka "DevPal", "PT Run v2", "DevSearch", "Windows Command Palette", this thing has many names. I'll use "DevPal" throughout the doc_

> [NOTE!]
> Are you here to just see what the SDK looks like? Skip to the [Commands
> SDK details](#commands-sdk-details) section.

## Abstract

"DevPal" is "PowerToys Run v2" - the graduated form of PowerToys Run, ready for
ingestion as a Windows inbox app. DevPal enables the user to launch more than
just apps and search for files - it's a highly customizable surface that allows
users to "Start _anything_".

Most importantly, DevPal is highly extensible. By exposing a simple-to-use SDK,
DevPal enables 3p developers to quickly create plugins and extend it
functionality.

- [Run v2 Extensions SDK](#run-v2-extensions-sdk)
  - [Abstract](#abstract)
  - [Background](#background)
    - [Inspiration](#inspiration)
    - [User Stories](#user-stories)
    - [Elevator Pitch](#elevator-pitch)
  - [Business Justification](#business-justification)
  - [Scenario Details](#scenario-details)
    - [Extension basics](#extension-basics)
    - [Installed extension discovery](#installed-extension-discovery)
      - [Unpackaged extensions](#unpackaged-extensions)
    - [Extension lifecycle](#extension-lifecycle)
      - [Startup](#startup)
      - [Caching](#caching)
        - [Loading commands from stub items](#loading-commands-from-stub-items)
        - [Microwaved commands](#microwaved-commands)
      - [Disposing](#disposing)
  - [Installing extensions](#installing-extensions)
    - [From the Store](#from-the-store)
    - [From winget](#from-winget)
  - [Publishing extensions](#publishing-extensions)
  - [Built-in commands](#built-in-commands)
  - [SDK overview](#sdk-overview)
  - [Commands SDK details](#commands-sdk-details)
    - [Commands](#commands)
      - [Results](#results)
    - [Pages](#pages)
      - [List Pages](#list-pages)
        - [Updating the list](#updating-the-list)
        - [Empty content](#empty-content)
        - [Filtering the list](#filtering-the-list)
      - [Content Pages](#content-pages)
        - [Markdown Content](#markdown-content)
        - [Form Content](#form-content)
    - [Other types](#other-types)
      - [`ContextItem`s](#contextitems)
      - [Icons - `IconInfo` and `IconData`](#icons---iconinfo-and-icondata)
      - [`OptionalColor`](#optionalcolor)
      - [`Details`](#details)
      - [`INotifyPropChanged`](#inotifypropchanged)
      - [`ICommandProvider`](#icommandprovider)
      - [Fallback commands](#fallback-commands)
        - [`GetCommand`](#getcommand)
        - [Settings](#settings)
  - [Helper SDK Classes](#helper-sdk-classes)
    - [Default implementations](#default-implementations)
    - [Using the Clipboard](#using-the-clipboard)
    - [Settings helpers](#settings-helpers)
  - [Advanced scenarios](#advanced-scenarios)
    - [Status messages](#status-messages)
    - [Rendering of ICommandItems in Lists and Menus](#rendering-of-icommanditems-in-lists-and-menus)
  - [Addenda I: API additions (ICommandProvider2)](#addenda-i-api-additions-icommandprovider2)
  - [Addenda II: Commands with Parameters](#addenda-ii-commands-with-parameters)
    - [String parameters](#string-parameters)
    - [Command parameters - Invokable Commands](#command-parameters---invokable-commands)
    - [Command parameters - List Commands](#command-parameters---list-commands)
    - [Examples](#examples)
  - [Addenda III: Rich Search (DRAFT)](#addenda-iii-rich-search-draft)
    - [Nov 2025 status](#nov-2025-status)
  - [Addenda IV: Dock bands](#addenda-iv-dock-bands)
    - [Pinning nested commands to the dock (and top level)](#pinning-nested-commands-to-the-dock-and-top-level)
  - [Addenda V: Extra content types](#addenda-v-extra-content-types)
    - [Image content](#image-content)
    - [Plain text content](#plain-text-content)
  - [Addenda VI: Adaptive Card Actions](#addenda-vi-adaptive-card-actions)
  - [Addenda VII: Rich content details](#addenda-vii-rich-content-details)
  - [Addenda IX: Dock label layout hints](#addenda-ix-dock-label-layout-hints)
    - [Width values](#width-values)
    - [Toolkit methods](#toolkit-methods)
    - [Attributes](#attributes)
    - [Host behavior](#host-behavior)
    - [Change notifications](#change-notifications)
  - [Addenda X: Fallbacks v2](#addenda-x-fallbacks-v2)
    - [Goals](#goals)
    - [Overview](#overview)
    - [API](#api)
    - [Passive fallbacks](#passive-fallbacks)
      - [Why `CreateCommand`](#why-createcommand)
    - [Active fallbacks](#active-fallbacks)
    - [Result sources](#result-sources)
      - [Snapshots and progress](#snapshots-and-progress)
      - [Cancellation and stale results](#cancellation-and-stale-results)
      - [Paging](#paging)
    - [Rendering and ranking](#rendering-and-ranking)
    - [Provider and host compatibility](#provider-and-host-compatibility)
    - [Toolkit helpers](#toolkit-helpers)
    - [Examples](#examples-1)
      - [Passive web search](#passive-web-search)
      - [Opening a page with the query](#opening-a-page-with-the-query)
      - [File results on the top level](#file-results-on-the-top-level)
      - [Registering passive commands and result sources](#registering-passive-commands-and-result-sources)
  - [Addenda XI: Presentation lifecycle](#addenda-xi-presentation-lifecycle)
  - [Class diagram](#class-diagram)
  - [Future considerations](#future-considerations)
    - [Arbitrary parameters and arguments](#arbitrary-parameters-and-arguments)
    - [URI activation](#uri-activation)
    - [Custom "empty list" messages](#custom-empty-list-messages)
  - [Footnotes](#footnotes)
    - [Generating the `.idl`](#generating-the-idl)
    - [Adding APIs](#adding-apis)


## Background

> [!NOTE]
> This is the spec specifically for the devpal SDK. For a more general overview of devpal, see the [this functional spec](https://microsoft.sharepoint-df.com/:w:/r/teams/windows/_layouts/15/Doc.aspx?sourcedoc=%7BB2D5260A-C01C-4F9E-BD58-0D69FC75FE0D%7D&file=Developer%20Search%20Functional%20Spec%20v2.docx&action=default&mobileredirect=true) (internal only).

### Inspiration

The largest inspiration for this extension SDK is the [Dev Home Extension]
model. They are the ones who pioneered the plumbing for registering COM classes
in the extension manifest, then using `CoCreateInstance` to create objects in
the host and use them as WinRT objects.

### User Stories

_(typically there'd be a long list of user stories here, but that felt better
suited for a more general DevPal dev spec, rather than the SDK doc)_

### Elevator Pitch

> "Start _anything_ here".

What if the Start Menu was more than just a launcher for apps? What if it could
be the start for all sorts of different workflows? One that apps could plug into
directly, and provide dedicated experiences for their users.

## Business Justification

It will delight ~developers~ all power users.

## Scenario Details

> [!NOTE]
>
> This document is largely concerned with the details for how 3p apps could plug
> into DevPal. However, much of the built-in devpal functionality will be built
> using the same interfaces. This will make sure that everything that we build
> keeps 3p use cases in mind. Built-in experiences, however, can be loaded
> in-proc, so they can skip pretty much all of this doc up till "[SDK
> overview](#sdk-overview)".

### Extension basics

In the simplest case, extensions for Dev Pal can register themselves using their `.appxmanifest`. As an example:

```xml
<Extensions>
    <com:Extension Category="windows.comServer">
        <com:ComServer>
            <com:ExeServer Executable="ExtensionName.exe" Arguments="-RegisterProcessAsComServer" DisplayName="Sample Extension">
                <com:Class Id="<Extension CLSID Here>" DisplayName="Sample Extension" />
            </com:ExeServer>
        </com:ComServer>
    </com:Extension>
    <uap3:Extension Category="windows.appExtension">
        <uap3:AppExtension Name="com.microsoft.commandpalette"
                           Id="YourApplicationUniqueId"
                           PublicFolder="Public"
                           DisplayName="Sample Extension"
                           Description="Sample Extension for Run">
            <uap3:Properties>
                <CmdPalProvider>
                    <Activation>
                        <CreateInstance ClassId="<Extension CLSID Here>" />
                    </Activation>
                    <SupportedInterfaces>
                        <Commands />
                    </SupportedInterfaces>
                </CmdPalProvider>
            </uap3:Properties>
        </uap3:AppExtension>
    </uap3:Extension>
</Extensions>
```

Notable elements:
* The application must specify a `Extensions.comExtension.ComServer` to host
  their COM class. This allows for the OS to register that GUID as a COM class
  we can instantiate.
  * Make sure that this CLSID is unique, and matches the one in your application
* The application must specify a `Extensions.uap3Extension.AppExtension` with
  the Name set to `com.microsoft.commandpalette`. This is the unique identifier which
  DevPal can use to find it's extensions.
* In the `Properties` of your `AppExtension`, you must specify a
  `CmdPalProvider` element. This is where you specify the CLSID of the COM class
  that DevPal will instantiate to interact with your extension. Also, you
  specify which interfaces you support.

Currently, only `Commands` is supported. If we need to add more
in the future, we can add them to the `SupportedInterfaces` element.

This is all exactly the same as the Dev Home Extension model, with a different
`Name` in the `AppExtension` element, and different `SupportedInterfaces`.

### Installed extension discovery

Fortunately for DevPal, it is quite trivial to enumerate installed packages that
have registered themselves as a `AppExtension` extensions. This is done by
querying the `AppExtensionCatalog` for all extensions with the `Name` set to
`com.microsoft.commandpalette`.

#### Unpackaged extensions

[Sparse packages](https://nicksnettravels.builttoroam.com/sparse-package/) are
always a simple solution for adding package identity to otherwise unpackaged
applications. However, there may be apps out there that (for whatever reason)
still don't have a package identity. We need a way to allow these apps to
register themselves as extensions.

We can't just ask the COM catalog for all CLSIDs that implement a particular
COM interface, unfortunately. This means we'll need another well-known location
in the registry for unpackaged apps to write their extension CLSID's into.

We'll create a registry key at
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\DevPal\Extensions` [TODO!api-review]: not this path. I think that's owned by the OS
with a subkey for each extension. The subkey should be the `Name` of the
extension, and the default value should be the CLSID of the COM class that
implements the extension. On startup, DevPal will enumerate these keys in
addition to the packaged ones. Apps should not write into both locations, unless
they have two separate extension classes to load.

On uninstall, apps should remove themselves from that registry key.

### Extension lifecycle

#### Startup

When an extension is installed, DevPal will find it in the
`AppExtensionCatalog`, and parse the `AppExtension.Properties`. It will then
instantiate the COM class specified in the `CreateInstance` element. It is
ultimately up to the extension app how it wants to serve that COM class. In the
simplest case (above), COM will create the `ExtensionName.exe` process to serve
the COM object.

A more elaborate use case would have an existing process that the COM object is
created in. This is useful for extensions that need to deeply tie into a running
application. One could imagine a Windows Terminal extension that produces a list
of all the open windows, tabs and panes. This extension would be best served by
the Terminal process itself, as it has all the context it needs to produce that
list.

When DevPal launches, it will enumerate all the extensions it knows about, and
create the `IExtension` object for each one. DevPal will then get the
`ICommandProvider` for apps that register as `Commands` providers in
`SupportedInterfaces`. Extension apps should have that COM object served
quickly, for performance. That is the first object that DevPal needs, to load
the top-level list of commands.

These commands will be loaded asynchronously, and the UI will be updated as they
are loaded on a cold launch. Subsequent launches will have devpal already
running in the background.

Each individual page will be loaded as the user navigates to it. This allows for
apps to lazily load their "UI content" as needed.

#### Caching

A key goal of DevPal is to have it start as fast as possible, and have the
footprint while it's running be minimal. If DevPal needed to instantiate every
extension just to get the top-level list of commands, the impact on startup
would grow as the user installed more extensions. Additionally, each extension
installed would result in another process starting and running for the lifetime
of DevPal.

To avoid this, DevPal can "cache" the toplevel commands for an extension. This
will allow DevPal to display these commands to the user on startup, without
needing to keep the extension process running.

Command Providers which can have their commands cached are called "**frozen**",
and have `Frozen=true` set in `ICommandProvider`. This is the _default_ for apps
using the helpers library. For the large majority of extensions, the list of
commands won't change over time. These extensions can be cached to save
resources.

Command providers can opt out of this behavior by setting `Frozen=false` in
their extension. We'll call these extensions "**fresh, never frozen**".

As some examples:
* The "Hacker News" extension, only has a single top-level command. Once we load
  that once, we don't need to `CreateProcess` just to find that command title.
  This is a **frozen** extension.
* Similarly for something like the GitHub extension - it's got multiple
  top-level commands (My issues, Issue search, Repo search, etc.), but these
  top-level commands never change. This is a **frozen** extension.
* The "Quick Links" extension has a dynamic list of top-level commands.
  This is a **fresh** extension.[^3]
* The "Media Controls" extension only has a single top-level command, but it
  needs to be running to be able to update it's title and icon. So we can't just
  cache the state of it. This is a **fresh** extension.
* Similarly, any top-level `IFallbackHandler` need to be running to get
  real-time updates to their name. Any extension with a top-level
  `IFallbackHandler` will be treated as **fresh** extension.

How do we actually cache this frozen list?

Our goal is to make initial startup to be fast, even faster than hitting the
package catalog. To support this, DevPal will cache information about the
top-level commands it gets from extensions. With that cached information, DevPal
can create "stub" entries of those commands in the palette, without launching
the extension first.

The structure of the data DevPal caches will look something like the following:

```jsonc
{
    "extensions": [
        {
            "pfn": "TemplateExtension_0.0.1.0_x64__8wekyb3d8bbwe",
            "clsid": "{FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF}",

            "displayName": "TemplateDisplayName",
            "frozen": true,
            "commands":
            [
                {
                    "id": "TemplateExtension.MyFirstCommand",
                    "icon": "",
                    "title": "",
                    "subtitle": "",
                    "name": "",
                    "moreCommands": [ /* Additional commands... */]
                }
            ]
        }
    ]

}
```

In this data you can see:
* We cache some basic info about each extension we've seen. This includes
  * the Package Family Name (a unique identifier per-app package),
  * the COM CLSID for that extension,
  * the display name for that extension,
  * and if that extension is frozen or not.
* We also cache the list of top-level commands for that extension. We'll store
  the basic amount of info we need to recreate that command in the top-level
  list.

On a cold launch, DevPal will do the following:

1. SLOW: First we start up WASDK and XAML. Unavoidable cost.
2. FAST: We load builtin extensions. These are just extensions in DLLs, so
   there's nothing to it.
3. FAST: We load our cache of extensions from disk, and note which are frozen vs fresh
   * We needs this to know which extensions have classes we need to instantiate
     (fresh), vs ones we can lazy-start (frozen)
   * We'll create stub extension objects here, with the CLSID ~and commandline~ stored.
     * note: we don't need the executable/commandline. Just the clsid. We still
       want to leave it to COM to deal with actually starting the COM server.
       That's not our job, and we don't need the package catalog loaded to get
       that - only the clsid.
4. FAST: With our extension & command cache, get the list of commands, and add
   those items as "stub" list items
   * These items don't have an actual _live_ extension object backing them.
     They're just the data we cached from the extension.
   * Stubs refer to the stub extension object we created in 3
   * When the user clicks on a stub item, we'll do what's outlined in [Loading commands from stub items](#loading-commands-from-stub-items) below.
5. SLOW: We open the package catalog for more commands
   * Extensions that we've seen before in our cache:
     * If it's fresh, we'll start it, and fill in commands from `TopLevelCommands` into the palette
     * If it's frozen, we'll leave it be. We've already got stubs for it.
   * Extensions we've never seen before:
     * Start it up.
     * Check if it's fresh or frozen.
     * Call `TopLevelCommands`, and put all of them in the list
     * Create an extension cache entry for that app.
     * If the provider is frozen: we can actually release the
       `ICommandProvider` instance at this point.
   * And of course, if we don't find all the packages we had cached, then delete
     entries for the missing ones. Those apps were uninstalled.
6. We start a package catalog change watcher to be notified by the OS for
   changes to the list of installed extensions

After 1, we can display the UI. It won't have any commands though, so maybe we should wait.
After 2, we'd have some commands, but nothing from extensions
After 4, the palette is ready to be used, with all the frozen extension commands. This is probably good enough for most use cases.

Most of the time, when the user "launches" devPal, we won't run through this
whole process. The slowest part of startup is standing up WASDK and WinUI. After
the first launch, we will keep our window will be hidden, running silently in
the background. When the user presses the global hotkey, or otherwise launches
the app, we'll just activate our existing process. This is a "warm launch".

On a warm launch, we already have all the stubs in memory. We're listening for
package installs/uninstalls already. So we're basically just in the post-step 5
state already.

##### Loading commands from stub items

<sup>_"reheating"_</sup>

When the user activates a top-level "stub" list item (referring to a frozen
command), we need to quickly load that app and get the command for it.

1. If this stub has already been reheated, just return out the `ICommand` we
   instantiated last time, and skip this whole process.
2. Get the extension stub out of that item
   * If that fails: display an error message.
3. Check if the extension is already in the warm extension cache. If it is, we
   recently reheated a command from this provider. We can skip step 4 and go
   straight to step 5
4. Use the CLSID from the cache to `CoCreateInstance` this extension, and get its `ICommandProvider`.
   * If that fails: display an error message.
5. Try to load the command from the provider. This is done in two steps:
   1. If the cached command had an `id`, try to look up the command with
      `ICommandProvider.GetCommand(id)`, passing the `id`. If that returns an
      item, we can move on to the next stem
   2. Otherwise, (the command wasn't assigned an ID, or `GetCommand` returned
      null): all `TopLevelItems` on that `CommandProvider`.
      * Search through all the returned commands with the same `id` or
        `icon/title/subtitle/name`, and return that one.
6. If we found the command from the provider, navigate to it or invoke it.

##### Microwaved commands

DevPal will want to keep the last N extensions that were activated "warm", so
that they are ready to be re-activated again. Once a command provider is
reheated, we'll keep it around in a warm extension cache. Stubs that have been
activated by reheating them can then skip a `CommandProvider` lookup
(`GetCommand` or `TopLevelItems`).

We'll give the user options to control how many of the most recent commands we
keep warm at a given time. We'll probably also want to offer an option like
"always warm up {this command} / {all commands}", if the user doesn't care about
the memory usage as much.

> [WARNING!]
>
> If your command provider returns a `IFallbackCommandItem`s from
> `FallbackCommands`, and that provider is marked `frozen`, DevPal will always
> treat your provider as "fresh". Otherwise, devpal wouldn't be able to call
> into the extension to have the `IFallbackHandler` respond to the search query.
>
> The alternative would be to have DevPal just ignore the fallback handler from
> that provider. Silently doing nothing seemed less user friendly than silently
> doing What's Expected.

#### Disposing

As implied by the above section, all the extensions for DevPal won't be loaded
and running all at once. We'll only keep the "fresh never frozen" extensions
running, as well as the last N most recently used commands. Once we've exceeded
that limit of recent commands, we'll release our reference to the COM object for
that extension, and re-mark commands from it as "stubs". Upon the release of
that reference, the extension is free to clean itself up. For extensions that
use the helpers library, they can override  `CommandProvider.Dispose` to do
cleanup in there.

## Installing extensions

### From the Store

These are fairly straightforward. The user goes to the Store, finds an extension
app, and installs it. When they do that, the PackageCatalog will send us an
event which we can use to update our list of extensions.

At the time of writing, there's not an easy way to query the store for a list of
apps who's manifest specifies that they are an extension. We could launch
something like:

```
ms-windows-store://assoc/?Tags=AppExtension-com.microsoft.commandpalette
```

to open the store to a list of extensions. However, we can't list those
ourselves directly. Our friends in DevHome suggested it could be possible to
stand up an azure service which could query the store for us, and return a list
of extensions. This is not something that they currently have planned, nor would
it be cheap from an engineering standpoint.

### From winget

WinGet on the other hand, does allow packages to specify arbitrary tags, and let
apps query them easily. We can use that as a system to load a list of packages
available via winget directly in DevPal. We'll specify a well-known tag that
developers can use in their winget package manifest to specify that their
package is an extension. We will then query winget for all packages with that
tag, to expose a list of possible extensions.

## Publishing extensions

As a part of DevPal, we'll ship a "Sample Project" template. We will use this to
be able to quickly generate a project that can be used to create a new
extension. This will include the `sln`, `csproj`, and `appxmanifest` files that
are needed to create a new extension, as well as plumbing to get it all ready.
All the developer will need to do is open up the project to the
`MyCommandProvider` class and start implementing their commands.

As a part of this project template, we'll include a `winget` GitHub Actions
workflow that will allow the developer to push their extension to winget with
the needed tags to be discoverable by DevPal. That way, developers won't need to
worry about the details of packaging, they can just push to main and let the
pipeline take care of the rest.

## Built-in commands

Certain commands are "built-in" to DevPal. These are commands that ship directly
in the DevPal package. These don't need to be loaded as out-of-proc COM
extensions like the third-party ones. However, they will still conform to the
same interface as third-party commands. This allows us to have a consistent
experience for the user. It also cements the ability for 3p extensions to do
anything that a 1p built-in can do.

## SDK overview

The SDK for DevPal is split into two namespaces:
* `Microsoft.CommandPalette.Extensions` - This namespace contains the interfaces that
  developers will implement to create extensions for DevPal.
* `Microsoft.CommandPalette.Extensions.Toolkit` - This namespace contains helper classes
  that developers can use to make creating extensions easier.

The first is highly abstract, and gives developers total control over the
implementation of their extension. The second contains a variety of default
implementations and helper classes that developers can use to make authoring
extensions simpler.

## Commands SDK details

Below details the SDK that developers can use to create extensions for the
DevPal. These interfaces are exposed through the `Microsoft.CommandPalette.Extensions`
namespace. We'll expose an SDK with helper classes and default implementations
in the `Microsoft.CommandPalette.Extensions` namespace.

> [NOTE!]
>
> In the following SDK details, `csharp` & `c#` code fences to show snippets of
> what the `Microsoft.CommandPalette.Extensions` interface will look like. This is roughly
> `midl` v3 in this spec, with one modification. I'm using the made up `async`
> keyword to indicate that a method is async. In the real `.idl`, these methods
> will be replaced with `IAsyncAction` for `async void` and `IAsyncOperation<T>`
> for `async T`.
>
> `cs` code fences will be used for samples of what an extension implementations
> may look like.

### Commands

Commands are the primary unit of functionality in the DevPal SDK. They represent
"a thing that a user can do". These can be something simple like open a URL in a
web browser. Or they can be more complex, with nested commands, custom arguments,
and more.

<!-- Note to editors:
Anything in `csharp` or `c#` code fences will be pulled into the .idl.
Use `cs` for samples.
"c#" blocks will get placed before "csharp" ones. -->

```c#
interface ICommand requires INotifyPropChanged{
    String Name{ get; };
    String Id{ get; };
    IIconInfo Icon{ get; };
}

enum CommandResultKind {
    Dismiss,    // Reset the palette to the main page and dismiss
    GoHome,     // Go back to the main page, but keep it open
    GoBack,     // Go back one level
    Hide,       // Keep this page open, but hide the palette.
    KeepOpen,   // Do nothing.
    GoToPage,   // Go to another page. GoToPageArgs will tell you where.
    ShowToast,  // Display a transient message to the user
    Confirm,    // Display a confirmation dialog
};

enum NavigationMode {
    Push,   // Push the target page onto the navigation stack
    GoBack, // Go back one page before navigating to the target page
    GoHome, // Go back to the home page before navigating to the target page
};

[uuid("f9d6423b-bd5e-44bb-a204-2f5c77a72396")]
interface ICommandResultArgs{};
interface ICommandResult {
    CommandResultKind Kind { get; };
    ICommandResultArgs Args { get; };
}
interface IGoToPageArgs requires ICommandResultArgs{
    String PageId { get; };
    NavigationMode NavigationMode { get; };
}
interface IToastArgs requires ICommandResultArgs{
    String Message { get; };
    ICommandResult Result { get; };
}
interface IToastArgs2 requires IToastArgs{
    IIconInfo Icon { get; };
    ICommand Command { get; };
}
interface IConfirmationArgs requires ICommandResultArgs{
    String Title { get; };
    String Description { get; };
    ICommand PrimaryCommand { get; };
    Boolean IsPrimaryCommandCritical { get; };
}

// This is a "leaf" of the UI. This is something that can be "done" by the user.
// * A ListPage
// * the MoreCommands flyout of for a ListItem or a MarkdownPage
interface IInvokableCommand requires ICommand {
    ICommandResult Invoke(Object sender);
}

```

If a developer wants to add a simple command to DevPal, they can create a
class that implements `ICommand`, and implement the `Invoke` method. This
method will be called when the user selects the command in DevPal.

As a simple example[^1]:

```cs
class HackerNewsPage : Microsoft.CommandPalette.Extensions.Toolkit.InvokableCommand {
    public class HackerNewsPage()
    {
        Name = "Hacker News";
        Icon = "https://news.ycombinator.com/favicon.ico";
    }

    public ICommandResult Invoke() {
        Process.Start(new ProcessStartInfo("https://news.ycombinator.com/") { UseShellExecute = true });
        return CommandResult.Hide();
    }
}
```

This will create a single command in DevPal that, when selected, will open
Hacker News in the user's default web browser.

Commands can also be `Page`s, which represent additional "nested" pages within
DevPal. When the user selects a command that implements `IPage`, DevPal will
navigate to a page for that command, rather than calling `Invoke` on it. Skip
ahead to [Pages](#Pages) for more information on the different types of pages.

The `Id` property is optional. This can be set but the extension author to
support more efficient command lookup in
[`ICommandProvider.GetCommand()`, below](#getcommand).

When `Invoke` is called, the host app will pass in a `sender` object that
represents the context of where that command was invoked from. This can be
different types depending on where the command is being used:

* `TopLevelCommands` (and fallbacks)
  * Sender is the `ICommandItem` for the top-level command that was invoked
* `IListPage.GetItems`
  * Sender is the `IListItem` for the list item selected for that command
* `ICommandItem.MoreCommands` (context menus)
  * Sender is the `IListItem` which the command was attached to a list page, or
  * the `ICommandItem` of the top-level command (if this is a context item on a top level command)
* `IContentPage.Commands`
  * Sender is the `IContentPage` itself

The helpers library also exposes a `Invoke()` method on `InvokableCommand` which
takes no parameters, as a convenience for developers who don't need the `sender`
object.

Using the `sender` parameter can be useful for big lists of items where the
actionable information for each item is practically the same. Consider a big
list of links. An extension developer can implement this as a single
`IInvokableCommand` that opens a URL based on the `sender` object passed in.
Then each list item would store the URL to open and the title of the link. This
creates less overhead for the extension and host to communicate.

#### Results

Commands can return a `CommandResult` to indicate what DevPal should do after
the command is executed. This allows for commands to control the flow of the
DevPal. For example, an action that opens a URL might return `Kind =
CommandResult.Dismiss` to close DevPal after the URL is opened.

Use cases for each `CommandResultKind`:

* `Dismiss` - Close DevPal after the action is executed. All current state
  is dismissed as well. On the next launch, DevPal will start from the main
  page with a blank query.
  * Ex: An action that opens an application. The user doesn't need DevPal
    open after the application is opened, nor do they need the query they used
    to find the action.
* `GoHome` - Navigate back to the main page of DevPal, but keep it open.
  This clears out the current stack of pages, but keeps DevPal open.
  * Note: if the action navigates to another application, DevPal's default
    behavior is to hide itself when it loses focus. That will behave the same as
    `Dismiss` in that case.
  * Ex: The "Add Quick Link" command is a form. After submitting the form, the
    user should be taken back to the main page, with the query cleared, leaving
    the window open.
* `GoBack` - Navigate to the previous page, and keep it open. Useful for
  submitting a form, then going back to the parent page of the form
* `KeepOpen` - Do nothing. This leaves the palette in its current state, with the
  current page stack and query.
  * Note: if the action navigates to another application, DevPal's default
    behavior is to hide itself when it loses focus. When the user next activates
    DevPal, it will be in the same state as when it was hidden.
  * Ex: An action that opens a URL in a new tab, like the Hacker News sample.
    The user might want to open multiple URLs in a row, so DevPal should
    stay in its current state.
* `GoToPage` - Navigate to a different page in DevPal. The `GoToPageArgs`
  will specify which page to navigate to.
  * `Push`: The new page gets added to the current navigation stack. Going back
    from the requested page will take you to the current page.
  * `GoBack`: Go back one level, then navigate to the page. Going back from the
    requested page will take you to the page before the current page.
  * `GoHome`: Clear the back stack, then navigate to the page. Going back from
    the requested page will take you to the home page (the L0).
* `ShowToast` - Display a transient desktop-level message to the user. This is
  especially useful for displaying confirmation that an action took place, when
  the palette will be closed. Consider the `CopyTextCommand` in the helpers -
  this command will show a toast with the text "Copied to clipboard", then
  dismiss the palette.
  * Once the message is displayed, the palette will then react to the `Result`.
    In the helpers library, the `ToastArgs`'s default `Result` value is
    `Dismiss`.
  * Only one toast can be displayed at a time. If a new toast is requested
    before the previous one is dismissed, the new toast will replace the old
    one. This includes if the `Result` of one `IToastArgs` is another
    `IToastArgs`.
  * An extension can optionally customize the toast via `IToastArgs2` (the
    toolkit's `ToastArgs` already implements it):
    * `Icon` is displayed next to the message.
    * `Command` manifests as an action button on the right side of the toast
      (e.g. "Undo", "View details"), using the command's icon and name. When
      clicked, the toast is dismissed and the command is performed — an
      invokable command is invoked directly, and a page command summons the
      palette and navigates to the page.
    * Hosts that predate `IToastArgs2` display just the message.
* `Confirm`: Display a confirmation dialog to the user. This is useful for
  actions that are destructive or irreversible. The `ConfirmationArgs` will
  specify the title, and description for the dialog. The primary button of the
  dialog will activate the `Command`. If `IsPrimaryCommandCritical` is `true`,
  the primary button will be red, indicating that it is a destructive action.

### Pages

Pages represent individual views in the application. They are the primary unit
of navigation and interaction. Developers can author `Command`s as a page to
provide an additional page of functionality within the application. They are not
wholly responsible for their own rendering. Rather, they provide bits of
information that the host application will then use to render the page.

```csharp
interface IPage requires ICommand {
    String Title { get; };
    Boolean IsLoading { get; };

    OptionalColor AccentColor { get; };
}
```

When a user selects an action that implements `IPage`, DevPal will navigate
to that page, pushing it onto the UI stack.

Pages can be one of several types, each detailed below:
* [List](#List-Pages)
* [Content](#Content-Pages)

If a page returns a null or empty `Title`, DevPal will display the `Name` of the
`ICommand` instead.

Pages have a `Loading` property which they can use to indicate to DevPal that
the content is still loading. When `Loading` is `true`, DevPal will show an
indeterminate loading bar to the user. When `Loading` is `false`, DevPal will
hide the progress bar. This allows extensions which are displaying asynchronous
content to indicate that something is happening in the background.

Pages are `ICommands`, which means they also are observable via the
`INotifyPropChanged` interface. This allows the page to set `Loading` as needed
and change the value once the results are loaded.

Pages may also specify an `AccentColor`. DevPal will use this color to stylize
elements of the page with that color.

#### List Pages

Lists are the most common type of page. They represent a collection of items
which the user can quickly filter and search through.

![](./list-extension-mock-combined.png)

Lists can be either "static" or "dynamic":
* A **static** list leaves devpal in charge of filtering the list of items,
  based on the query that the user typed.
  * These are implementations of the default `IListPage`.
  * In this case, DevPal will use a fuzzy string match over the `Name` of the
    action, the `Subtitle`, and any `Text` on the `Tag`s.
* A **dynamic** list leaves the extension in charge of filtering the list of
  items.
  * These are implementations of the `IDynamicListPage` interface.
  * In this case, the host app will call the setter for `SearchText` on the
    `IDynamicListPage` when the user changes the query. The extension may then
    raise an `ItemsChanged` event afterwards, to let the host know it needs to
    fetch items again. Additionally, the host app won't do any filtering of the
    results - it's the extension's responsibility to filter them.
    * Ex: The GitHub extension may want to allow the user to type `is:issue
      is:open`, then return a list of open issues, without string matching on
      the text.


```csharp
[uuid("c78b9851-e76b-43ee-8f76-da5ba14e69a4")]
interface IContextItem {}

interface ICommandItem requires INotifyPropChanged {
    ICommand Command{ get; };
    IContextItem[] MoreCommands{ get; };
    IIconInfo Icon{ get; };
    String Title{ get; };
    String Subtitle{ get; };
}

interface ICommandContextItem requires ICommandItem, IContextItem {
    Boolean IsCritical { get; }; // READ: "make this red"
    KeyChord RequestedShortcut { get; };
}

[uuid("924a87fc-32fe-4471-9156-84b3b30275a6")]
interface ISeparatorContextItem requires IContextItem {}

interface IListItem requires ICommandItem {
    ITag[] Tags{ get; };
    IDetails Details{ get; };
    String Section { get; };
    String TextToSuggest { get; };
}

[uuid("50C6F080-1CBE-4CE4-B92F-DA2F116ED524")]
interface IGridProperties requires INotifyPropChanged { }

[uuid("05914D59-6ECB-4992-9CF2-5982B5120A26")]
interface ISmallGridLayout requires IGridProperties { }

interface IMediumGridLayout requires IGridProperties
{
    Boolean ShowTitle { get; };
}

interface IGalleryGridLayout requires IGridProperties
{
    Boolean ShowTitle { get; };
    Boolean ShowSubtitle { get; };
}

interface IListPage requires IPage, INotifyItemsChanged {
    // DevPal will be responsible for filtering the list of items, unless the
    // class implements IDynamicListPage
    String SearchText { get; };
    String PlaceholderText { get; };
    Boolean ShowDetails{ get; };
    IFilters Filters { get; };
    IGridProperties GridProperties { get; };
    Boolean HasMoreItems { get; };
    ICommandItem EmptyContent { get; };

    IListItem[] GetItems();
    void LoadMore();
}

interface IDynamicListPage requires IListPage {
    String SearchText { set; };
}
```

![A mockup of individual elements of a list page and the list items](./list-elements-mock.png)

Lists are comprised of a collection of `IListItems`.


![Another mockup of the elements of a list item](./list-elements-mock-002.png)

> NOTE: The above diagram is from before Nov 2024. It doesn't properly include the relationship between `ICommandItems` and list items.
> A more up-to-date explainer of the elements of the UI can be found in
> ["Rendering of ICommandItems in Lists and Menus"](#rendering-of-icommanditems-in-lists-and-menus)

Each ListItem has one default `Command`. This is the command that will be run
when the user selects the item. If the IListItem has a non-null `Icon`, that
icon will be displayed in the list. If the `Icon` is null, DevPal will display
the `Icon` of the list item's `Command` instead.

ListItems may also have a list of `MoreCommands`. These are additional commands
that the user can take on the item. These will be displayed to the user in the
"More commands" flyout when the user has that item selected. As the user moves
focus through the list to select different items, we will update the UI to show
the commands for the currently selected item.

![A prototype of the ListItem context menu with commands](./context-actions-prototype.png)

The elements of a ListPage (`IListItem`s) and the context menu
(`ICommandContextItem`) both share the same base type. Basically, they're both a
list of things which have:
* A `ICommand` to invoke or navigate to.
* a `Title` which might replace their `Command`'s `Name`,
* an `Icon` which might replace their `Command`'s `Icon`,
* A `Subtitle`, which is visible on the list, and a _tooltip_ for a context menu
* They might also have `MoreCommands`:
  * For a `IListItem`, this is the context menu.
  * For a ContextItem in the context menu, this creates a sub-context menu.

For more details on the structure of the `MoreCommands` property, see the
[`ContextItem`s](#contextitems) section below.

As an example, here's how the Media Controls extension adds play/pause, next &
previous track context commands to the list of items:

```cs
internal sealed class MediaListItem : ListItem
{
    // Theis is an example of a ListItem that displays the currently track
    // This TogglePlayMediaCommand is the default action when the user selects the item.
    public MediaListItem() : base(new TogglePlayMediaCommand())
    {
        // These two commands make up the "More commands" flyout for the item.
        this.MoreCommands = [
            new CommandContextItem(new PrevNextTrackCommand(true)),
            new CommandContextItem(new PrevNextTrackCommand(false))
        ];

        GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().ContinueWith(async (task) => {
            var manager = task.Result;
            var mediaSession = manager.GetCurrentSession();
            var properties = await this.mediaSession.TryGetMediaPropertiesAsync().AsTask();
            this.Title = properties.Title;
            // update other things too
        });

    }
}
internal sealed class TogglePlayMediaCommand : InvokableCommand
{
    public TogglePlayMediaCommand()
    {
        Name = "Play";
        Icon = new("\ue768"); //play
    }

    public ICommandResult Invoke()
    {
        _ = mediaSession.TryTogglePlayPauseAsync();
        return new ICommandResult(CommandResultKind.KeepOpen);
    }
}
// And a similar InvokableCommand for the PrevNextTrackCommand
```

List items may also have an optional `Section` provided as a string. When
displaying items to the user, the Command Palette will group items with the same
`Section` string together in the order that the `Section`s are first seen in
the results. Many extensions will not use sections at all. If developers want to
have lots of grouped results, they're free to have as many sections as they
like.
* For example: An "Agenda" extension may want to have one section for each day,
  with each section's items containing the events for the day.
* Or a Pokedex extension may want to group results by region.

Lists may either be a list of items like a traditional ListView, or they can be
a grid of items. Each of these items can be grouped into sections, which will be
displayed to the user in the order they are returned by the extension. Many
extensions will only have a single section, but if developers want to have lots
of grouped results, they're free to have as many sections as they like.

When the `GridProperties` property is set to null, DevPal will display the items
as a simple list, grouping them by section. When the `GridProperties` property
is set to a non-null value, DevPal uses the implemented layout interface:
`ISmallGridLayout`, `IMediumGridLayout`, or `IGalleryGridLayout`. Medium and
gallery layouts can show titles, and gallery layouts can also show subtitles.
Grids are useful for visual content such as images or icons.

Gallery images fill their square tile by default, cropping content when its aspect
ratio differs from the tile. A gallery layout can implement
`IExtendedAttributesProvider` and return the `Int32` attribute
`Microsoft.CommandPalette.Gallery.ImageFit` (`WellKnownExtensionAttributes.GalleryImageFit`).
`GalleryImageFit.Cover` (`0`) fills the tile while preserving aspect ratio and
cropping overflow. `GalleryImageFit.Contain` (`1`) fits the whole image within
the same tile while preserving its aspect ratio. In the toolkit, set
`GalleryGridLayout.ImageFit` to `GalleryImageFit.Contain` to opt in.
The default is `Cover`; missing, non-`Int32`, or unknown values retain crop-to-fill.
This controls presentation; it cannot restore content already cropped by a
thumbnail provider.

Each item in the list may also include an optional `Details` property. This
allows the extension to provide additional information about the item, like a
description, a preview of a file, or a link to more information. For more
information on the structure of the `Details` property, see the
[`Details`](#details) section below.

If a list page returns a value from `PlaceholderText`, that text will be shown
as the placeholder for the filter on the page.

If a list page returns a value from `SearchText`, that text will be used to
initialize the search box on the page.

If the page returns `ShowDetails = true`, the DevPal automatically expand out
the [Details](#details) for list items with `Details` set to a non-null value.
If `ShowDetails = false`, the DevPal will not expand out the details for list
items by default, but will add a "Show details" action to the item's list of
actions (if it sets `Details`).
* For example: in the Windows Search box, when you search for an app, you get a
  "details" that is pre-expanded.
* Similarly for file searches - you get a preview of the file, and metadata on
  those details for the file path, last modified time, etc.
* But something like the "GitHub" extension may not want to always fetch issue
  bodies to show their details by default. So it would set `ShowDetails =
  false`. If the user activates the automatic "Show details" action, then the
  github action can then fetch the body and show it.

Each item in the list may also provide `TextToSuggest`. This serves a similar
purpose to `result.QueryTextDisplay` in the original PowerToys Run API. When
provided, DevPal will use that text to provide a suggested search query to the
user. The user can accept that suggestion with a single keypress, and DevPal
will then set the `SearchText` on the page to that `TextToSuggest`. This is
especially useful for dynamic lists, to easily populate the entire `SearchText`
as the user navigates the list.

Consider the Windows Registry command. When the page is initially loaded, it
displays only the top-level registry keys (`HKEY_CURRENT_USER`,
`HKEY_LOCAL_MACHINE`, etc.). If the user types `HKC`, the command will filter the
results down to just `HKEY_CURRENT_USER`, `HKEY_CLASSES_ROOT` and
`HKEY_CURRENT_CONFIG`. However, if the user at this point taps the right-arrow
key, DevPall will use the `TextToSuggest` from the `HKEY_CURRENT_USER`
`ListItem` to fill the `SearchText` with `"HKEY_CURRENT_USER\"`. The extension
will then be notified of this change to the search text, and can now return
results nested under `HKEY_CURRENT_USER\`.

An example list page for the Hacker News extension:

```cs
class NewsPost {
    string Title;
    string Url;
    string CommentsUrl;
    string Poster;
    int Points;
}
class LinkCommand(NewsPost post) : Microsoft.CommandPalette.Extensions.Toolkit.InvokableCommand {
    public string Name => "Open link";
    public CommandResult Invoke() {
        Process.Start(new ProcessStartInfo(post.Url) { UseShellExecute = true });
        return CommandResult.KeepOpen;
    }
}
class CommentCommand(NewsPost post) : Microsoft.CommandPalette.Extensions.Toolkit.InvokableCommand {
    public string Name => "Open comments";
    public CommandResult Invoke() {
        Process.Start(new ProcessStartInfo(post.CommentsUrl) { UseShellExecute = true });
        return CommandResult.KeepOpen;
    }
}
class NewsListItem(NewsPost post) : Microsoft.CommandPalette.Extensions.Toolkit.ListItem {
    public string Title => post.Title;
    public string Subtitle => post.Poster;
    public IContextItem[] Commands => [
        new CommandContextItem(new LinkCommand(post)),
        new CommandContextItem(new CommentCommand(post))
    ];
    public ITag[] Tags => [ new Tag(){ Text=post.Points } ];
}
class HackerNewsPage: Microsoft.CommandPalette.Extensions.Toolkit.ListPage {
    public bool Loading => true;
    IListItem[] GetItems() {
        List<NewsItem> items = /* do some RSS feed stuff */;
        this.IsLoading = false;
        return items
                .Select((post) => new NewsListItem(post))
                .ToArray();
    }
}
```

##### Updating the list

Extension developers are able to update the list of items in real-time, by
raising an PropChanged event for the `Items` property of the `IListPage`. This
will cause DevPal to re-request the list of items via `GetItems`.

Consider for example a process list which updates in real-time. As the extension
determines that the list should change, it can raise the `Items` property
changed event.

> [!IMPORTANT]
> For extension developers: Best practice would be to cache your
> `IListItems` between calls. Minimizing the time it takes to respond to
> `GetItems` will make the UI feel more responsive.

> [!WARNING]
> We chose this API surface for a few reasons:
> * `IObservableCollection`, which has quite a good mechanism for specifying
>   exactly which parts of the collection changed, isn't exposed through WinRT
> * `IObservableVector` doesn't work well across process boundaries
> * In general, all the collection WinRT objects are Considered Harmful in
>   cross-proc scenarios
>
> But we want both static and dynamic lists to be able to update the results in
> real-time. Example: A process list that updates in real-time. We want to be
> able to add and remove items from the list as they start and stop.
>
> Additionally, `HasMoreItems` / `LoadMoreItems` is almost exactly
> [`ISupportIncrementalLoading`], but without 1: the async aspect, 2: forcing us
> to pull in XAML as a dependency

Here's a breakdown of how a dynamic list responds to the CmdPal. In this
example, we'll use a hypothetical GitHub issue search extension, which allows
the user to type a query and get a list of issues back.

1. CmdPal loads the `ListPage` from the extension.
2. It is a `IDynamicListPage`, so the command palette knows not to do any
   host-side filtering.
3. CmdPal reads the `SearchText` from the ListPage
   - it returns `is:issue is:open` as initial text
4. CmdPal reads the `HasMoreItems` from the ListPage
   - it returns `true`
5. CmdPal calls `GetItems()`
   - the extension returns the first 25 items that match the query.
6. User scrolls the page to the bottom
   - CmdPal calls `GetMore` on the ListPage, to let it know it should start
     fetching more results
7. The extension raises a `ItemsChanged(40)`, to indicate that it now has 40 items
   - CmdPal calls `GetItems`, which the command returns the whole list of items
      - CmdPal does an in-place update of the existing items - ignoring the
        unchanged ones, and appending the new ones to the end of the list
   - The extension probably also raises a `PropChanged("HasMoreItems")` here,
     (but we'll skip that for simplicity)
8. The user types `foo`.
   - CmdPal calls `page.SearchText("is:issue is:open foo")`, to let the
     extension know the query has changed
9. The extension does the background query to match
10. The extension raises an `ItemsChanged(5)`, to indicate there are 5 results
11. CmdPal calls `GetItems` to fetch the items.

##### Empty content

Developers can specify an `EmptyState` to customize the way the list page looks
when there are no search results. This will control what's displayed to the user
when both:
* `IsLoading = false`
* `GetItems()` returns null or an empty list

This property is observable like anything else, which allows developers to
change the empty state contextually. For example, consider a "search winget"
extension:

* If the user hasn't typed anything yet -> `Title="Start typing to search winget"`
* If the user has typed and no results were found -> `Title="No results found"`,
  `Subtitle="Your search '...' returned no packages on winget"`

##### Filtering the list

Lists are able to specify a set of filters that the user can use to filter or
pivot the list of results. These are wholly controlled by the extension. To
indicate that a list page supports filtering, it should set the `Filters`
property on the list page to a non-null value.

```c#
[uuid("ef5db50c-d26b-4aee-9343-9f98739ab411")]
interface IFilterItem {}

[uuid("0a923c7f-5b7b-431d-9898-3c8c841d02ed")]
interface ISeparatorFilterItem requires IFilterItem {}

interface IFilter requires INotifyPropChanged, IFilterItem {
    String Id { get; };
    String Name { get; };
    IIconInfo Icon { get; };
}

interface IFilters {
    String CurrentFilterId { get; set; };
    IFilterItem[] GetFilters();
}
```

The extension specifies the text for these filters, and gives them each a unique
ID. It is also able to specify what the "default" filter is, with whatever the
initial value of `CurrentFilterId` is.

When DevPal calls `GetItems`, the extension can filter the list of items based
on the selected filter. If the user changes the filter in the UI, DevPal will
set `CurrentFilterId` to the ID of the selected filter, and call `GetItems`
again.

For example:

* the GitHub extension might provide filters for "Issues", "Pull Requests", and
  "Repositories". When the user selects "Issues", the GitHub extension will only
  return issues in the list of items.
* The Spotify extension may want to provide filters for "Playlists", "Artists",
  "Albums", 'Podcasts'. When the user selects "Artists", the Spotify extension
  will only return artists in the list of items.

<!-- ##### Special considerations for Top-level `IListItem`s

For the most part, the ListItem's that are returned through `ICommandProvider`'s
`TopLevelCommands()` call are treated just like any other list items. There are
a couple caveats, however:

* `Tags` will not be displayed.
* `Details` will not be auto-expanded (if the provider is `Frozen=false`)
* The `Section` tag is always ignored.
* `TextToSuggest` is always ignored

For command providers that are `Frozen = true`, there are additional caveats
applied to top-level `IListItem`s:

* We won't display any context menu commands for these entries
* We won't display the Details for these entries (nor the context action to show
  details)
* Icons which are a `IRandomAccessStream` will not work as expected.
* If you create a top-level `IListItem` that implements `IFallbackHandler`,
  DevPal will treat your `ICommandProvider` as fresh, never frozen, regardless
  of the value of `Frozen` you set.

Again: this only applies to the top-level list items of frozen command
providers. Once the command provider is instantiated and running, `IListItem`s
on nested pages will all work exactly as expected. -->

#### Content Pages

Content pages are used for extensions that want to display richer content than
just a list of commands to the user. These pages are useful for displaying
things like documents and forms. You can mix and match different types of
content on a single page, and even nest content within other content.

```csharp
[uuid("b64def0f-8911-4afa-8f8f-042bd778d088")]
interface IContent requires INotifyPropChanged {
}

interface IFormContent requires IContent {
    String TemplateJson { get; };
    String DataJson { get; };
    String StateJson { get; };
    ICommandResult SubmitForm(String inputs, String data);
}

interface IMarkdownContent requires IContent {
    String Body { get; };
}

interface ITreeContent requires IContent, INotifyItemsChanged {
    IContent RootContent { get; };
    IContent[] GetChildren();
}

interface IContentPage requires IPage, INotifyItemsChanged {
    IContent[] GetContent();
    IDetails Details { get; };
    IContextItem[] Commands { get; };
}
```

Content pages may also have a `Details` property, which will be displayed in
the same way as the details for a list item. This is useful for showing
additional information about the page, like a description, a preview of a file,
or a link to more information.

Similar to the `List` page, the `Commands` property is a list of commands that the
user can take on the page. These are the commands that will be shown in the "More
actions" flyout. Unlike the `List` page, the `Commands` property is not
associated with any specific item on the page, rather, these commands are global
to the page itself.

##### Markdown Content

This is a block of content that displays text formatted with Markdown. This is
useful for showing a lot of information in a small space. Markdown provides a
rich set of simple formatting options.

![](./markdown-mock.png)


An example markdown page for an issue on GitHub:

```cs
class GitHubIssue {
    string Title;
    string Url;
    string Body;
    string Author;
    string[] Tags;
    string[] AssignedTo;
}
class GithubIssuePage: Microsoft.CommandPalette.Extensions.Toolkit.ContentPage {
    private readonly MarkdownContent issueBody;
    public GithubIssuePage(GithubIssue issue)
    {
        Commands = [ new CommandContextItem(new Microsoft.CommandPalette.Extensions.Toolkit.OpenUrlCommand(issue.Url)) ];
        Details = new Details(){
            Title = "",
            Body = "",
            Metadata = [
                new Microsoft.CommandPalette.Extensions.Toolkit.DetailsTags(){
                    Key = "Author",
                    Tags = [new Tag(issue.Author)]
                },
                new Microsoft.CommandPalette.Extensions.Toolkit.DetailsTags(){
                    Key = "Assigned To",
                    Tags = issue.AssignedTo.Select((user) => new Tag(user)).ToArray()
                },
                new Microsoft.CommandPalette.Extensions.Toolkit.DetailsTags(){
                    Key = "Tags",
                    Tags = issue.Tags.Select((tag) => new Tag(tag)).ToArray()
                }
            ]
        };

        issueBody = new MarkdownContent(issue.Body);
    }

    public override IContent[] GetContent() => [issueBody];
}
```

> [!NOTE]
> A real GitHub extension would likely load the issue body asynchronously. In
> that case, the page could start a background thread to fetch the content, then
> raise the ItemsChanged to signal the host to retrieve the new `IContent`.

##### Form Content

Forms allow the user to input data to the extension. This is useful for
actions that might require additional information from the user. For example:
imagine a "Send Teams message" action. This action might require the user to
input the message they want to send, and give the user a dropdown to pick the
chat to send the message to.

![](./form-page-prototype.png)

Form content is powered by [Adaptive Cards](https://adaptivecards.io/). This
allows extension developers a rich set of controls to use in their forms. Each
page can have as many forms as it needs. These forms will be displayed to the
user as separate "cards", in the order they are returned by the extension.

The `TemplateJson`, `DataJson`, and `StateJson` properties should be a JSON
string that represents the Adaptive Card to be displayed to the user.

When the user submits the form, the `SubmitForm` method will be called with the
JSON payload of the form. The extension is responsible for parsing this payload
and acting on it.


### Other types

The following are additional type definitions that are used throughout the SDK.

#### `ContextItem`s

This represents a collection of items that might appear in the `MoreCommands`
flyout. Mostly, these are just commands and separators.

If an `ICommandContextItem` has `MoreCommands`, then when it's invoked, we'll
create a sub-menu with those items in it.

#### Icons - `IconInfo` and `IconData`

`IconData` is a wrapper type for passing information about an icon to
DevPal. This allows extensions to specify apps in a variety of ways, including:

* A URL to an image on the web or filesystem
* A string for an emoji or Segoe Fluent icon
* A path to an exe, dll or lnk file, to extract the icon from
* A `IRandomAccessStreamReference` to raw image data. This would be for
  extensions that want to pass us raw image data, which isn't necessarily a file
  which DevPal can load itself.

When specifying icons, elements can specify both the light theme and dark theme
versions of an icon with `IconInfo`.

<!-- In .CS because it's manually added to the idl -->
```cs
struct IconData {
    IconData(String iconString);
    static IconData FromStream(Windows.Storage.Streams.IRandomAccessStreamReference stream);

    String Icon { get; };
    Windows.Storage.Streams.IRandomAccessStreamReference Data { get; };
}
struct IIconInfo {
    IIconInfo(String iconString);
    IIconInfo(IconData lightIcon, IconData darkIcon);

    IconData Light { get; };
    IconData Dark { get; };
}
```

Terminal already has a robust arbitrary string -> icon loader that we can easily
reuse for this. DevPal will only fall back to the `Data` member if the `Icon`
member is null or the empty string.

As a future consideration, we may also consider supporting a base64 encoded
image in the `Icon` member. Base64 doesn't include `:`, `.` or `\`, the presence
of any of which would indicate the string is probably a URI, not base64 data.

#### `OptionalColor`

We declare our own `Color` struct to avoid depending on `Windows.UI.Color` and
to avoid passing around unclothed `uint32s`.

```c#
struct Color
{
    UInt8 R;
    UInt8 G;
    UInt8 B;
    UInt8 A;
};

struct OptionalColor
{
    Boolean HasValue;
    Microsoft.CommandPalette.Extensions.Color Color;
};
```

We also define `OptionalColor` as a helper struct here. Yes, this is also just
an `IReference<Color>`. However, `IReference` has some weird ownership semantics
that just make it a pain for something as simple as "maybe this color doesn't
have a value set".

#### `Details`

This represents additional information that can be displayed about an action or
item. These can be present on both List pages and Markdown pages. For a List
page, each element may have its own details. For a Markdown page, the details
are global to the page.

This gif includes a mockup of what the details might look like on a list of
apps. The details have a title and a hero image, which the action has set to the
app's icon.

![](https://miro.medium.com/v2/resize:fit:720/format:webp/1*Nd5fvJM8LUQ1w3DAWN-pvA.gif)

(However, the buttons in the gif for "Open", "Uninstall", etc., are not part of
the `Details`, they are part of the "more commands" dropdown. **It's a mockup**)

<!-- This block needs to appear in the idl _before_ IListItem, but from a doc
storytelling standpoint, that doesn't make sense. We've secretly made it a `C#`
block, and the generator will pull this into the file first.   -->

```c#
interface ITag {
    IIconInfo Icon { get; };
    String Text { get; };
    OptionalColor Foreground { get; };
    OptionalColor Background { get; };
    String ToolTip { get; };
};

[uuid("6a6dd345-37a3-4a1e-914d-4f658a4d583d")]
interface IDetailsData {}

[contract(Microsoft.CommandPalette.Extensions.ExtensionsContract, 1)]
enum ContentSize
{
    Small = 0,
    Medium = 1,
    Large = 2,
};

interface IDetailsElement {
    String Key { get; };
    IDetailsData Data { get; };
}
interface IDetails {
    IIconInfo HeroImage { get; };
    String Title { get; };
    String Body { get; };
    IDetailsElement[] Metadata { get; };
}
interface IDetailsTags requires IDetailsData {
    ITag[] Tags { get; };
}
interface IDetailsLink requires IDetailsData {
    Windows.Foundation.Uri Link { get; };
    String Text { get; };
}
interface IDetailsCommands requires IDetailsData {
    ICommand[] Commands { get; };
}
[uuid("58070392-02bb-4e89-9beb-47ceb8c3d741")]
interface IDetailsSeparator requires IDetailsData {}
```

#### `INotifyPropChanged`

You may have noticed the presence of the `INotifyPropChanged` interface on
`ICommand`. Typically this would be a `INotifyPropertyChanged` event from XAML.
However, we don't want to require that developers use XAML to create extensions.
So we'll provide a simple `PropertyChanged` event that developers can use to
notify DevPal that a property has changed.

<!-- In .cs because it's manually added to the interface -->
```cs
interface INotifyPropChanged {
    event Windows.Foundation.TypedEventHandler<Object, PropChangedEventArgs> PropChanged;
}
runtimeclass PropChangedEventArgs {
    String PropName { get; };
}
interface INotifyItemsChanged {
    event Windows.Foundation.TypedEventHandler<Object, ItemsChangedEventArgs> ItemsChanged;
}
runtimeclass ItemsChangedEventArgs {
    Int32 TotalItems { get; };
}
```

It's basically exactly the event from XAML. I've named it `PropChanged` to avoid
prevent confusion with the XAML version.

[TODO!api-review]: can we do some trickery in the `idl` to have this PropertyChanged be _literally the same as the XAML one_? So that if there's both in a dll, they get merge into one?

#### `ICommandProvider`

This is the interface that an extension must implement to provide commands to DevPal.

```csharp
interface ICommandSettings {
    IContentPage SettingsPage { get; };
};

interface IFallbackHandler {
    void UpdateQuery(String query);
};

interface IFallbackCommandItem requires ICommandItem {
    IFallbackHandler FallbackHandler{ get; };
    String DisplayTitle { get; };
};

interface IFallbackCommandItem2 requires IFallbackCommandItem {
    String Id { get; };
};

interface ICommandProvider requires Windows.Foundation.IClosable, INotifyItemsChanged
{
    String Id { get; };
    String DisplayName { get; };
    IIconInfo Icon { get; };
    ICommandSettings Settings { get; };
    Boolean Frozen { get; };

    ICommandItem[] TopLevelCommands();
    IFallbackCommandItem[] FallbackCommands();

    ICommand GetCommand(String id);

    void InitializeWithHost(IExtensionHost host);
};
```

`TopLevelCommands` is the method that DevPal will call to get the list of actions
that should be shown when the user opens DevPal. These are the commands that will
allow the user to interact with the rest of your extension. They can be simple
actions, or they can be pages that the user can navigate to.

`TopLevelCommands` returns a list of `ICommandItem`s. These are basically just a
simpler form of `IListItem`, which can be displayed even as a stub (as described
in [Caching](#caching)), before the extension process is loaded.

The `INotifyItemsChanged` interface can be used to let DevPal know at runtime
that the list of top-level command items has changed. This can be used for
something like an extension that might require the user to login before
accessing certain pages within the extension. Command Providers which are
`Frozen=true` can also use this event to change their list of cached commands,
since the only time an extension can raise this event is when it's already
running.

`Id` is only necessary to set if your extension implements multiple providers in
the same package identity. This is an uncommon scenario which most developers
shouldn't need to worry about. If you do set `Id`, it should be a stable string
across package versions. DevPal will use this Id for tracking settings for each
provider within a package. Changing this string will result in the user's
settings for your extension being lost.

#### Fallback commands

Providers may also specify a set of `FallbackCommands`[^2]. These are special
top-level items which allow extensions to have dynamic top-level items which
respond to the text that the user types on the main list page.

These are implemented with a special `IFallbackHandler` interface. This is an
object that will be informed whenever the query changes in List page hosting it.
This is commonly used for commands that want to allow the user to search for
something that they've typed that doesn't match any of the commands in the list.

For example, if the user types "What's the weather?":
* the Copilot action might want to be able to update their own action's `Name`
  to be "Ask Copilot 'What's the weather'?".
* The Store application may want to show a "Search the Store for 'weather'" action.
* And of course, the SpongeBot extension will want to update its name to "wHaT's
  tHe wEaThEr?".

This also gives the action an opportunity to know what the query was before the
the page is navigated to.

Fallback commands will be shown in the top-level search results, even if the
query doesn't match their `Title`/`Subtitle`, unless their `Title` is empty, in
which case they won't be shown. This allows for:
* Fallback items that have dynamic names in response to the search query, but
  not restricted to the query.
* Fallback items that are hidden until the user types something

As an example, here's how a developer might implement a fallback action that
changes its name to be mOcKiNgCaSe.

```cs
public class SpongebotPage : Microsoft.CommandPalette.Extensions.Toolkit.MarkdownPage, IFallbackHandler
{
    // Name, Icon, IPropertyChanged: all those are defined in the MarkdownPage base class
    public SpongebotPage()
    {
        this.Name = "";
        this.Icon = new("https://imgflip.com/s/meme/Mocking-Spongebob.jpg");
    }
    public void UpdateQuery(string query) {
        if (string.IsNullOrEmpty(query)) {
            this.Name = "";
        } else {
            this.Name = ConvertToAlternatingCase(query);
        }
    }
    static string ConvertToAlternatingCase(string input) {
        StringBuilder sb = new StringBuilder();
        for (var i = 0; i < input.Length; i++)
        {
            sb.Append(i % 2 == 0 ? char.ToUpper(input[i]) : char.ToLower(input[i]));
        }
        return sb.ToString();
    }
    public override string Body() {
        var t = _GenerateMeme(this.Name); // call out to imgflip APIs to generate the meme
        t.ConfigureAwait(false);
        return t.Result;
    }
}
internal sealed class SpongebotCommandsProvider : CommandProvider
{
    public ICommandItem[] TopLevelCommands() => [];
    public IFallbackCommandItem[] FallbackCommands()
    {
        var spongebotPage = new SpongebotPage();
        var listItem = new FallbackCommandItem(spongebotPage);
        // ^ The FallbackCommandItem ctor will automatically set its FallbackHandler to the
        // Command passed in, if the command implements IFallbackHandler
        return [ listItem ];
    }
}
```

`Microsoft.CommandPalette.Extensions.Toolkit.FallbackCommandItem` in the SDK helpers will automatically set
the `FallbackHandler` property on the `IFallbackCommandItem` to the `Command` it's
initialized with, if that command implements `IFallbackHandler`. This allows the
action to directly update itself in response to the query. You may also specify
a different `IFallbackHandler`, if needed.

We'll include specific affordances within the DevPal settings to allow the user
to configure which top-level fallbacks are enabled, and in what order. This will
give the user greater control over the apps that can respond to queries that
don't match any of the commands in the list.

If an extension's own list page wants to implement a similar fallback mechanism
- it's free to use `IDynamicListPage` to listen for changes to the query and
have its own ListItem it updates manually.

> [!IMPORTANT]
> If your extension has top-level `FallbackCommandItem`s, then
> DevPal will treat your `ICommandProvider` as fresh, never frozen, regardless
of the value of `Frozen` you set.

The `DisplayTitle` property allows the user to see a descriptive name for the
command, without the context of what's been typed. This property is what devpal
will show to the user in the settings for your application.

For example: a "Search the Web" command would just set its `DisplayTitle` to    
"Search the web", but the `UpdateQuery` method might change the title to "Search
the web for {searchText}"

##### `GetCommand`

`GetCommand` is a method that DevPal can use to shortcut loading a command, for
frozen command providers. If a top-level command is assigned an `Id` by the
extension author, DevPal will use `GetCommand` as a first-resort to instantiate
that command.

For command providers that have multiple top-level commands, this can be a
helpful short-circuit. The extension won't need to construct instances of all
the `IListItem`s for all its top-level commands. Instead, the extension can just
instantiate the requested one.

##### Settings

Extensions may also want to provide settings to the user. They can do this by
implementing the `ICommandSettings` interface. This interface has a single
property, `SettingsPage`, which is a `FormPage`. (We're adding the layer of
abstraction here to allow for further additions to `ICommandSettings` in the
future.)

In the DevPal settings page, we can then link to each extension's given settings
page. As these pages are just `FormPage`s, they can be as simple or as complex
as the extension developer wants, and they're rendered and interacted with in
the same way.

We're then additionally going to provide a collection of
[settings helpers](#settings-helpers) for developers in the helper SDK. This
should allow developers to quickly work to add settings, without mucking around
in building the form JSON themselves.

## Helper SDK Classes

As a part of the `Microsoft.CommandPalette.Extensions` namespace, we'll provide a set of
default implementations and helper classes that developers can use to make
authoring extensions easier.

### Default implementations

We'll provide default implementations for the following interfaces:

* `IInvokableCommand`
* `IListItem`
* `ICommandContextItem`
* `ICommandResult`
* `IGoToPageArgs`
* `IChangeQueryArgs`
* `ISeparatorContextItem`
* `ISeparatorFilterItem`
* `IFilter`
* `IListPage`
* `IMarkdownPage`
* `IFormPage`
* `IDetailsTags`
* `IDetailsLink`
* `IDetailsSeparator`

This will allow developers to quickly create extensions without having to worry
about implementing every part of the interface. You can see that reference
implementation in
`extensionsdk\Microsoft.CommandPalette.Extensions.Toolkit.Lib\DefaultClasses.cs`.

In addition to the default implementations we provide for the interfaces above,
we should provide a set of helper classes that make it easier for developers to
write extensions.

For example, we should have something like:

```cs
class OpenUrlCommand(string targetUrl, CommandResult result) : Microsoft.CommandPalette.Extensions.Toolkit.InvokableCommand {
    public OpenUrlCommand()
    {
        Name = "Open";
        Icon = new("\uE8A7"); // OpenInNewWindow
    }
    public CommandResult Invoke() {
        Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
        return result;
    }
}
```

Then, the **entire** Hacker News example from above becomes the following. Note
that no longer do we need to add additional classes for the actions. We just use
the helper:

```cs
class NewsListItem : Microsoft.CommandPalette.Extensions.Toolkit.ListItem {
    private NewsPost _post;
    public NewsListItem(NewsPost post)
    {
        _post = post;
        Title = post.Title;
        Subtitle = post.Url;
    }
    public IContextItem[] Commands => [
        new CommandContextItem(new OpenUrlCommand(post.Url, CommandResult.KeepOpen)),
        new CommandContextItem(new OpenUrlCommand(post.CommentsUrl, CommandResult.KeepOpen){
            Name = "Open comments",
            Icon = "\uE8F2" // ChatBubbles
        })
    ];
    public ITag[] Tags => [ new Tag(){ Text=post.Poster, new Tag(){ Text=post.Points } } ];
}
class HackerNewsPage: Microsoft.CommandPalette.Extensions.Toolkit.ListPage {
    public HackerNewsPage()
    {
        Loading = true;
    }
    IListItem[] GetItems(String query) {
        List<NewsItem> items = /* do some RSS feed stuff */;
        this.IsLoading = false;
        return items
                .Select((post) => new NewsListItem(post))
                .ToArray();
    }
}
```
### Using the Clipboard

Typically, developers would be expected to use the
`Clipboard` class from the `Windows.ApplicationModel.DataTransfer` namespace.
However, this class comes with restrictions around the ability to call it from a
background thread. Since extensions are always running in the background, this
presents persistent difficulties.

The extension toolkit provides `ClipboardHelper` for this purpose. Its methods
create the required STA work automatically, so extension code does not need to
create a foreground window or manage a clipboard thread:

```cs
ClipboardHelper.SetText("text");
ClipboardHelper.SetRtf("plain text", rtfText);
ClipboardHelper.SetImage(RandomAccessStreamReference.CreateFromStream(stream));
ClipboardHelper.SetContent(dataPackage);
```

`SetText` and `SetRtf` use the Win32 clipboard formats directly. `SetImage`
accepts a `RandomAccessStreamReference` containing an image and writes it as
the standard bitmap clipboard format. `SetContent` accepts a `DataPackage` for
other Windows clipboard formats. Clipboard ownership and bounded retries are
handled by the helper. Clipboard access can still fail when another process
owns the shared clipboard, so callers should treat clipboard operations as
best-effort and surface their own user-facing error when appropriate.

### Settings helpers

The DevPal helpers library also includes a set of helpers for building settings
pages for you. This lets you define a `Settings` object as a collection of
properties, controlled by how they're presented in the UI. The helpers library
will then handle the process of turning those properties into a `IForm` for you.

As a complete example: Here's a sample of an app which defines a pair of
settings (`onOff` and `whatever`) in their `MyAppSettings` class.
`MyAppSettings` can be responsible for loading or saving the settings however
the developer best sees fit. They then pass an instance of that object to the
`MySettingsPage` class they define. In `MySettingsPage.Forms`, the developer
doesn't need to do any work to build up the Adaptive Card JSON at all. Just call
`Settings.ToForms()`. The generated form will call back to the extension's code
in `SettingsChanged` when the user submits the `IForm`. At that point, the
extension author is again free to do whatever they'd like - store the json
wherever they want, use the updated values, whatever.

```cs
class MyAppSettings {
    private readonly Helpers.Settings _settings = new();
    public Helpers.Settings Settings => _settings;

    public MyAppSettings() {
        // Define the structure of your settings here.
        var onOffSetting = new Helpers.ToggleSetting("onOff", "Enable feature", "This feature will do something cool", true);
        var textSetting = new Helpers.TextSetting("whatever", "Text setting", "This is a text setting", "Default text");
        _settings.Add(onOffSetting);
        _settings.Add(onOffSetting);
    }
    public void LoadSavedData()
    {
        // Possibly, load the settings from a file or something
        var persistedData = /* load the settings from file */;
        _settings.LoadState(persistedData);
    }
    public void SaveSettings()
    {
        /* You can save the settings to the file here */
        var mySettingsFilePath = /* whatever */;
        string mySettingsJson = mySettings.Settings.GetState();
        // Or you could raise an event to indicate to the rest of your app that settings have changed.
    }
}

class MySettingsPage : Microsoft.CommandPalette.Extensions.Toolkit.FormPage
{
    private readonly MyAppSettings mySettings;
    public MySettingsPage(MyAppSettings s) {
        mySettings = s;
        mySettings.Settings.SettingsChanged += SettingsChanged;
    }
    public override IForm[] Forms() {
        // If you haven't already:
        mySettings.Settings.LoadSavedData();
        return mySettings.Settings.ToForms();
    }

    private void SettingsChanged(object sender, Settings args)
    {
        /* Do something with the new settings here */
        var onOff = _settings.GetSetting<bool>("onOff");
        ExtensionHost.LogMessage(new LogMessage() { Message = $"MySettingsPage: Changed the value of onOff to {onOff}" });

        // Possibly even:
        mySettings.SaveSettings();
    }
}

// elsewhere in your app:

MyAppSettings instance = /* Up to you how you want to pass this around.
                            Singleton, dependency injection, whatever. */
var onOff = instance.Settings.Get("onOff");

```

## Advanced scenarios

### Status messages

<img src="./grid-actions-mock.png" height="300px" /> <img src="./grid-status-loading-mock.png" height="300px" /> <img src="./grid-status-success-mock.png" height="300px" />

Extensions will want to be able to communicate feedback to the user, based on
what's going on inside the extension.

Consider a `winget` extension that allows the user to search for and install
packages. When the user starts an install, the extension should be able to show
a progress bar for the install, and then show a success or error message to the
user, depending on the result.

To do so, extensions can make use of the `IExtensionHost` interface. This is an
object which extensions shouldn't implement themselves. Rather, this is
implemented by the host app itself. On this class is the `ShowStatus` &
`HideStatus` methods.

Calling `ShowStatus` will display a given message to the user in the status area
of the UI. The extension can provide an info/success/warning/error state to
colorize the message. The extension can also provide progress info in the
message.

When the extension wants to hide the message, they can call `HideStatus`,
passing the same message object to the method. The host app will keep a log of
all status's written to it, so a user can alway view old messages once they've
been hidden. The message also conforms to `INotifyPropChanged`, so extensions
can modify an existing message if they'd like to. This is recommended, rather
than writing lots of individual updates as separate messages.

```c#
enum MessageState
{
    Info = 0,
    Success,
    Warning,
    Error,
};

enum StatusContext
{
    Page,
    Extension
};

interface IProgressState requires INotifyPropChanged
{
    Boolean IsIndeterminate { get; };
    UInt32 ProgressPercent { get; };
};

interface IStatusMessage requires INotifyPropChanged
{
    MessageState State { get; };
    IProgressState Progress { get; };
    String Message { get; };
    // TODO! Icon maybe? Work with design on this
};

interface ILogMessage
{
    MessageState State { get; };
    String Message { get; };
};

interface IExtensionHost
{
    Windows.Foundation.IAsyncAction ShowStatus(IStatusMessage message, StatusContext context);
    Windows.Foundation.IAsyncAction HideStatus(IStatusMessage message);

    Windows.Foundation.IAsyncAction LogMessage(ILogMessage message);
};
```

There's also a `LogMessage` method provided by the `IExtensionHost` interface.
This is useful for apps that want to write to the debug log of the host app
itself. These are for messages that wouldn't otherwise be visible to the user,
but may be helpful for debugging purposes.

`IExtensionHost` is implemented by the hosting app itself. It is passed to a
command provider on startup, when the host app first connects to the extension.
For apps which use the helpers library, this will be managed for them. Consumers
of the helpers lib can simply call `Helpers.ExtensionHost.Host` to get the
instance from the host app.

[TODO!]: I'm marking these methods async right now, to force extension authors
to remember that these are x-proc calls, and should be treated asynchronously.
Should the other properties be async too?

### Rendering of ICommandItems in Lists and Menus

When displaying a list item:
* The icon is `ICommandItem.Icon ?? ICommandItem.Command.Icon`
* The title is `ICommandItem.Title ?? ICommandItem.Command.Name`
* The Subtitle is `ICommandItem.Subtitle`
* The text displayed for the default action (<kbd>↲</kbd>) is `ICommandItem.Command.Name`

When displaying a command context menu item:
* The icon is `ICommandItem.Icon ?? ICommandItem.Command.Icon`
* The text is `ICommandItem.Title ?? ICommandItem.Command.Name`
* The tooltip is `ICommandItem.Subtitle`

When displaying a `IListItem`'s default `Command` as a context item, we'll make a new
```cs
ICommandContextItem(){
    Command = ICommandItem.Command,
    MoreCommands = null,
    Icon = Command.Icon, // use icon from command, not list item
    Title = Command.Name, // Use command's name, not list item
    Subtitle = IListItem.Title, // Use the title of the list item as the tooltip on the context menu
    IsCritical = false,
}
```

If a `ICommandItem` in a context menu has `MoreCommands`, then activating it will open a submenu with those items.
If a `ICommandItem` in a context menu has `MoreCommands` AND a non-null `Command`, then activating it will open a submenu with the `Command` first (following the same rules above for building a context item from a default `Command`), followed by the items in `MoreCommands`.

When displaying a page:
* The title will be `IPage.Title ?? ICommand.Name`
* The icon will be `ICommand.Icon`

## Addenda I: API additions (ICommandProvider2)

In experiments with extending our API, we've found some quirks with the way
that we use WinRT's metadata-based marshalling (MBM). Typically, you'd add
another contract version, add the new runtimeclass under the new contract
version, and then have the client app just check if that contract is available.

However, we're not using `runtimeclass`es that are exposed from the extensions.
Everything is being transferred over MBM, based on the
`Microsoft.CommandPalette.Extensions.winmd`. And out-of-proc MBM has some
limitations. You can essentially only have a linear chain of requires for
extension interfaces.

> E.g. if it implements `IWidget2` and `IWidget2 requires IWidget`, and the object's `GetRuntimeClassName` gives `IWidget2`, we know to look at `IWidget2` directly and `IWidget` due to requires. 
>
> The unfortunate thing for the developer experience when authoring an extension with cppwinrt/CsWinRT implementations of interfaces, is they implement each interface separately. So the `IInspectable::GetRuntimeClassName` method inherited by `Interface1` gives `"Interface1"` and the method inherited by `Interface2` gives `"Interface2"`. 
>
> Only one of these interfaces can be what the object responds to with a QI for `IInspectable`, and that's the implementation that MBM calls.

That means we can't just add another interface easily. But what we can do:

> It might be possible to prefill the cache with the interfaces in question by
> marshaling objects that implement each of the interfaces in a way that
> registration-free MBM can work with. 
> 
> E.g. to keep it simple, marshal an
> instance of a separate implementation class per interface that "implements"
> each interface

So that's exactly what we're going to do, because it works. As an example,
we're going to add the following interface to our API:

```csharp
interface IExtendedAttributesProvider
{
    Windows.Foundation.Collections.IMap<String, Object> GetProperties();
};

interface ICommandProvider2 requires ICommandProvider
{
    Object[] GetApiExtensionStubs();
};
```

`IExtendedAttributesProvider` is just a simple interface, indicating that there's some
property bag of additional values that the host could read. We're starting with
this, because it's a helpful tool for us to add arbitrary properties to object
in an experimental fashion. We can continue to add more things we read from
this property set, without breaking the ABI.

As an example, `ICommand` proves uniquely challenging to extend, because it has
both the `IInvokableCommand` and `IPage` family trees of interfaces which
extend from it. Typically, it would be impossible for a class to be defined as

```cs
class MyCommandWithProperties : IInvokableCommand, IExtendedAttributesProvider { ... }
```

because Command Palette would only ever see the _first_ interface
(`IInvokableCommand`) via MBM, and would never be able to check if an extension
object was an `IExtendedAttributesProvider`. But a class defined like

```cs
class CommandWithOnlyProperties : IExtendedAttributesProvider { ... }
```

will populate the WinRT type cache in Command Palette with the type information
for `ICommandWithProperties`. In fact, if Command Palette has the
`IExtendedAttributesProvider` type info in its cache, and then later receives a new
`MyCommandWithProperties` object, it'll actually be able to know that
`MyCommandWithProperties` is an `IExtendedAttributesProvider`. WinRT is just weird
like that some times.

`ICommandProvider2` is where the magic happens. This is a _linear_ addition to
`ICommandProvider`, which merely adds a method to return a set of objects.
Extensions can implement that method, by returning out stub implementations of
all the future additions to the API that we may add. In so doing, CmdPal will
be able to ask each extension for these stubs, pre-load the type cache for each
extension, and then never have to worry in the future.

As an example:

```cs
public partial class SamplePagesCommandsProvider : CommandProvider, ICommandProvider2 {
    public SamplePagesCommandsProvider() {
        DisplayName = "Sample Pages Commands";
        Icon = new IconInfo("\uE82D");
    }
    public override ICommandItem[] TopLevelCommands() {
        return [
            new CommandItem(new SamplesListPage()) { Title = "Sample Pages", Subtitle = "View example commands" },
        ];
    }

    // Here is where we enable support for future additions to the API
    public object[] GetApiExtensionStubs() {
        return [new SupportCommandsWithProperties()];
    }
    private sealed partial class SupportCommandsWithProperties : IExtendedAttributesProvider {
        public IDictionary<string, object>? GetProperties() => null;
    }
}

```

Fortunately, we can put all of that (`GetApiExtensionStubs`,
`SupportCommandsWithProperties`) directly in `Toolkit.CommandProvider`, so
developers won't have to do anything. The toolkit will just do the right thing
for them.

## Addenda II: Commands with Parameters

Extensions will often want to provide commands that accept parameters from the
user.

To support this, we're adding a new page type. The `IParametersPage` is a page
that allows an extension to define a set of parameters that the user can fill.
These parameters can be of different types, such as:
* Labels: static text that provides context or instructions.
* String parameters: text input fields where the user can type a string.
* Command parameters: interactive fields that allow the user to select from a
  list of predefined commands, or just press a button to select an input.

Interleaving labels with parameters allows extensions to create rich, guided
input forms for their commands. These are a more lightweight solution than the
current adaptive card content. 

```csharp
[uuid("a2590cc9-510c-4af7-b562-a6b56fe37f55")]
interface IParameterRun requires INotifyPropChanged
{
};

interface ILabelRun requires IParameterRun
{
    String Text{ get; };
};

interface IParameterValueRun requires IParameterRun
{
    String PlaceholderText{ get; };
    Boolean NeedsValue{ get; }; // TODO! name is weird
};

interface IStringParameterRun requires IParameterValueRun
{
    String Text{ get; set; };

    // TODO! do we need a way to validate string inputs?
};

interface ICommandParameterRun requires IParameterValueRun
{
    String DisplayText{ get; };
    ICommand GetSelectValueCommand(UInt64 hostHwnd);
    IIconInfo Icon{ get; }; // ? maybe

};

interface IParametersPage requires IPage
{
    IParameterRun[] Parameters{ get; };
    IListItem Command{ get; };
};
```

When we open a `IParametersPage`, we will render the `Parameters` in the search
box. We'll move focus to the first `IParameterRun` that is not a `ILabelRun`.
What those interactions looks like depends on the type of `IParameterRun`. 

There are three basic types of inputs: strings, invokable commands, and lists.
Strings are a special case that doesn't require a command to set the value.
Lists and invokable commands are picked based on the type of the
`SelectValueCommand`. Each of these are detailed below. 

When all the parameters have `NeedsValue` set to `false`, we will display a
single item to the user - the `Command` item. 

### String parameters

These are rendered as a text box within the search box. The user can type into
it. Focus is moved to the next parameter when the user presses Enter or tab. 

### Command parameters - Invokable Commands

These are used when the `SelectValueCommand` is an `IInvokableCommand`.

These are rendered as a button within the search box. The button text is
`DisplayText` if it is set. If it is not, we will display the
`PlaceholderText`. If the user clicks the button, we invoke the
`SelectValueCommand` (and ignore the `CommandResult`).

This is good for file pickers, date pickers, color pickers, etc. Anything that
requires a custom UI to pick a value.

When the extension has picked a value, it should set the `NeedsValue` to false. 
The extension can also set the `DisplayText` and `Icon` to reflect the chosen value.

When the user presses enter with the button focused, we will also invoke the
`SelectValueCommand`.

When the user presses tab, we will move focus to the next parameter.

If the `NeedsValue` property is changed to `false` while it's focused, we will
move focus to the next parameter.

### Command parameters - List Commands

These are used when the `SelectValueCommand` is an `IListPage` - both static and
dynamic lists work similarly.

These are rendered as a text box within the search box. When the user focuses
the text box, we will display the items from the `IListPage` in the body of
CmdPal. The user can then type to filter the list. This filtering will work the
same way as any other list page in CmdPal - CmdPal will filter static lists, or
pass the query to a dynamic list.

The items in this list should all be `IListItem` objects with
`IInvokableCommands`. Putting a `IPage` into one of these items will cause the
user to navigate away from the parameters page, which would probably be
unexpected.

When the user picks an item from the list, the extension should handle that
command by bubbling an event up to the `CommandRun`, and setting the `Value`,
`DisplayText`, and `Icon` properties, and setting `NeedsValue` to false.

When the user presses enter with the text box focused, we will invoke the
command of the selected item in the list. 

When the user presses tab, we will move focus to the next parameter.

If the `NeedsValue` property is changed to `false` while it's focused, we will
move focus to the next parameter.

### Examples

Lets say you had a command like "Create a note \${title} in \${folder}".
`title` is a string input, and `folder` is a static list of folders. 

The extension author can then define a `IParametersPage` with four runs in it:
* A `ILabelRun` for "Create a note"
* A `IStringParameterRun` for the `title`
* A `ILabelRun` for "in"
* A `ICommandParameterRun` for the `folder`. The `Command` will be a
  `IListPage`, where the items are possible folders

In this example, the user can pick the "create note" command, then type the
title, hit enter/tab, and then pick a folder from the list, then hit enter to
run the command.

Samples for the parameters page are implemented over in 
[the sample extension](../../ext/SamplePagesExtension/Pages/ParameterSamples.cs)


## Addenda III: Rich Search (DRAFT)

> [!NOTE]
> _Mike_: Rich search and parameters were prototyped together, but ultimately we used two different solutions. 
>
> Currently, we have a dummy implementation of draft C (ZWSP tokens), but without full API changes. Detailed [below](#nov-2025-status).

Extensions will often want to provide rich search experiences for their users.

This addenda is broken into multiple draft specs currently. These represent
different approaches to the same goals. 

* **A**: [Rich Search Box](./drafts/RichSearchBox-draft-A.md)
* **B**: [Prefix Search](./drafts/PrefixSearch-draft-B.md)
* **C**: [ZWSP tokens](./drafts/PlainRichSearch-draft-C.md)

### Nov 2025 status

As of Nov 2025, we're implementing a simple version of draft C in the host. 

In this version, if the extension implements `IDynamicListPage`, and also
implements `IExtendedAttributesProvider`, then they can set the `TokenSearch`
property. This will enlighten CmdPal to treat ZWSP-separated tokens in the
search text specially. 

For an example, see 
[this sample implementation](../../ext/SamplePagesExtension/Pages/SampleSuggestionsPage.cs).

In my head, I am still leaning towards a more full-featured version of draft C,
but with full CommandItem's in the `ISearchUpdateArgs` instead of just strings.
We'd almost need a new page type to support that, where the extension can add
`ICommandItem`s to the search box directly.

## Addenda IV: Dock bands

The "dock" is another way to surface commands to the user. This is a
toolbar-like window that can be docked to the side of the screen, or floated as
its own window. It enables another surface for extensions to display real-time
information and shortcuts to users.

Bands are powered by the same interfaces as DevPal itself. Extensions can provide
bands via the new `DockBand` property on `ICommandProvider3`.

```csharp
interface ICommandProvider3 requires ICommandProvider2
{
    ICommandItem[] GetDockBands();
};
```

A **Dock Band** is one "strip of items" in the dock. Each band can have multiple
items. This allows an extension to create a strip of buttons that should all be
treated as a single unit. For example, a media player band will want probably
four items:
* one for the previous track
* one for play/pause
* one for next track
* and one to display the album art and track title

`GetDockBands` returns an array of `ICommandItem`s. Each `ICommandItem`
represents one band in the dock. These represent all of the bands that an
extension would allow the user to add to their dock. 

All of the `ICommandItem`s returned from `GetDockBands` **must** have a
`Command` with a non-empty `Id` set. If the `Id` is null or empty, DevPal will
ignore that band.

Bands are not automatically added to the dock. Instead, the user must choose
which bands they want to add. This is done via the DevPal settings page.
Furthermore, bands are not displayed in the list of commands in DevPal itself.
This allows extension authors to create objects that are only intended for the
dock, without cluttering up the main DevPal UI, and vice versa.

DevPal will then create UI in the dock for each band the user has chosen to add.
What that looks like will depend on the `Command` in the `ICommandItem`:
* A `IInvokableCommand` will be rendered as a single button. Think "the
  time/date" button on the taskbar, that opens the notification center.
* A `IListPage` will be rendered as a strip of buttons, one for each `IListItem`
  in the list. Think "media controls" for a music player. 
* A `IContentPage` will be rendered as a single button. Clicking that button
  will open a flyout with that content rendered in it. Think "weather" or "news"
  flyouts.

If the `Command` in the `IListItem`s of a band are pages, then clicking those
buttons will open DevPal to that page, as if it were a flyout from the dock.

The `.Title` property of the top-level `ICommandItem` representing the band will
be used as the name of the band in the settings. So a media player band might
want to set the `Title` to "Contoso Music Player", even if the individual
buttons in the band don't show that title.

Users may also "pin" a top-level command from DevPal into the dock. DevPal will
take care of creating a new band (owned by devpal) with that command in it. This
allows users to add quick shortcuts to their favorite commands in the dock.
Think: pinning an app, or pinning a particular GitHub query. 

Bands are added via ID. An extension may choose to have a TopLevelCommand and a
DockBand with the same `Id`. In this case, if the user pins the TopLevelCommand
to the dock, DevPal will pin the band from `GetDockBands`, rather than creating
a simple pinned command. This allows extension authors to seamlessly have a
top-level command present a palette-specific experience, while also having a
dock-specific experience. In our ongoing media player example, the top-level
command might open DevPal to a full-featured music control page, while the dock
band has simpler buttons on it (without a title/subtitle).

Users may choose to have:
* the orientation of the dock: vertical or horizontal
* the size of the dock
* which bands are shown in the dock
* whether the "labels" (read: `Title` & `Subtitle`) of individual bands are
  shown or hidden.
  - Dock bands will still display the `Title` & `Subtitle` of each item in the
    band as the tooltip on those items, even when the "labels" are hidden. 

### Pinning nested commands to the dock (and top level)

We'll use another command provider method to allow the host to ask extensions
for items based on their ID.

```csharp
interface ICommandProvider4 requires ICommandProvider3
{
    ICommandItem GetCommandItem(String id);
};
```

This will allow users to pin not just top-level commands, but also nested
commands which have an ID. The host can store that ID away, and then later ask
the extension for the `ICommandItem` with that ID, to get the full details of
the command to pin.

This is needed separate from the `GetCommand` method on `ICommandProvider`,
because that method is was designed for two main purposes:

* Short-circuiting the loading of top-level commands for frozen extensions. In
  that case, DevPal would only need to look up the actual `ICommand` to perform
  it. It wouldn't need the full `ICommandItem` with all the details.
* Allowing invokable commands to navigate using the GoToPageArgs. In that case,
  DevPal would only need the `ICommand` to perform the navigation.

In neither of those scenarios was the full "display" of the item needed. In
pinning scenarios, however, we need everything that the user would see in the UI
for that item, which is all in the `ICommandItem`.

## Addenda V: Extra content types

Extra content types for [Content Pages](#content-pages) views so we can provide extra functionality to the user.

### Image content

Image content is dedicated to displaying a single image. The host will attempt to display the entire
image in the UI or a scaled down preview, while respecting the max width and height. If possible, the host will
provide UI controls to display the image 1:1, save it or copy it to the clipboard.

```csharp
interface IImageContent requires IContent {
    IIconInfo Image { get; };
    Int32 MaxWidth { get; };
    Int32 MaxHeight { get; };
}
```

### Plain text content

Developers can declare that the content is unformatted plain text and provide
hints about how to render it, such as what font to use and whether to
wrap words or not. Users can control the view settings.

```csharp
enum FontFamily
{
    UserInterface,
    Monospace,
};

interface IPlainTextContent requires IContent {
    String Text { get; };
    FontFamily FontFamily { get; };
    Boolean WrapWords { get; };
}
```

## Addenda VI: Adaptive Card Actions

Adaptive Cards supports setting multiple actions on a card. Those actions can be
identified by an `id` property on the action. That `id` is not necessarily
encoded in the JSON payload of the action.

For us to properly support the gammut of AC scenarios, we need to be able to
pass the `id` of the action back to the extension. This is a relatively simple
addition to the `IForm` interface.

```csharp
interface IFormContent2 requires IFormContent {
    ICommandResult SubmitAction(String actionId, String inputs, String data);
}
```

## Addenda VII: Rich content details

Originally, the `IDetails` was designed for just a simple title, image, and
markdown body. However it also makes sense to allow for more complex content in
the details view. This is especially useful for extensions that want to provide
richer inline content in the details view, like a card.

```csharp
interface IDetails2 requires IDetails {
    IContent[] GetContent();
}
```

This is a method, not a property, because we want to explicitly indicate that
the content may be generated when it is requested. 

Should an extension want to indicate that the content has changed, they can
raise a `INotifyPropChanged` event on the `IDetails2` object for the property
name "Content". The host will accept that as a notification that the content has
changed. 

## Addenda IX: Dock label layout hints

Optional attributes exposed through `IExtendedAttributesProvider.GetProperties()`.
Apply to the rendered item: the root of a single-item band, or each `IListPage` child.

### Width values

`DockLabelWidth` is an immutable Toolkit helper with three factories:

- `Dips(double value)`: device-independent pixels.
- `Characters(double value)`: multiples of the `0` glyph width in the target font.
- `Sample(string text)`: literal text measured in the target font; empty text reserves zero.

Numeric values must be finite, non-negative, and no greater than `float.MaxValue`.
Factories reject invalid numbers and null samples.
Helpers serialize widths as primitive attributes; the managed `DockLabelWidth` object does not cross WinRT.

### Toolkit methods

Receiver: `TItem : CommandItem, IExtendedAttributesProvider` (including `ListItem`).
Requires a persistent, writable property bag. All methods return the same `TItem`.

- `SetDockLabelReservations(DockLabelWidth? titleWidth, DockLabelWidth? subtitleWidth)`:
  replace both row reservations; `null` removes the corresponding reservation.
- `ClearDockLabelReservations()`: remove both row reservations; preserve shared limits.
- `SetDockLabelWidthLimits(DockLabelWidth? minimum, DockLabelWidth? maximum)`:
  replace both shared limits; `null` removes the corresponding limit.
- `ClearDockLabelWidthLimits()`: remove both shared limits; preserve row reservations.
- `SetDockLabelTabularDigits(bool enabled = true)`: enable equal-width digits in both rows.
- `SetDockLabelTrailingAlignment(bool enabled = true)`: align both rows to the trailing edge.

Both width arguments are required, including explicit `null` values.
Presentation hints are independent; `enabled: false` removes the corresponding hint.
Number formatting and decimal precision remain the extension's responsibility.

Example: `item.SetDockLabelReservations(DockLabelWidth.Sample("100%"), DockLabelWidth.Sample(localizedSubtitle))`.
Optional cap: `item.SetDockLabelWidthLimits(null, DockLabelWidth.Characters(20))`.

### Attributes

Constants are defined in `WellKnownExtensionAttributes`.
Attribute keys use the prefix `Microsoft.CommandPalette.Dock.`.

| Constant | Key suffix | Value | Measurement font |
| --- | --- | --- | --- |
| `DockTitleWidth` | `TitleWidth` | Width | Title |
| `DockSubtitleWidth` | `SubtitleWidth` | Width | Subtitle |
| `DockMinLabelWidth` | `MinLabelWidth` | Width | Title |
| `DockMaxLabelWidth` | `MaxLabelWidth` | Width | Title |
| `DockLabelTabularDigits` | `TabularDigits` | `bool` | Both rows |
| `DockLabelTrailingAlignment` | `TrailingAlignment` | `bool` | Both rows |

Width encodings:

- `double`: DIPs.
- Invariant number followed by `ch`: character units, including fractional or exponent notation.
- `text:` followed by literal text: sample. For example, `text:12ch` measures the characters `12ch`.
- Unit suffixes and the sample prefix are case-sensitive. Invalid values are ignored.

### Host behavior

- Reservations: measure each enabled row in its own font and text scale.
  Fix the shared label width to the largest valid reservation, clamped by explicit min/max.
- Limits: use the title font for character units and samples.
  Without a row reservation, constrain the content's natural width.
  Equal limits fix the width; a maximum alone permits shrinking.
  Ignore both limits if the resolved minimum exceeds the maximum.
- Defaults: apply only when no enabled row has a valid reservation.
  Minimum 24 DIPs with a title, zero for subtitle-only items; maximum 100 DIPs.
  An explicit limit overrides a conflicting default.
- Visibility: compact mode excludes the subtitle; settings exclude hidden rows.
  Empty displayed text retains its row reservation. Hidden labels reserve no space.
- Samples: independent of displayed text, never rendered or inferred from it.
  Keep samples stable across value updates to avoid resizing.
  Measurements include pixel rounding and are cached until hints, fonts, language,
  direction, text scale, or display scale change.
- Scope: label column only, excluding icons and padding. Vertical docks may shrink below the minimum.
- Overflow: ellipsis, with full text in the tooltip.

### Change notifications

- Width attributes: `PropChanged("DockLabelWidth")`.
- Tabular digits: `PropChanged("DockLabelTabularDigits")`.
- Trailing alignment: `PropChanged("DockLabelTrailingAlignment")`.
- Entire property bag: `PropChanged("Properties")`.
- Helpers notify once after updating all affected keys; unchanged hints do not notify.
- Ordinary `Title` / `Subtitle` updates require no additional hint notification.

## Addenda X: Fallbacks v2

_with credit to [@jiripolasek](https://github.com/jiripolasek), [whose
work](https://github.com/microsoft/PowerToys/commit/d80d09509dce6d50134fcd3cd6a3613ce5d41cdf)
helped inspire this final design_.
  
The original DevPal design required each fallback to return exactly one result.
File search therefore used a nested page. User feedback shows that users want
files, settings, and open windows in the top-level search results.

The word "fallback" describes three scenarios:

1. A **passive command** which can handle arbitrary text, like "Search the web
   for {query}". The host can format and display this without calling the
   extension on every keypress.
2. An **active command** which needs to react to every query, like a command
   line parser that changes its title, icon, or command as the user types. This
   is the behavior of the original `IFallbackHandler`.
3. A **result source** which searches in response to the top-level query and
   returns zero or more items. File search is the obvious example.

Trying to represent all three with `IFallbackHandler.UpdateQuery` has two bad
outcomes. Simple commands pay for an out-of-process call on every keypress, and
search providers are forced to hide all their results behind one command and a
nested page.

This addendum separates those behaviors. It is intended to address the user
feedback in [#38683], [#39010], [#38877], and [#44989].

### Goals

* Let an extension return multiple results directly to the top-level search.
* Keep simple fallbacks out of the cross-process query path.
* Preserve the original query when a result is invoked or opens a page.
* Support slow and remote sources without blocking faster sources.
* Support incremental results and paging.
* Let the host cancel old asynchronous work and reliably reject stale results.
* Preserve source attribution and the order chosen by the extension.
* Keep the WinRT interface inheritance linear for metadata-based marshalling.
* Remain compatible with existing `IFallbackCommandItem` and
  `IFallbackHandler` implementations.

This does not define a common relevance score between extensions. Different
sources have different ideas of what a score means, and mixing those values
would produce unpredictable ordering. A future API could define a common score
contract.

### Overview

The host selects the behavior from the item's interfaces and `QueryHandler`.

There are three "modes" of a fallback:

| Mode | Implementation | Host behavior | Typical examples |
| ---- |---|---|---|
| [Active](#active-fallbacks) | No `IFallbackCommandItem3` | Call the legacy `FallbackHandler.UpdateQuery`. | Existing v1 fallbacks |
| [Passive](#passive-fallbacks) | `IFallbackCommandItem3` with a null `QueryHandler` | Format and match locally. Call `CreateCommand` only on activation. | Web search, ask an assistant, open a URL |
| [Results](#results-fallbacks) | `IFallbackCommandItem3` with a non-null `QueryHandler` | Call `QueryHandler.QueryAsync` and display its returned items. | Files, settings, open windows, remote search |

A provider can return legacy fallbacks, passive commands, and result sources together.
For example, one provider can expose a passive web search command and a result source for browser history.
The host reads `QueryHandler` when it loads the fallback.
The extension must keep this handler unchanged for the lifetime of that fallback.
The host never calls `FallbackHandler.UpdateQuery` on an item that implements `IFallbackCommandItem3`.

### API

```csharp
enum HostMatchKind
{
    None = 0,
    Regex,
};

interface IFallbackQueryArgs requires IExtendedAttributesProvider
{
    String Query { get; };
    String QueryId { get; };
    UInt32 RequestedItemCount { get; };
    String[] LanguageTags { get; };
};

[uuid(4f3ba46e-4d06-4a3e-9464-8b6e9f5b792c)]
interface IFallbackCommandInvocationArgs requires IFallbackQueryArgs
{
};

interface IFallbackCommandResult
{
    String Query { get; };
    String QueryId { get; };
    IListItem[] Items { get; };
    Boolean HasMoreItems { get; };

    Windows.Foundation.IAsyncOperationWithProgress<
        IFallbackCommandResult,
        IFallbackCommandResult> LoadMoreItemsAsync(UInt32 requestedItemCount);
};

interface IFallbackQueryHandler
{
    Windows.Foundation.IAsyncOperationWithProgress<
        IFallbackCommandResult,
        IFallbackCommandResult> QueryAsync(IFallbackQueryArgs args);
};

interface IFallbackCommandItem3 requires IFallbackCommandItem2
{
    String Name { get; };

    String TitleTemplate { get; };
    String SubtitleTemplate { get; };

    HostMatchKind MatchKind { get; };
    String MatchValue { get; };

    IFallbackQueryHandler QueryHandler { get; };

    ICommand CreateCommand(IFallbackCommandInvocationArgs args);
};
```

`ICommandProvider.FallbackCommands()` continues to return
`IFallbackCommandItem[]`. For each returned object, a v2 host checks whether it
also implements `IFallbackCommandItem3`. This is the same pattern the host
already uses to discover `IFallbackCommandItem2`.

The host creates `IFallbackQueryArgs` for each accepted top-level query.
`IFallbackCommandInvocationArgs` extends this context for passive command activation.
`IFallbackCommandResult` describes a complete snapshot and owns its continuation.
`IFallbackQueryHandler` retains its linear inheritance from `IFallbackHandler` for marshalling.
This inheritance does not cause the host to call `UpdateQuery` for v2 fallbacks.

`IFallbackQueryArgs.GetProperties()` is reserved for optional host context that
does not justify a new contract version. Extensions must ignore properties they
do not understand. The initial host does not require any extended properties.

`QueryId` is an opaque ID created by the host. It is unique within the host
session and compared using ordinal string equality. An extension may use it as
a key for query state, but must not parse it or assume that IDs sort in
creation order.

`RequestedItemCount` is a budget, not a requirement to return exactly that many
items. For `QueryAsync`, it is the requested size of the initial snapshot. For
`LoadMoreItemsAsync`, the corresponding argument is the number of additional
items requested. A source may return fewer items, including none. The host must
ignore items beyond the requested budget and may apply a lower display limit.

`LanguageTags` contains the user's preferred display languages in priority
order. A source can use these tags to select the language for results. The
source does not have to use the current culture of the host process.

For passive fallbacks, `Name` supplies the default action label before `CreateCommand` runs.
The returned command must expose the same `ICommand.Name`.
This label is separate from the item's `Title` and its source-attribution `DisplayTitle`.
For result sources, the host ignores `Name`, the templates, `MatchKind`, `MatchValue`, and `CreateCommand`.
Each returned `IListItem` supplies its own display properties and command.

For the sake of clarity, the final complete `IFallbackCommandItem3` interface looks like the following:

```cs
// for IFallbackCommandItem
interface IFallbackHandler {
    void UpdateQuery(String query);
};

// for IFallbackCommandItem3
interface IFallbackQueryHandler
{
    IAsyncOperationWithProgress<IFallbackCommandResult, IFallbackCommandResult> QueryAsync(IFallbackQueryArgs args);
};

public interface IFallbackCommandItem3
{
    // ---- IFallbackCommandItem ----
    IFallbackHandler FallbackHandler{ get; };
    String DisplayTitle { get; };

    // ---- IFallbackCommandItem2 ----
    String Id { get; };

    // ---- IFallbackCommandItem3 ----
    String Name { get; };

    // If this is set, then this is treated as a result source.
    // If it is null, then this is treated as a passive fallback.
    IFallbackQueryHandler QueryHandler { get; };

    // Passive fallbacks use these:
    String TitleTemplate { get; };
    String SubtitleTemplate { get; };
    HostMatchKind MatchKind { get; };
    String MatchValue { get; };

    // Called only after the user activates a passive fallback. This supports both
    // invokable commands and pages.
    ICommand CreateCommand(IFallbackCommandInvocationArgs args);
}
```


### Passive fallbacks

Passive fallbacks implement `IFallbackCommandItem3` and return null from `QueryHandler`.
The host must not call either `IFallbackHandler.UpdateQuery` or
`IFallbackQueryHandler.QueryAsync` for a passive fallback.

For each query, the host creates the display title and subtitle by replacing
every literal `{query}` token in `TitleTemplate` and `SubtitleTemplate`. The
query is inserted as plain text. It is not interpreted as a format string,
regular expression, URI, or markup.

If a template is null or empty, the host uses the corresponding `Title` or
`Subtitle` from the fallback item. While the provider is live, the item remains
observable, so an extension can independently change static state such as "Now
playing". Those independent property changes are not query updates. A cached
passive descriptor is a snapshot and does not receive later property changes.

If `MatchKind` is `Regex`, the host performs a full-string match of `Query`
against `MatchValue`. The initial host limits patterns to 4,096 characters and
uses a timeout no longer than 50 milliseconds. An invalid expression, a
timeout, or a non-match hides the fallback for that query. A host may disable a
pattern which repeatedly fails or times out. Regex matching is performed in the
host process and does not require an extension call.

If `MatchKind` is `None`, there is no additional match filtering. The host's
normal fallback visibility and user settings decide whether to show the item.

The host associates each displayed passive item with the query and internal
query generation that produced it. If the user activates an item after the
top-level query has changed, the host ignores that activation and refreshes the
list. This check is entirely host-side; it does not call the passive fallback
or read query state from it.

Only after that check succeeds does the host call `CreateCommand`, passing the
exact query that produced the displayed item, and invoke or navigate to the
returned command. This is the first time the passive fallback receives that
query. Although `IFallbackCommandInvocationArgs` includes the host's opaque
`QueryId`, the passive fallback receives it only with this activation-time call,
never while the user types.

#### Why `CreateCommand`

An earlier prototype added an `IInvokableCommand2.InvokeWithArgs` method. That
works for invokable commands, but it does not solve the equivalent page
scenario. Consider a passive WinGet fallback: selecting "Search WinGet for
foo" should open its list page with `foo` already in the page's search box.
Pages are navigated to; they do not have an invocation method where the host can
pass additional arguments.

`CreateCommand` handles both cases. It runs only after activation, and it can
return either:

* an `IInvokableCommand` which has captured the query, or
* an `IPage` initialized with the query.

An extension which does not need the query may return the same object as
`ICommandItem.Command`. A result source returns query-specific
commands in its `IListItem`s, so the host does not call the fallback item's
`CreateCommand` for those results.

The host activates passive fallbacks through `CreateCommand`.
Legacy fallbacks without `IFallbackCommandItem3` continue to use `ICommandItem.Command`.
The host keeps the provider ID, fallback ID, exact query, and query ID with each
displayed fallback or result item. This provenance is host state; the host does
not change the extension's item to store it.

This also avoids adding another interface branch to `ICommand`. Out-of-process
metadata-based marshalling behaves best when interfaces form a linear chain.
The same is why formatting, host matching, and the query handler are all on
`IFallbackCommandItem3`, rather than separate
`IFormattedFallbackCommandItem` and `IHostMatchedFallbackCommandItem` interfaces.

### Active fallbacks

Active fallbacks are legacy items that do not implement `IFallbackCommandItem3`.
Their query and activation behavior does not change.
The host calls `FallbackHandler.UpdateQuery` on a worker thread.
The fallback can update its title, subtitle, icon, or command.
On activation, the host uses `ICommandItem.Command`.

`UpdateQuery` cannot be cancelled and has no query ID.
The host continues to accept later property changes from the item.
The cancellation and stale-snapshot rules for result sources do not apply to legacy active fallbacks.

There is no v2 active fallback.
A new extension that needs query-dependent work can return one item from a result source.
This approach supports cancellation and query-specific commands without changes to a shared legacy item.
A passive fallback is sufficient for host-side formatting or activation-time query handling.

### Result sources

A result source implements `IFallbackCommandItem3` and returns a non-null `QueryHandler`.
The host calls this handler's `QueryAsync`, never its inherited `UpdateQuery`.
A result source searches its domain. The host sends it the whole
top-level query and displays the returned `IListItem`s directly on the main
page. The extension does not need to create a nested page merely to expose its
search results.

For example, a file source can return five file items, a settings source can
return two settings items, and an open-window source can return one window. All
eight items can be visible on the top level at the same time.

The host calls result sources concurrently. A slow source must not block a fast
source, and a failure in one source must not remove results from another.

```mermaid
sequenceDiagram
    autonumber
    participant U as User
    participant H as DevPal host
    participant F as File result source
    participant S as Settings result source

    U->>H: Type "display"
    par Query enabled sources
        H->>F: QueryAsync(query, query ID 42)
        H->>S: QueryAsync(query, query ID 42)
    end
    S-->>H: Progress snapshot: 2 settings
    H-->>U: Show settings results
    F-->>H: Progress snapshot: 3 files
    H-->>U: Add file results
    S-->>H: Final snapshot
    F-->>H: Final snapshot: 5 files, HasMoreItems=true
    H-->>U: Replace the file source snapshot
```

#### Snapshots and progress

Every progress value is a complete snapshot for that source and query, not a
delta. The host replaces the previous snapshot from that source. The final
return value is also a complete snapshot.

Snapshots make cross-process recovery straightforward. If a progress event is
lost or coalesced, the next snapshot still describes the complete visible
state. Extensions should return items in their desired order.

When a source publishes a snapshot, the initial host rebuilds the combined
fallback-result list. It does not wait for the other sources to finish.

Extensions should give result commands stable, non-empty IDs when possible.
The host may use those IDs to preserve selection and reuse view models between
snapshots. An item without a stable ID remains valid, but the host may need to
replace it wholesale.

The host keeps `(provider ID, fallback ID, query ID, query)` provenance with
every displayed result. Result commands and pages are created by the source for
that query and must retain any query context they need when invoked. The host
checks the provenance before invoking or navigating to the item.

#### Cancellation and stale results

When the user changes the query, the host cancels the old
`IAsyncOperationWithProgress`. A separate `CancelQuery` API is intentionally
not included. The extension should observe cancellation on the async operation
and stop expensive work as soon as practical.

Cancellation does not guarantee that the operation stops immediately. An
out-of-process source can still report progress or complete after cancellation.
Therefore, every snapshot carries both `Query` and `QueryId`. The host must
reject a snapshot unless both values match the active request for that source.

The same rule applies at activation time. If an old item is invoked after the
query changed, the host ignores the invocation and refreshes the list. It must
not execute an action using a stale query.

The extension must not reuse a result object from one query ID for another
query ID. It may reuse the underlying domain objects and commands.

#### Paging

When a completed query or load-more operation returns `HasMoreItems = true`,
the host may offer or automatically request more items. It calls
`LoadMoreItemsAsync` on that final result object. The host must not load from a
progress snapshot or overlap a query and load-more operation.

The result object stores the continuation state. Progress and the final value
from `LoadMoreItemsAsync` are again complete snapshots, including the
previously returned items. The returned final result owns the next
continuation. At most one query or load-more operation may be active for a
source and query ID at a time.

The host retains the result object on which it called `LoadMoreItemsAsync`
until that operation completes or is cancelled. A progress snapshot may replace
the visible snapshot, but it does not replace the in-flight operation owner.
When the operation completes, continuation ownership transfers to its final
result.

Starting a new top-level query cancels both the original query operation and
any load-more operation. A result keeps its continuation until
`HasMoreItems = false`, cancellation, provider closure, or the host releases
the result. A source may also expire an inactive continuation, in which case a
load-more request returns the current complete snapshot with
`HasMoreItems = false`.

### Rendering and ranking

Result sources are authoritative for matching within their own domain. The host
must not fuzzy-filter their returned items. A semantic or structured result can
be valid even when its title does not contain the query text.

The initial host groups each source's results under an attributed section and
preserves the source's item order. By default, source sections appear after
directly matched top-level commands and applications, and before single-command
fallbacks.

Within a provider, the order returned from `FallbackCommands()` is the default
source order. Across providers, the host uses its normal deterministic provider
order. A user's persisted fallback order overrides both defaults.

The user can configure each fallback independently:

* enabled or disabled,
* placement in the main results or in a dedicated section,
* order relative to other fallback sources,
* minimum query length,
* delay before querying, and
* maximum item count for each request.

The host owns query scheduling and its default settings.
The API does not expose extension-suggested delays or minimum query lengths.
The host can limit user settings and apply its own safety budgets.

Putting a source "in the main results" does not make its private relevance
scores comparable with host results. Until a common scoring contract exists,
the host treats each source as an ordered block and applies host policy to the
block as a whole.

The host displays the provider's `DisplayName` or the fallback's `DisplayTitle`
as source attribution. It must not overwrite an item's subtitle to add that
attribution; the subtitle belongs to the extension.

Items with empty titles are not displayed. A source returns an empty array to
indicate that it has no results. A null item, duplicate stable ID, mismatched
query or query ID, unsupported command, or exception is rejected for that
source without affecting any other source. A null `Items` value is treated as
an empty array. A null or unsupported value from `CreateCommand` is not
executed. Query failures are logged and isolated by source; the host does not
synthesize an error result on the main page.

### Provider and host compatibility

A host which supports `IFallbackCommandItem3` continues to call
`ICommandProvider.FallbackCommands()`. It treats an item as v2 when it can query
the returned object for `IFallbackCommandItem3`; otherwise, it treats the item
as a legacy active fallback.

Every `IFallbackCommandItem3.Id` must be non-empty, stable across package
updates, and unique within its provider. The host uses the pair of provider ID
and fallback ID for settings, cached descriptors, ordering, and activation.

An older host sees v2 objects only as `IFallbackCommandItem`s and treats them as
active fallbacks. For that reason, the toolkit's passive and result-source base
classes should provide a safe no-op implementation of `UpdateQuery`. Extension
authors should also provide a sensible static `Title` and `Command` when an
acceptable degraded experience is possible.

Providers with active or result fallbacks are always treated as fresh, because
the host needs a live object to query. A provider containing only passive
fallbacks does not need to remain running for query updates. The host may cache
only scalar display and matching metadata for a passive fallback, not interface
objects. On activation, it rehydrates the provider, calls
`FallbackCommands()`, finds the fallback by ID, queries it for
`IFallbackCommandItem3`, and calls `CreateCommand` on
that live object. A passive fallback which independently updates observable
properties must remain live to provide those updates.

The host keeps a provider alive while it holds any visible result, active
query, continuation, invocation, or page returned by that provider. It may
release the provider after all of those objects have been released.

### Toolkit helpers

The toolkit should provide default implementations for:

* `FallbackCommandItem`, the unchanged legacy base class that implements
  `IFallbackCommandItem2`, not `IFallbackCommandItem3`,
* `FallbackPassiveItem`, a passive fallback that implements `IFallbackCommandItem3`
  and returns null from `QueryHandler`,
* `FallbackResultsItem`, a result source that implements `IFallbackCommandItem3`
  and returns itself from `QueryHandler`, and
* `FallbackQueryResult`, which owns an optional paging callback.

Both new helpers derive from `FallbackCommandItem`.
An existing subclass of `FallbackCommandItem` remains a legacy active fallback after recompilation.
Its `UpdateQuery` and `Command` behavior does not change.
The extension must explicitly adopt a new helper or implement `IFallbackCommandItem3` to use v2.

`FallbackPassiveItem.Name` follows the current command's name until the extension sets it.
An explicit name also updates the current command if it is a toolkit `Command`.
`CreateCommand` returns the current `Command` by default.
Only the host replaces `{query}` in the templates.

Both new helpers implement `UpdateQuery` as a no-op for older hosts.
`FallbackResultsItem` adapts a cancellable C# `Task` method to the WinRT asynchronous operation.
`FallbackQueryResult` permits one
load-more callback. It removes the callback when the call starts. A later or
concurrent call returns the current snapshot with `HasMoreItems = false`.

### Examples

#### Passive web search

This fallback does no work while the user types. Only after the user activates
it does the extension create a command containing the query.

```cs
internal sealed partial class WebSearchFallback : FallbackPassiveItem
{
    public WebSearchFallback()
        : base("Search the web", "com.contoso.web.search")
    {
        Name = "Search the web";
        Title = "Search the web"; // Degraded title for older hosts
        TitleTemplate = "Search the web for \"{query}\"";
        SubtitleTemplate = "Open results in the default browser";
        Icon = new IconInfo("\uE721");
    }

    public override ICommand CreateCommand(IFallbackCommandInvocationArgs args)
    {
        var escapedQuery = Uri.EscapeDataString(args.Query);
        return new OpenUrlCommand($"https://www.example.com/search?q={escapedQuery}")
        {
            Name = "Search the web",
        };
    }
}
```

A command-line fallback can use host-side matching to avoid waking its
extension for queries that cannot be command lines:

```cs
internal sealed partial class ShellFallback : FallbackPassiveItem
{
    public ShellFallback()
        : base("Run command", "com.contoso.shell.run")
    {
        Name = "Run command";
        TitleTemplate = "Run \"{query}\"";
        MatchKind = HostMatchKind.Regex;
        MatchValue = @"[^\r\n]+";
    }

    public override ICommand CreateCommand(IFallbackCommandInvocationArgs args)
        => new RunShellCommand(args.Query);
}
```

The host performs the regex match. The extension is not called until
`CreateCommand`.

#### Opening a page with the query

The same API works for pages. This fallback opens a dynamic WinGet page with
the top-level query already applied:

```cs
internal sealed partial class WinGetFallback : FallbackPassiveItem
{
    public WinGetFallback()
        : base("Search WinGet", "com.contoso.winget.search")
    {
        Name = "Search WinGet";
        TitleTemplate = "Search WinGet for \"{query}\"";
        Icon = new IconInfo("\uE719");
    }

    public override ICommand CreateCommand(IFallbackCommandInvocationArgs args)
        => new WinGetSearchPage()
        {
            SearchText = args.Query,
        };
}
```

No special page interface is needed. The extension creates an ordinary page in
the right initial state.

#### File results on the top level

This simplified sample reports file results in batches. The exact toolkit
helpers may differ, but the important parts are cancellation, complete
snapshots, stable commands, and preservation of the query ID.

```cs
internal sealed partial class FileSearchFallback : FallbackResultsItem
{
    private readonly FileIndex _index;

    public FileSearchFallback(FileIndex index)
        : base("Files", "com.contoso.files.search")
    {
        _index = index;
        Icon = new IconInfo("\uE8B7");
    }

    // or, with the toolkit
    protected override async Task<IFallbackCommandResult> QueryAsync(
        FallbackQueryArgs args,
        CancellationToken cancellationToken,
        IProgress<IFallbackCommandResult> progress)
    {
        var cursor = _index.Search(args.Query);
        var items = new List<IListItem>();
        while (items.Count < args.RequestedItemCount &&
               await cursor.MoveNextAsync(cancellationToken))
        {
            items.Add(CreateFileItem(cursor.Current));

            if (items.Count % 5 == 0)
            {
                progress.Report(new FallbackQueryResult(
                    args.Query,
                    args.QueryId,
                    items.ToArray(),
                    cursor.HasMoreItems));
            }
        }

        return new FallbackQueryResult(
            args.Query,
            args.QueryId,
            items.ToArray(),
            cursor.HasMoreItems,
            (requestedItemCount, loadMoreCancellation, loadMoreProgress) =>
                LoadMoreFromCursorAsync(
                    args,
                    cursor,
                    items,
                    requestedItemCount,
                    loadMoreCancellation,
                    loadMoreProgress));
    }

    private static IListItem CreateFileItem(FileHit hit)
    {
        return new ListItem(new OpenFileCommand(hit.Path)
        {
            Id = $"com.contoso.files.open:{hit.StableId}",
        })
        {
            Title = hit.Name,
            Subtitle = hit.Path,
            Icon = new IconInfo(hit.Path),
        };
    }
}
```

The source does not need to update one fallback item's title. It returns the
actual file items that the user can invoke from the top level. In this sample,
`FallbackQueryResult` owns the callback and captured cursor until paging is
exhausted or the result is released. `LoadMoreFromCursorAsync` returns another
complete `FallbackQueryResult`, including the previously loaded items and the
next paging callback when more items remain.

#### Registering passive commands and result sources

An extension can mix passive commands and result sources in one provider:

```cs
internal sealed partial class ContosoCommandProvider : CommandProvider
{
    private readonly WebSearchFallback _webSearch = new();
    private readonly WinGetFallback _winGet = new();
    private readonly FileSearchFallback _files = new(FileIndex.Default);

    public override IFallbackCommandItem[] FallbackCommands()
        => [_webSearch, _winGet, _files];
}
```

The host evaluates `_webSearch` and `_winGet` locally. It queries `_files`
asynchronously and can show each file as soon as a progress snapshot arrives.

## Addenda XI: Presentation lifecycle

An extension can implement `IPresentationLifecycle` on an object that needs
to refresh content or run work while a host presents it. A presentation
belongs to one view of that object. The same object can have several
presentations at once.

```csharp
/// <summary>Provides optional information about a single presentation.</summary>
/// <remarks>Hosts can supply presentation-specific attributes through <see cref="IExtendedAttributesProvider"/>.</remarks>
[uuid("3548127e-130b-4163-b3f3-d6cee5b74b95")]
interface IPresentationContext requires IExtendedAttributesProvider
{
};

/// <summary>Receives notifications when a host starts or ends a presentation of this object.</summary>
/// <remarks>
/// The host serializes callbacks for each view on a worker thread. Different views can call the same object concurrently.
/// Delivery is best effort. The host can skip brief presentations or retry either callback with the same ID.
/// Keep callbacks short and make them safe to repeat. Older hosts can omit notifications entirely.
/// </remarks>
interface IPresentationLifecycle
{
    /// <summary>Called when a view starts presenting this object.</summary>
    /// <param name="presentationId">A unique, nonempty ID for this presentation, including repeat visits.</param>
    /// <param name="context">Optional presentation metadata, or null if the host has none to provide.</param>
    /// <remarks>
    /// Track active IDs and start shared work when the first presentation begins.
    /// A repeated start for an active ID must not count as another presentation.
    /// </remarks>
    void OnPresentationStarted(Guid presentationId, IPresentationContext context);

    /// <summary>Called when a view stops presenting this object.</summary>
    /// <param name="presentationId">The ID assigned to this presentation, even if its start notification failed.</param>
    /// <remarks>
    /// Ending an unknown or already ended ID must be safe. Stop shared work when the last presentation ends.
    /// Always release resources at provider shutdown because this notification might never arrive.
    /// </remarks>
    void OnPresentationEnded(Guid presentationId);
};
```

The host passes the ID directly so the extension can track a presentation
without querying the host. CmdPal currently passes null for `context`.
Extensions must work without a context and ignore unfamiliar attributes.

CmdPal uses these notifications for pages:

* A presentation starts when the page is initialized, current and its
  palette or dock flyout is showing. Navigation away, hiding the host or
  discarding the page ends it. Going Back or showing a retained page
  starts a new presentation even if the query has not changed. Keyboard
  focus changes alone have no effect.
* A parameter selector list is presented only while selected on a visible page.
  A dynamic list can receive its view's retained query through `SearchText`
  before `OnPresentationStarted` if another host changed it. Use separate page
  instances for simultaneous views that need independent search text.
* A list used as a dock band is presented while the band is mounted. Dock
  auto-hide and occlusion do not unload a band. A button that opens another
  page does not start a presentation of that page until it opens.

Delivery is best effort. A call can fail after the extension has already
acted on it. A host may retry either callback with the same ID. A new
visit gets a new ID. Track active IDs so a retry cannot start a second
timer or stop work that another view still needs.

The host can send `OnPresentationEnded` even if `OnPresentationStarted`
failed. Handle unknown and repeated ends safely. A disconnect can also
prevent the final end notification from arriving. Release resources at
provider shutdown even if some presentations still appear active.

A slow callback delays that view's next notification. Schedule expensive
work separately and handle cancellation. Do not rely on a retry.
Keep initial content usable without callbacks. Older hosts ignore this
interface. A new host continues to use the normal page APIs when an
extension does not implement it. A refresh can raise `ItemsChanged` after
presentation starts. Subscribing to that event does not imply visibility.

The toolkit's `CommandProvider` includes the lifecycle stub for out-of-process
discovery. Providers implementing `ICommandProvider2` themselves should include
a stub for `IPresentationLifecycle` in `GetApiExtensionStubs` (see
[Addenda I](#addenda-i-api-additions-icommandprovider2)).
For shared work such as timers, forward each ID to the same `PresentationTracker`:

```cs
public sealed partial class ClockPage : ListPage, IPresentationLifecycle
{
    private readonly PresentationTracker _presentations;

    public ClockPage()
    {
        _presentations = new PresentationTracker(StartClock, StopClock);
    }

    public void OnPresentationStarted(Guid presentationId, IPresentationContext? context)
    {
        _presentations.Start(presentationId);
    }

    public void OnPresentationEnded(Guid presentationId)
    {
        _presentations.End(presentationId);
    }

    // Supply GetItems, StartClock and StopClock in the extension.
}
```

## Class diagram

This is a diagram attempting to show the relationships between the various types we've defined for the SDK. Some elements are omitted for clarity. (Notably, `IconData` and `IPropChanged`, which are used in many places.)

The notes on the arrows help indicate the multiplicity of the relationship.
* "*" means 0 or more (for arrays)
* "?" means 0 or 1 (for optional/nullable properties)
* "1" means exactly 1 (for required properties)

```mermaid
classDiagram
    class ICommand {
        String Name
        String Id
        IIconInfo Icon
    }
    IPage --|> ICommand
    class IPage  {
        String Title
        Boolean IsLoading
    }

    IInvokableCommand --|> ICommand
    class IInvokableCommand  {
        ICommandResult Invoke(object context)
    }

    class IForm {
        String TemplateJson()
        String DataJson()
        String StateJson()
        ICommandResult SubmitForm(String payload)
    }
    IFormPage --|> IPage
    class IFormPage  {
        IForm[] Forms()
    }
    IForm "*" *-- IFormPage

    IMarkdownPage --|> IPage
    class IMarkdownPage  {
        String[] Bodies()
        IDetails Details()
        IContextItem[] Commands
    }
    %% IMarkdownPage *-- IDetails
    IContextItem "*" *-- IMarkdownPage
    IDetails "?" *-- IMarkdownPage
    %%%%%%%%%

    class IFilterItem

    ISeparatorFilterItem --|> IFilterItem
    class ISeparatorFilterItem

    IFilter --|> IFilterItem
    class IFilter  {
        String Id
        String Name
        IIconInfo Icon
    }

    class IFilters {
        String CurrentFilterId
        IFilterItem[] AvailableFilters()
    }
    IFilterItem "*" *-- IFilters

    class IFallbackHandler {
        void UpdateQuery(String query)
    }


    %% IListItem --|> INotifyPropChanged
    class IListItem  {
        IIconInfo Icon
        String Title
        String Subtitle
        ICommand Command
        IContextItem[] MoreCommands
        ITag[] Tags
        IDetails Details
        IFallbackHandler FallbackHandler
        String Section
        String TextToSuggest
    }
    IContextItem "*" *-- IListItem
    IDetails "?" *-- IListItem
    ICommand "?" *-- IListItem
    ITag "*" *-- IListItem
    IFallbackHandler "?" *-- IListItem

    IGridProperties --|> INotifyPropChanged
    class IGridProperties
    ISmallGridLayout --|> IGridProperties
    IMediumGridLayout --|> IGridProperties
    IGalleryGridLayout --|> IGridProperties
    class IMediumGridLayout {
        Boolean ShowTitle
    }
    class IGalleryGridLayout {
        Boolean ShowTitle
        Boolean ShowSubtitle
    }

    IListPage --|> IPage
    class IListPage  {
        String SearchText
        String PlaceholderText
        Boolean ShowDetails
        IFilters Filters
        IGridProperties GridProperties
        Boolean HasMore

        IListItem[] GetItems()
        void LoadMore()
    }
    IListItem "*" *-- IListPage
    IFilters "*" *-- IListPage
    IGridProperties "?" *-- IListPage

    IDynamicListPage --|> IListPage
    class IDynamicListPage  {
        +String SearchText set;
    }

    class IDetails {
        IIconInfo HeroImage
        String Title
        String Body
        IDetailsElement[] Metadata
    }

    class ITag {
        IIconInfo Icon
        String Text
        Color Color
        String ToolTip
        ICommand Command
    }
    ICommand "?" *-- ITag

    %%%%%%
    class IContextItem

    ISeparatorContextItem --|> IContextItem
    class ISeparatorContextItem
    ICommandContextItem --|> IContextItem
    class ICommandContextItem  {
        ICommand Command
        String Tooltip
        Boolean IsCritical
    }
    ICommand "?" *-- ICommandContextItem



    class ICommandProvider {
        String DisplayName
        IIconInfo Icon
        Boolean Frozen

        ICommandItem[] TopLevelCommands()
        IFallbackCommandItem[] FallbackCommands()
        IListItem GetCommand(String id)
    }
    ICommandItem "*" *-- ICommandProvider
    IFallbackCommandItem "*" *-- ICommandProvider
```


## Future considerations

### Arbitrary parameters and arguments

Something we'll want to consider soon is how to allow for arbitrary parameters
to be passed to commands. This allows for commands to require additional info from
the user _before_ they are run. In its simplest form, this is a lightweight way
to have an action accept form data inline with the query. But this also allows
for highly complex action chaining.

I had originally started to spec this out as:

```cs
interface IInvokableCommandWithParameters requires ICommand {
    ActionParameters Parameters { get; };
    CommandResult InvokeWithArgs(ActionArguments args);
}
```

And `ActionParameters` would be a set of `{ type, name, required}` structs,
which would specify the parameters that the action needs. Simple types would be
`string`, `file`, `file[]`, `enum` (with possible values), etc.

But that may not be complex enough. We recently learned about Action Framework
and some of their plans there - that may be a good fit for this. My raw notes
follow - these are not part of the current SDK spec.

> [!NOTE]
>
> A thought: what if an action returns a `CommandResult.Entity`, then that takes
> devpal back home, but leaves the entity in the query box. This would allow for
> a Quicksilver-like "thing, do" flow. That command would prepopulate the
> parameters. So we would then filter top-level commands based on things that can
> accept the entity in the search box.
>
> For example: The user uses the "Search for file" list page. They find the file
> they're looking for. That file's ListItem has a context item "With
> {filename}..." that then returns a `CommandResult.Entity` with the file entity.
> The user is taken back to the main page, and a file picker badge (with that
> filename) is at the top of the search box. In that state, the only commands
> now shown are ones that can accept a File entity. This could be things like
> the "Remove background" action (from REDACTED), the "Open with" action, the
> "Send to Teams chat" (which would then ask for another entity). If they did
> the "Remove Background" one, that could then return _another_ entity.
>
> We'd need to solve for the REDACTED case specifically, cause I bet they want to
> stay in the REDACTED action page, rather than the main one.
>
> We'd also probably want the REDACTED one to be able to accept arbitrary
> entities... like, they probably want a `+` button that lets you add... any
> kind of entity to their page, rather than explicitly ask for a list of args.

However, we do not have enough visibility on how action framework actually
works, consumer-wise, to be able to specify more. As absolutely fun as chaining
actions together sounds, I've decided to leave this out of the official v1 spec.
We can ship a viable v0.1 of DevPal without it, and add it in post.

### URI activation

We should also consider how to allow for URI activation. This would allow for
extensions to be activated by a URI, rather than by the user typing a query.
Consider another app that may want to boot into a particular action page in
DevPal.

I'd imagine that we'd surface some URI scheme that would look like:

```
devpal://commands/{{extension_id}}/{{page_id}}?param=arg
```

that could be used to activate a particular page in an app. Apps would need to
be able to specify their own extension ID (all my homies dislike working with
PFNs). DevPal would also need to be able to control which schemes are active,
and if they're active, which apps can call through to it (if that's knowable).

This remains under-specified for now. It's a cool feature for the future, but
one that's not needed for v1.

### Custom "empty list" messages

We should consider how to allow for extensions to specify a custom element to be
shown to the user when the page stops loading and the list of elements filtered
is empty.
Is that just a `Details` object? A markdown body?


## Footnotes

### Generating the `.idl`

This Markdown file is the source for the SDK definitions. Do not edit
`extensionsdk/Microsoft.CommandPalette.Extensions/Microsoft.CommandPalette.Extensions.idl`
directly. API declarations use `csharp` or `c#` fences; implementation examples use
`cs` fences and are not emitted by the generator.

Install the generator dependency with `python -m pip install mistletoe`, and ensure
its `mistletoe` command is on `PATH`. From `src/modules/cmdpal`, regenerate with:

```ps1
.\doc\initial-sdk-spec\generate-interface.ps1 |
    Set-Content -Encoding utf8 .\extensionsdk\Microsoft.CommandPalette.Extensions\Microsoft.CommandPalette.Extensions.idl
```

Review the generated diff along with the Markdown changes. Existing interface
members, UUIDs and `requires` declarations must be preserved when reconciling old
source drift. Regenerating a second time should produce no further changes.

### Adding APIs

Almost all of the SDK defined here is in terms of interfaces. Unfortunately,
this prevents us from being able to use `[contract]` attributes to add to the
interfaces. We'll instead need to rely on the tried-and-true method of adding a
`IFoo2` when we want to add methods to `IFoo`.

[Addenda I](#addenda-i-api-additions-icommandprovider2) talks a little more on some of the challenges with adding more APIs.

[^1]: In this example, as in other places, I've referenced a
    `Microsoft.DevPal.Extensions.InvokableCommand` class, as the base for that action.
    Our SDK will include partial class implementations for interfaces like
    `ICommand`, `IListPage`, etc. These partial implementations will provide
    default implementations for common properties and methods, like
    `PropertyChanged` events, and `Icon` properties. Developers can choose to
    use these partial implementations, or implement the interfaces themselves.
    See the [Default implementations](#default-implementations) section for more
    information.

[^2]: It is a little weird that `IListItem` has a `FallbackHandler` property,
    rather than just allowing `ICommands` to implement `IFallbackHandler`. This
    is unfortunately due to a quirk in Metadata-based marshalling (MBM) in
    WinRT. MBM doesn't clearly expose when a runtimeclass implements multiple
    non-derived interfaces. Something that implements `IMarkdownPage` and
    `IFallbackHandler` can't be trivially casted from one type to the other.
    However, by making the `FallbackHandler` a property of the ListItem itself,
    then the extension itself can cast between the types, without the need for
    MBM. Thanks to Mano for helping me figure this one out.

[^3]: You know, I bet we could make this a frozen provider too. I be if we added
    `INotifyItemsChanged` to `ICommandProvider`, then when the "add bookmark"
    command is activated, we could raise `provider.ItemsChanged`, and have the
    palette re-cache the results of `TopLevelItems`.

[Dev Home Extension]: https://learn.microsoft.com/en-us/windows/dev-home/extensions
[`ISupportIncrementalLoading`]: https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.data.isupportincrementalloading


[#38683]: https://github.com/microsoft/PowerToys/issues/38683
[#39010]: https://github.com/microsoft/PowerToys/issues/39010
[#38877]: https://github.com/microsoft/PowerToys/issues/38877
[#44989]: https://github.com/microsoft/PowerToys/issues/44989
