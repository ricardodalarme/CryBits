using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace CryBits.Editor;

/// <summary>
/// Sets the editor's Dock icon on macOS, where Avalonia ignores window icons and an app started
/// outside a bundle shows a generic one.
/// </summary>
internal static class MacDockIcon
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    /// <summary>Applies the icon. Call on the UI thread, on macOS only.</summary>
    public static void Apply()
    {
        using var asset = AssetLoader.Open(new Uri("avares://CryBits.Editor/Assets/crybits-editor.icns"));
        using var buffer = new MemoryStream();
        asset.CopyTo(buffer);
        var bytes = buffer.ToArray();

        var data = Send(GetClass("NSData"), Selector("dataWithBytes:length:"), bytes, (nint)bytes.Length);
        var image = Send(Send(GetClass("NSImage"), Selector("alloc")), Selector("initWithData:"), data);
        var application = Send(GetClass("NSApplication"), Selector("sharedApplication"));
        Send(application, Selector("setApplicationIconImage:"), image);
        Send(image, Selector("release"));
    }

    [DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern nint GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, byte[] bytes, nint length);
}
