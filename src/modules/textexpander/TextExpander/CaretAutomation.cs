// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Microsoft.PowerToys.TextExpander;

/// <summary>
/// Asks UI Automation where the caret is in the focused element, for apps that draw their own: TextPattern2's caret
/// range, or else TextPattern's selection, and the element's bounds. It runs in a multithreaded apartment on a thread
/// of its own, with UI Automation's own timeouts cut short, and the caller waits <see cref="TimeoutMs"/> at most.
/// COM interfaces are declared with <see cref="GeneratedComInterfaceAttribute"/> matching <c>UIAutomationClient.h</c>
/// for AOT-compatible, type-safe marshalling without manual vtable slot arithmetic.
/// </summary>
internal static partial class CaretAutomation
{
    /// <summary>How long the caller waits for UI Automation, and how long UI Automation waits for the app.</summary>
    internal const int TimeoutMs = 400;

    private static readonly Guid CUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    private static readonly Guid IUIAutomation2Id = new("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
    private static readonly Guid IUIAutomationTextPatternId = new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");
    private static readonly Guid IUIAutomationTextPattern2Id = new("506a921a-fcc9-409f-b23b-37eb74106872");

    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private static readonly TimedWorker Worker = new(
        "PowerToys Text Expander caret",
        ApartmentState.MTA,
        static () => _ = Native.CoInitializeEx(IntPtr.Zero, Native.COINIT_MULTITHREADED));

    // Made, and used, on the worker's thread only.
    private static IUIAutomation2? _automation;

    /// <summary>Gets what UI Automation finds in the focused element, or null when it can't tell in time.</summary>
    public static CaretLocator.Focus? Find() => TryFind(out CaretLocator.Focus? focus) ? focus : null;

    internal static bool TryFind(out CaretLocator.Focus? focus) => Worker.TryRun(Query, TimeoutMs, out focus);

    private static CaretLocator.Focus? Query()
    {
        IUIAutomation2? automation = Automation();
        if (automation is null)
        {
            return null;
        }

        IUIAutomationElement? element = null;
        try
        {
            if (Failed(automation.GetFocusedElement(out element)) || element is null)
            {
                return null;
            }

            Native.RECT? elementBounds = Succeeded(element.GetCurrentBoundingRectangle(out Native.RECT bounds))
                ? bounds
                : null;

            // TextPattern2 is a TextPattern too, so its selection is there when its caret range isn't.
            IUIAutomationTextPattern2? textPattern2 = Pattern<IUIAutomationTextPattern2>(element, Native.UIA_TextPattern2Id, IUIAutomationTextPattern2Id);
            IUIAutomationTextPattern? textPattern = textPattern2 ?? Pattern<IUIAutomationTextPattern>(element, Native.UIA_TextPatternId, IUIAutomationTextPatternId);
            try
            {
                Native.RECT? caret = textPattern2 is not null ? CaretRange(textPattern2) : null;
                Native.RECT? selection = caret is null && textPattern is not null ? Selection(textPattern) : null;
                return new CaretLocator.Focus(caret, selection, elementBounds);
            }
            finally
            {
                Release(textPattern);
            }
        }
        finally
        {
            Release(element);
        }
    }

    private static IUIAutomation2? Automation()
    {
        if (_automation is not null)
        {
            return _automation;
        }

        if (Native.CoCreateInstance(CUIAutomation8, IntPtr.Zero, Native.CLSCTX_INPROC_SERVER, IUIAutomation2Id, out IntPtr raw) < 0 || raw == IntPtr.Zero)
        {
            return null;
        }

        IUIAutomation2? automation;
        try
        {
            automation = ComWrappers.GetOrCreateObjectForComInstance(raw, CreateObjectFlags.UniqueInstance) as IUIAutomation2;
        }
        finally
        {
            _ = Marshal.Release(raw);
        }

        if (automation is null)
        {
            return null;
        }

        // An app that's hung or busy is given up on quickly, rather than after UI Automation's default 20 seconds.
        _ = automation.PutConnectionTimeout(TimeoutMs);
        _ = automation.PutTransactionTimeout(TimeoutMs);

        _automation = automation;
        return automation;
    }

    private static T? Pattern<T>(IUIAutomationElement element, int patternId, Guid iid)
        where T : class
    {
        if (Failed(element.GetCurrentPatternAs(patternId, in iid, out IntPtr raw)) || raw == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return ComWrappers.GetOrCreateObjectForComInstance(raw, CreateObjectFlags.UniqueInstance) as T;
        }
        finally
        {
            _ = Marshal.Release(raw);
        }
    }

    // TextPattern2's caret range is empty, at the caret.
    private static Native.RECT? CaretRange(IUIAutomationTextPattern2 textPattern2)
    {
        if (Failed(textPattern2.GetCaretRange(out _, out IUIAutomationTextRange? range)) || range is null)
        {
            return null;
        }

        try
        {
            return CaretIn(range, atEnd: false);
        }
        finally
        {
            Release(range);
        }
    }

    // After typing, the selection is empty, at the caret; one that isn't has the caret at its end.
    private static Native.RECT? Selection(IUIAutomationTextPattern textPattern)
    {
        if (Failed(textPattern.GetSelection(out IUIAutomationTextRangeArray? ranges)) || ranges is null)
        {
            return null;
        }

        IUIAutomationTextRange? range = null;
        try
        {
            if (Failed(ranges.GetLength(out int length)) || length < 1
                || Failed(ranges.GetElement(length - 1, out range)) || range is null)
            {
                return null;
            }

            return CaretIn(range, atEnd: true);
        }
        finally
        {
            Release(range);
            Release(ranges);
        }
    }

    private static Native.RECT? CaretIn(IUIAutomationTextRange range, bool atEnd)
        => CaretLocator.CaretInRange(() => Bounds(range), () => Character(range, atEnd, after: true), () => Character(range, atEnd, after: false), atEnd);

    // The bounds of the character after the caret's end of the range, or of the one before it; none at either end of
    // the text. ExpandToEnclosingUnit would give the last character instead of none after the end.
    private static double[]? Character(IUIAutomationTextRange range, bool atEnd, bool after)
    {
        if (Failed(range.Clone(out IUIAutomationTextRange? clone)) || clone is null)
        {
            return null;
        }

        try
        {
            int collapse = atEnd
                ? clone.MoveEndpointByRange(Native.TextPatternRangeEndpoint_Start, clone, Native.TextPatternRangeEndpoint_End)
                : clone.MoveEndpointByRange(Native.TextPatternRangeEndpoint_End, clone, Native.TextPatternRangeEndpoint_Start);
            int result = after
                ? clone.MoveEndpointByUnit(Native.TextPatternRangeEndpoint_End, Native.TextUnit_Character, 1, out int moved)
                : clone.MoveEndpointByUnit(Native.TextPatternRangeEndpoint_Start, Native.TextUnit_Character, -1, out moved);
            return Succeeded(collapse) && Succeeded(result) && moved != 0 ? Bounds(clone) : null;
        }
        finally
        {
            Release(clone);
        }
    }

    private static double[]? Bounds(IUIAutomationTextRange range)
        => Succeeded(range.GetBoundingRectangles(out IntPtr array)) ? ReadDoubles(array) : null;

    // A SAFEARRAY of doubles, which is destroyed once read.
    private static double[]? ReadDoubles(IntPtr array)
    {
        if (array == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            if (Native.SafeArrayGetVartype(array, out ushort type) < 0 || type != Native.VT_R8
                || Native.SafeArrayGetLBound(array, 1, out int lower) < 0 || Native.SafeArrayGetUBound(array, 1, out int upper) < 0)
            {
                return null;
            }

            int count = upper - lower + 1;
            if (count <= 0)
            {
                return [];
            }

            if (Native.SafeArrayAccessData(array, out IntPtr data) < 0)
            {
                return null;
            }

            try
            {
                var values = new double[count];
                Marshal.Copy(data, values, 0, count);
                return values;
            }
            finally
            {
                _ = Native.SafeArrayUnaccessData(array);
            }
        }
        finally
        {
            _ = Native.SafeArrayDestroy(array);
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is ComObject wrapper)
        {
            wrapper.FinalRelease();
        }
    }

    private static bool Succeeded(int result) => result >= 0;

    private static bool Failed(int result) => result < 0;

    [GeneratedComInterface]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomation
    {
        void VtblGap03();

        void VtblGap04();

        void VtblGap05();

        void VtblGap06();

        void VtblGap07();

        [PreserveSig]
        int GetFocusedElement([MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationElement>))] out IUIAutomationElement? element);

