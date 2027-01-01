using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Hafuch;

/// <summary>What UI Automation can tell us about the box being typed in. Many programs tell us nothing; that is fine.</summary>
public sealed class Field
{
    public string Selection = "";
    public string? BeforeCaret;
    public bool IsPassword;
    /// Whether typing here writes text. True unless we know otherwise.
    public bool IsText = true;

    /// The current line up to the caret.
    public string? Line => BeforeCaret?.Substring(BeforeCaret.LastIndexOfAny(['\r', '\n', '\v', '\u2028', '\u2029']) + 1);

    /// Some show nothing at all, like the hidden boxes that Google Docs and code editors type into.
    public bool ShowsNothing => BeforeCaret == null || BeforeCaret.All(c => char.IsWhiteSpace(c) || c == '\u200b');

    /// How much before the caret is worth reading.
    const int Far = 800;

    /// Places where letters select or trigger things instead of being written.
    static readonly HashSet<int> NotText =
    [
        50000 /* button */, 50002 /* check box */, 50005 /* link */, 50006 /* image */, 50007, 50008 /* list */, 50009, 50010, 50011 /* menu */,
        50013 /* radio button */, 50015 /* slider */, 50018, 50019 /* tab */, 50023, 50024 /* tree */, 50028, 50029, 50036 /* table */, 50032 /* window */,
    ];
    const int Edit = 50004, Document = 50030;
    const int ControlTypeProperty = 30003, IsPasswordProperty = 30019, TextPattern = 10014, IsReadOnlyAttribute = 40015;

    static readonly Lazy<IUIAutomation?> automation = new(() =>
    {
        try
        {
            var ui = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("e22ad333-b25f-460c-83d0-0581107395c9")));
            // Left alone, a program that hangs would keep us waiting for 20 seconds.
            if (ui is IUIAutomation2 patient) (patient.ConnectionTimeout, patient.TransactionTimeout) = (1000, 1000);
            return ui;
        }
        catch (COMException) { return null; }
    });

    static int asking;

    /// Programs answer in their own time or not at all, so we ask from another thread and wait only so long.
    static async Task<T?> Ask<T>(Func<IUIAutomationElement, Released, T> question, int within) where T : class
    {
        // Several have not come back yet: this program is not answering.
        if (Volatile.Read(ref asking) >= 4) return null;
        Interlocked.Increment(ref asking);
        var answer = Task.Run(() =>
        {
            using var used = new Released();
            try { return automation.Value?.GetFocusedElement(out var element) == 0 && element != null ? question(used.Add(element), used) : null; }
            // Whatever went wrong in there, it told us nothing.
            catch (Exception) { return null; }
            finally { Interlocked.Decrement(ref asking); }
        });
        return await Task.WhenAny(answer, Task.Delay(within)) == answer ? answer.Result : null;
    }

    public static Task<Field?> Focused(int within) => Ask((element, used) => new Field(element, used), within);

    /// Null when nobody says.
    public static async Task<bool?> FocusIsPassword(int within) => await Ask((element, _) => (object)IsTrue(element, IsPasswordProperty), within) as bool?;

    static bool IsTrue(IUIAutomationElement element, int property) => element.GetCurrentPropertyValue(property, out var value) == 0 && value is true;

    public Field() { }

    Field(IUIAutomationElement element, Released used)
    {
        // Nothing is read out of a password box.
        if (IsPassword = IsTrue(element, IsPasswordProperty)) return;
        int kind = element.GetCurrentPropertyValue(ControlTypeProperty, out var type) == 0 && type is int t ? t : 0;
        IsText = !NotText.Contains(kind);
        if (Caret(element, used, out var all) is not { } caret) return;

        var before = used.Add(caret.Clone());
        before.MoveEndpointByRange(End, caret, Start);
        before.MoveEndpointByUnit(Start, 0 /* character */, -Far, out _);
        // In a browser that goes on past the box, into the page around it.
        if (before.CompareEndpoints(Start, all!, Start) < 0) before.MoveEndpointByRange(Start, all!, Start);
        BeforeCaret = before.GetText(-1);
        if (caret.CompareEndpoints(Start, caret, End) != 0) Selection = caret.GetText(-1) ?? "";
        // A web page is a document that can be read but not written in, and its caret is wherever the user last clicked.
        if (kind != Edit && caret.GetAttributeValue(IsReadOnlyAttribute) is true) IsText = false;
    }

    /// The selection, which with nothing selected is an empty range where the caret is.
    static IUIAutomationTextRange? Caret(IUIAutomationElement element, Released used, out IUIAutomationTextRange? all)
    {
        all = null;
        if (element.GetCurrentPattern(TextPattern, out var raw) != 0 || raw == null || used.Add(raw) is not IUIAutomationTextPattern pattern) return null;
        if (pattern.GetSelection(out var ranges) != 0 || ranges == null) return null;
        used.Add(ranges);
        all = used.Add(pattern.DocumentRange);
        return ranges.Length > 0 ? used.Add(ranges.GetElement(0)) : null;
    }

    const int Start = 0, End = 1;

    /// <summary>Lets go of what other programs lent us at once, rather than whenever memory runs low.</summary>
    sealed class Released : IDisposable
    {
        readonly List<object> all = [];
        public T Add<T>(T item) where T : class { if (item != null) all.Add(item); return item!; }
        public void Dispose() { foreach (object item in all.Distinct()) if (Marshal.IsComObject(item)) Marshal.ReleaseComObject(item); }
    }
}

