using System.Runtime.InteropServices;

namespace FolderSizePopup.Services;

public enum ItemType
{
    ListItem = 50007,
    List = 50008,
    ToolBar = 50021,
    Tree = 50023,
    TreeItem = 50024,
    DataItem = 50029,
    Window = 50032
}

public sealed class ScreenItem
{
    private const int BoundsProperty = 30001;
    private const int TypeProperty = 30003;
    private const int NameProperty = 30005;
    private const int Descendants = 4;

    private static readonly IUIAutomation Automation = (IUIAutomation)Activator.CreateInstance(
        System.Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"))!)!;

    private readonly IUIAutomationElement _element;

    private ScreenItem(IUIAutomationElement element) => _element = element;

    public ItemType Type => _element.GetCurrentPropertyValue(TypeProperty) is int type ? (ItemType)type : 0;

    public string Name => _element.GetCurrentPropertyValue(NameProperty) as string ?? "";

    public System.Windows.Rect Area => _element.GetCurrentPropertyValue(BoundsProperty) is double[] { Length: 4 } area
        ? new System.Windows.Rect(area[0], area[1], Math.Max(0, area[2]), Math.Max(0, area[3]))
        : System.Windows.Rect.Empty;

    public ScreenItem? Parent => Wrap(Automation.ControlViewWalker.GetParentElement(_element));

    public static ScreenItem? At(int x, int y) => Wrap(Automation.ElementFromPoint(new UiaPoint { X = x, Y = y }));

    public static IEnumerable<ScreenItem> Find(nint window, ItemType type)
    {
        var found = Automation.ElementFromHandle(window)?.FindAll(Descendants, Automation.CreatePropertyCondition(TypeProperty, (int)type));
        for (var i = 0; i < (found?.Length ?? 0); i++)
        {
            if (Wrap(found!.GetElement(i)) is { } item) yield return item;
        }
    }

    private static ScreenItem? Wrap(IUIAutomationElement? element) => element is null ? null : new ScreenItem(element);

    [StructLayout(LayoutKind.Sequential)]
    public struct UiaPoint { public int X, Y; }

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        IUIAutomationElement? ElementFromHandle(nint window);
        IUIAutomationElement? ElementFromPoint(UiaPoint point);
        void GetFocusedElement();
        void GetRootElementBuildCache();
        void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache();
        void GetFocusedElementBuildCache();
        void CreateTreeWalker();
        IUIAutomationTreeWalker ControlViewWalker { get; }
        void GetContentViewWalker();
        void GetRawViewWalker();
        void GetRawViewCondition();
        void GetControlViewCondition();
        void GetContentViewCondition();
        void CreateCacheRequest();
        void CreateTrueCondition();
        void CreateFalseCondition();
        [return: MarshalAs(UnmanagedType.IUnknown)] object CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        IUIAutomationElementArray? FindAll(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition);
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)] object? GetCurrentPropertyValue(int property);
    }

    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElementArray
    {
        int Length { get; }
        IUIAutomationElement? GetElement(int index);
    }

    [ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTreeWalker
    {
        IUIAutomationElement? GetParentElement(IUIAutomationElement element);
    }
}