        void VtblGap09();

        void VtblGap10();

        void VtblGap11();

        void VtblGap12();

        void VtblGap13();

        void VtblGap14();

        void VtblGap15();

        void VtblGap16();

        void VtblGap17();

        void VtblGap18();

        void VtblGap19();

        void VtblGap20();

        void VtblGap21();

        void VtblGap22();

        void VtblGap23();

        void VtblGap24();

        void VtblGap25();

        void VtblGap26();

        void VtblGap27();

        void VtblGap28();

        void VtblGap29();

        void VtblGap30();

        void VtblGap31();

        void VtblGap32();

        void VtblGap33();

        void VtblGap34();

        void VtblGap35();

        void VtblGap36();

        void VtblGap37();

        void VtblGap38();

        void VtblGap39();

        void VtblGap40();

        void VtblGap41();

        void VtblGap42();

        void VtblGap43();

        void VtblGap44();

        void VtblGap45();

        void VtblGap46();

        void VtblGap47();

        void VtblGap48();

        void VtblGap49();

        void VtblGap50();

        void VtblGap51();

        void VtblGap52();

        void VtblGap53();

        void VtblGap54();

        void VtblGap55();

        void VtblGap56();

        void VtblGap57();
    }

    [GeneratedComInterface]
    [Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomation2 : IUIAutomation
    {
        void VtblGap58();

        void VtblGap59();

        void VtblGap60();

        [PreserveSig]
        int PutConnectionTimeout(uint timeout);

        void VtblGap62();

        [PreserveSig]
        int PutTransactionTimeout(uint timeout);
    }

    [GeneratedComInterface]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomationElement
    {
        void VtblGap03();

        void VtblGap04();

        void VtblGap05();

        void VtblGap06();

        void VtblGap07();

        void VtblGap08();

        void VtblGap09();

        void VtblGap10();

        void VtblGap11();

        void VtblGap12();

        void VtblGap13();

        [PreserveSig]
        int GetCurrentPatternAs(int patternId, in Guid riid, out IntPtr patternObject);

        void VtblGap15();

        void VtblGap16();

        void VtblGap17();

        void VtblGap18();

        void VtblGap19();

        void VtblGap20();

        void VtblGap21();

        void VtblGap22();

        void VtblGap23();

        void VtblGap24();

        void VtblGap25();

        void VtblGap26();

        void VtblGap27();

        void VtblGap28();

        void VtblGap29();

        void VtblGap30();

        void VtblGap31();

        void VtblGap32();

        void VtblGap33();

        void VtblGap34();

        void VtblGap35();

        void VtblGap36();

        void VtblGap37();

        void VtblGap38();

        void VtblGap39();

        void VtblGap40();

        void VtblGap41();

        void VtblGap42();

        [PreserveSig]
        int GetCurrentBoundingRectangle(out Native.RECT bounds);
    }

    [GeneratedComInterface]
    [Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomationTextPattern
    {
        void VtblGap03();

        void VtblGap04();

        [PreserveSig]
        int GetSelection([MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationTextRangeArray>))] out IUIAutomationTextRangeArray? ranges);

        void VtblGap06();

        void VtblGap07();

        void VtblGap08();
    }

    [GeneratedComInterface]
    [Guid("506a921a-fcc9-409f-b23b-37eb74106872")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomationTextPattern2 : IUIAutomationTextPattern
    {
        void VtblGap09();

        [PreserveSig]
        int GetCaretRange(out int isActive, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationTextRange>))] out IUIAutomationTextRange? range);
    }

    [GeneratedComInterface]
    [Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomationTextRangeArray
    {
        [PreserveSig]
        int GetLength(out int length);

        [PreserveSig]
        int GetElement(int index, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationTextRange>))] out IUIAutomationTextRange? range);
    }

    [GeneratedComInterface]
    [Guid("a543cc6a-f4ae-494b-8239-c814481187a8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IUIAutomationTextRange
    {
        [PreserveSig]
        int Clone([MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUIAutomationTextRange>))] out IUIAutomationTextRange? cloned);

        void VtblGap04();

        void VtblGap05();

        void VtblGap06();

        void VtblGap07();

        void VtblGap08();

        void VtblGap09();

        [PreserveSig]
        int GetBoundingRectangles(out IntPtr rectangles);

        void VtblGap11();

        void VtblGap12();

        void VtblGap13();

        [PreserveSig]
        int MoveEndpointByUnit(int endpoint, int unit, int count, out int moved);

        [PreserveSig]
        int MoveEndpointByRange(int srcEndPoint, IUIAutomationTextRange range, int targetEndPoint);
    }
}
