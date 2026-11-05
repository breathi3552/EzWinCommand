using System.Runtime.InteropServices;

namespace EzWin.Desktop.Views;

internal static class NativeFileDialog
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string lpstrFilter;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string? lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public IntPtr lpstrFile;
        public int nMaxFile;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string? lpstrFileTitle;
        public int nMaxFileTitle;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string? lpstrInitialDir;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string? lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string? lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        [MarshalAs(UnmanagedType.LPTStr)]
        public string? lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int flagsEx;
    }

    [DllImport("comdlg32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool GetOpenFileName([In, Out] ref OpenFileName ofn);

    public static string? ShowOpenFileDialog(string title, string filter = "EzWin Plugin (*.ezplugin;*.zip)\0*.ezplugin;*.zip\0All Files (*.*)\0*.*\0\0")
    {
        const int maxFileLen = 2048;
        var fileBuffer = Marshal.AllocHGlobal(maxFileLen * Marshal.SystemDefaultCharSize);
        try
        {
            // Zero-initialize buffer
            for (int i = 0; i < maxFileLen * Marshal.SystemDefaultCharSize; i++)
            {
                Marshal.WriteByte(fileBuffer, i, 0);
            }

            var ofn = new OpenFileName
            {
                lStructSize = Marshal.SizeOf<OpenFileName>(),
                hwndOwner = IntPtr.Zero,
                lpstrFilter = filter,
                lpstrFile = fileBuffer,
                nMaxFile = maxFileLen,
                lpstrTitle = title,
                Flags = 0x00000800 | 0x00001000 // OFN_PATHMUSTEXIST | OFN_FILEMUSTEXIST
            };

            if (GetOpenFileName(ref ofn))
            {
                return Marshal.PtrToStringAuto(fileBuffer);
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(fileBuffer);
        }
    }
}
