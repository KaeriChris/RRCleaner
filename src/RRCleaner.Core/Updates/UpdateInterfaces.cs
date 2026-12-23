using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace RRCleaner.Core.Updates;

// Parts of the documented interface to Windows Update (wuapi.h). The order of the methods is part of the interfaces.
// Methods that are not used have no parameters here. A VARIANT_BOOL is a short, and everything but 0 means true.

[GeneratedComInterface]
[Guid("ADE87BF7-7B56-4275-8FAB-B9B0E591844B")]
internal partial interface ISystemInformation
{
    void GetTypeInfoCount();

    void GetTypeInfo();

    void GetIDsOfNames();

    void Invoke();

    void GetOemHardwareSupportLink();

    [PreserveSig]
    int GetRebootRequired(out short isRequired);
}

[GeneratedComInterface]
[Guid("7B929C68-CCDC-4226-96B1-8724600B54C2")]
internal partial interface IUpdateInstaller
{
    void GetTypeInfoCount();

    void GetTypeInfo();

    void GetIDsOfNames();

    void Invoke();

    void GetClientApplicationID();

    void PutClientApplicationID();

    void GetIsForced();

    void PutIsForced();

    void GetParentHwnd();

    void PutParentHwnd();

    void PutParentWindow();

    void GetParentWindow();

    void GetUpdates();

    void PutUpdates();

    void BeginInstall();

    void BeginUninstall();

    void EndInstall();

    void EndUninstall();

    void Install();

    void RunWizard();

    [PreserveSig]
    int GetIsBusy(out short isBusy);

    void Uninstall();

    void GetAllowSourcePrompts();

    void PutAllowSourcePrompts();

    [PreserveSig]
    int GetRebootRequiredBeforeInstallation(out short isRequired);
}

[GeneratedComInterface]
[Guid("8F45ABF1-F9AE-4B95-A933-F0F66E5056EA")]
internal partial interface IUpdateSearcher
{
    void GetTypeInfoCount();

    void GetTypeInfo();

    void GetIDsOfNames();

    void Invoke();

    void GetCanAutomaticallyUpgradeService();

    void PutCanAutomaticallyUpgradeService();

    void GetClientApplicationID();

    void PutClientApplicationID();

    void GetIncludePotentiallySupersededUpdates();

    void PutIncludePotentiallySupersededUpdates();

    void GetServerSelection();

    void PutServerSelection();

    void BeginSearch();

    void EndSearch();

    void EscapeString();

    void QueryHistory();

    [PreserveSig]
    int Search(
        [MarshalAs(UnmanagedType.BStr)] string criteria,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<ISearchResult>))] out ISearchResult result);

    void GetOnline();

    [PreserveSig]
    int PutOnline(short isOnline);
}

[GeneratedComInterface]
[Guid("D40CFF62-E08C-4498-941A-01E25F0FD33C")]
internal partial interface ISearchResult
{
    void GetTypeInfoCount();

    void GetTypeInfo();

    void GetIDsOfNames();

    void Invoke();

    [PreserveSig]
    int GetResultCode(out int code);

    void GetRootCategories();

    [PreserveSig]
    int GetUpdates([MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUpdateCollection>))] out IUpdateCollection updates);
}

[GeneratedComInterface]
[Guid("07F7438C-7709-4CA5-B518-91279288134E")]
internal partial interface IUpdateCollection
{
    void GetTypeInfoCount();

    void GetTypeInfo();

    void GetIDsOfNames();

    void Invoke();

    [PreserveSig]
    int GetItem(int index, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IUpdate>))] out IUpdate update);

    void PutItem();

    void GetNewEnum();

    [PreserveSig]
    int GetCount(out int count);
}

[GeneratedComInterface]
[Guid("6A92B07A-D821-4682-B423-5C805022CC4D")]
internal partial interface IUpdate
{
    void GetTypeInfoCount();

    void GetTypeInfo();

    void GetIDsOfNames();

    void Invoke();

    void GetTitle();

    void GetAutoSelectOnWebSites();

    void GetBundledUpdates();

    void GetCanRequireSource();

    void GetCategories();

    void GetDeadline();

    void GetDeltaCompressedContentAvailable();

    void GetDeltaCompressedContentPreferred();

    void GetDescription();

    void GetEulaAccepted();

    void GetEulaText();

    void GetHandlerID();

    void GetIdentity();

    void GetImage();

    void GetInstallationBehavior();

    void GetIsBeta();

    [PreserveSig]
    int GetIsDownloaded(out short isDownloaded);
}
