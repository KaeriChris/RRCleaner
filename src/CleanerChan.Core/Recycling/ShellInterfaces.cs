using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace CleanerChan.Core.Recycling;

// The order of the methods is part of the interfaces. Methods that are not used have no parameters here.

/// <summary>IShellItem and IShellItem2 in one, because IShellItem2 only adds methods at the end.</summary>
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93")]
internal partial interface IShellItem2
{
    [PreserveSig]
    int BindToHandler(
        nint context, in Guid handler, in Guid interfaceId,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IEnumShellItems>))] out IEnumShellItems items);

    void GetParent();

    [PreserveSig]
    int GetDisplayName(int form, out string name);

    void GetAttributes();

    void Compare();

    void GetPropertyStore();

    void GetPropertyStoreWithCreateObject();

    void GetPropertyStoreForKeys();

    void GetPropertyDescriptionList();

    void Update();

    void GetProperty();

    void GetCLSID();

    [PreserveSig]
    int GetFileTime(in PropertyKey key, out long time);

    void GetInt32();

    [PreserveSig]
    int GetString(in PropertyKey key, out string text);

    void GetUInt32();

    [PreserveSig]
    int GetUInt64(in PropertyKey key, out ulong number);
}

[GeneratedComInterface]
[Guid("70629033-E363-4A28-A567-0DB78006E6D7")]
internal partial interface IEnumShellItems
{
    /// <param name="count">Always 1 here, because there is only room for one item.</param>
    [PreserveSig]
    int Next(
        int count,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IShellItem2>))] out IShellItem2? item,
        out int fetched);
}

/// <summary>Names a property of a shell item (PROPERTYKEY).</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PropertyKey(Guid Format, int Id);
