using Microsoft.Win32;

namespace FolderSizePopup.Services;

public static class ContextMenuHelper
{
    public static void Remove()
    {
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Directory\shell\FolderSizePopup", false);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Directory\Background\shell\FolderSizePopup", false);
    }
}
