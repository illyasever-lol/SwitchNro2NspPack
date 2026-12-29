using System.Runtime.InteropServices;
using System.Text;

namespace SwitchNro2NspPack;

internal static class Pickers
{
    private const uint OFN_FILEMUSTEXIST = 0x1000;
    private const uint OFN_PATHMUSTEXIST = 0x0800;
    private const uint OFN_EXPLORER = 0x80000;
    private const uint BIF_RETURNONLYFSDIRS = 0x0001;
    private const uint BIF_NEWDIALOGSTYLE = 0x0040;

    // All string pointers are IntPtr so the struct is strictly blittable;
    // Marshal.SizeOf<T> cannot compute a layout for managed string fields.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OPENFILENAMEW
    {
        public uint lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public IntPtr lpstrFilter;
        public IntPtr lpstrCustomFilter;
        public uint nMaxCustFilter;
        public uint nFilterIndex;
        public IntPtr lpstrFile;
        public uint nMaxFile;
        public IntPtr lpstrFileTitle;
        public uint nMaxFileTitle;
        public IntPtr lpstrInitialDir;
        public IntPtr lpstrTitle;
        public uint Flags;
        public ushort nFileOffset;
        public ushort nFileExtension;
        public IntPtr lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
        public IntPtr pvReserved;
        public uint dwReserved;
        public uint FlagsEx;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BROWSEINFOW
    {
        public IntPtr hwndOwner;
        public IntPtr pidlRoot;
        public IntPtr pszDisplayName;
        public IntPtr lpszTitle;
        public uint ulFlags;
        public IntPtr lpfn;
        public IntPtr lParam;
        public int iImage;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOpenFileNameW(ref OPENFILENAMEW ofn);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHBrowseForFolderW(ref BROWSEINFOW bi);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder path);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr ptr);

    public static string? File(IntPtr owner, string title, string filter, string? initialDir = null)
    {
        List<IntPtr> alloc = [];
        IntPtr allocUni(string s)
        {
            IntPtr p = Marshal.StringToHGlobalUni(s);
            alloc.Add(p);
            return p;
        }
        IntPtr fileBuf = Marshal.AllocHGlobal(32768 * sizeof(char));
        alloc.Add(fileBuf);
        try
        {
            Marshal.WriteInt16(fileBuf, 0);
            var ofn = new OPENFILENAMEW
            {
                lStructSize = (uint)Marshal.SizeOf<OPENFILENAMEW>(),
                hwndOwner = owner,
                lpstrFilter = allocUni(filter.Replace('|', '\0') + "\0\0"),
                lpstrFile = fileBuf,
                nMaxFile = 32768,
                lpstrInitialDir = initialDir is { Length: > 0 } ? allocUni(initialDir) : IntPtr.Zero,
                lpstrTitle = allocUni(title),
                Flags = OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_EXPLORER,
            };
            if (!GetOpenFileNameW(ref ofn))
                return null;
            return Marshal.PtrToStringUni(fileBuf);
        }
        finally
        {
            foreach (var p in alloc)
                Marshal.FreeHGlobal(p);
        }
    }

    public static string? Folder(IntPtr owner, string title, string? initialDir = null)
    {
        List<IntPtr> alloc = [];
        IntPtr titlePtr = Marshal.StringToHGlobalUni(title);
        IntPtr displayPtr = Marshal.AllocHGlobal(260 * sizeof(char));
        alloc.Add(titlePtr);
        alloc.Add(displayPtr);
        try
        {
            var bi = new BROWSEINFOW
            {
                hwndOwner = owner,
                pszDisplayName = displayPtr,
                lpszTitle = titlePtr,
                ulFlags = BIF_RETURNONLYFSDIRS | BIF_NEWDIALOGSTYLE,
            };
            IntPtr pidl = SHBrowseForFolderW(ref bi);
            if (pidl == IntPtr.Zero)
                return null;
            try
            {
                var path = new StringBuilder(32768);
                return SHGetPathFromIDListW(pidl, path) ? path.ToString() : null;
            }
            finally
            {
                CoTaskMemFree(pidl);
            }
        }
        finally
        {
            foreach (var p in alloc)
                Marshal.FreeHGlobal(p);
        }
    }
}