// The parts of UI Automation we use, in the order Windows lists them. Unused entries only keep the places of the others.

[ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomation
{
    void _0(); void _1(); void _2(); void _3(); void _4();
    [PreserveSig] int GetFocusedElement(out IUIAutomationElement? element);
}

[ComImport, Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomation2
{
    void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9();
    void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19();
    void _20(); void _21(); void _22(); void _23(); void _24(); void _25(); void _26(); void _27(); void _28(); void _29();
    void _30(); void _31(); void _32(); void _33(); void _34(); void _35(); void _36(); void _37(); void _38(); void _39();
    void _40(); void _41(); void _42(); void _43(); void _44(); void _45(); void _46(); void _47(); void _48(); void _49();
    void _50(); void _51(); void _52(); void _53(); void _54(); void _55(); void _56();
    int ConnectionTimeout { get; set; }
    int TransactionTimeout { get; set; }
}

[ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationElement
{
    void _0(); void _1(); void _2(); void _3(); void _4(); void _5(); void _6();
    [PreserveSig] int GetCurrentPropertyValue(int property, out object value);
    void _8(); void _9(); void _10(); void _11(); void _12();
    [PreserveSig] int GetCurrentPattern(int pattern, [MarshalAs(UnmanagedType.IUnknown)] out object? result);
}

[ComImport, Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationTextPattern
{
    void _0(); void _1();
    [PreserveSig] int GetSelection(out IUIAutomationTextRangeArray? ranges);
    void _3();
    IUIAutomationTextRange DocumentRange { get; }
}

[ComImport, Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationTextRangeArray
{
    int Length { get; }
    IUIAutomationTextRange GetElement(int index);
}

[ComImport, Guid("a543cc6a-f4ae-494b-8239-c814481187a8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationTextRange
{
    IUIAutomationTextRange Clone();
    void _1();
    int CompareEndpoints(int end, IUIAutomationTextRange other, int otherEnd);
    void _3(); void _4(); void _5();
    object GetAttributeValue(int attribute);
    void _7(); void _8();
    [return: MarshalAs(UnmanagedType.BStr)] string? GetText(int longest);
    void _10();
    void MoveEndpointByUnit(int end, int unit, int count, out int moved);
    void MoveEndpointByRange(int end, IUIAutomationTextRange other, int otherEnd);
}
