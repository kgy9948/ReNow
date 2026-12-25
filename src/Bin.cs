using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace ReplayLite
{
    /// <summary>
    /// 휴지통으로 옮기기. Windows 는 휴지통이 없는 드라이브(USB · 네트워크)나 휴지통보다 큰 파일이면 묻지 않고 완전히 지워 버린다
    /// → 그럴 때는 지우지 않고 알린다 (긴 녹화 · 외장 드라이브의 클립이 '휴지통으로 옮겼습니다' 하고 사라지던 문제).
    /// </summary>
    public static class Bin
    {
        /// <summary>휴지통에 넣을 수 없는 자리: 완전히 지울지 부른 쪽이 물어야 한다</summary>
        public sealed class NoBinException : IOException { public NoBinException() : base(I18n.T("이 자리에는 휴지통이 없거나 파일이 휴지통보다 커서 옮길 수 없습니다. 지우지 않았습니다.")) { } }

        /// <summary>휴지통으로. 넣을 수 없으면 지우지 않고 NoBinException</summary>
        public static void Recycle(string path) => Recycle(path, out _);

        internal static void Recycle(string path, out string inBin)
        {
            if (!File.Exists(path)) throw new FileNotFoundException(I18n.T("파일이 없습니다"), path);
            Exception err = null; string where = null;
            var t = new Thread(() => { try { where = Do(path); } catch (Exception ex) { err = ex; } }) { IsBackground = true };   // 셸은 STA 에서만
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            if (err != null) throw err is IOException ? err : new IOException(err.Message, err);
            inBin = where;
        }

        static string Do(string path)
        {
            var op = (IFileOperation)new FileOperationCom(); var sink = new Sink(); IShellItem item = null;
            try
            {
                Guid iid = typeof(IShellItem).GUID; Check(SHCreateItemFromParsingName(Path.GetFullPath(path), IntPtr.Zero, ref iid, out item));
                Check(op.SetOperationFlags(0x00080000 | 0x00100000 | 0x40 | 0x614));   // RECYCLEONDELETE · EARLYFAILURE · ALLOWUNDO · 창 없음
                Check(op.DeleteItem(item, sink)); int hr = op.PerformOperations();
                if (sink.NoBin) throw new NoBinException();
                if (sink.Result < 0) hr = sink.Result;
                if (hr < 0) throw new IOException(Marshal.GetExceptionForHR(hr)?.Message ?? "0x" + hr.ToString("X8"));
                op.GetAnyOperationsAborted(out bool cut); if (cut || File.Exists(path)) throw new IOException(I18n.T("다른 프로그램이 쓰고 있어 옮기지 못했습니다"));
                return sink.Where;
            }
            finally { if (item != null) Marshal.ReleaseComObject(item); Marshal.ReleaseComObject(op); }
        }
        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid iid, out IShellItem item);
        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")] class FileOperationCom { }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr ctx, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetParent(out IShellItem parent);
            [PreserveSig] int GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            [PreserveSig] int Advise(IntPtr sink, out uint cookie);
            [PreserveSig] int Unadvise(uint cookie);
            [PreserveSig] int SetOperationFlags(uint flags);
            [PreserveSig] int SetProgressMessage(IntPtr a);
            [PreserveSig] int SetProgressDialog(IntPtr a);
            [PreserveSig] int SetProperties(IntPtr a);
            [PreserveSig] int SetOwnerWindow(IntPtr h);
            [PreserveSig] int ApplyPropertiesToItem(IntPtr a);
            [PreserveSig] int ApplyPropertiesToItems(IntPtr a);
            [PreserveSig] int RenameItem(IntPtr a, IntPtr b, IntPtr c);
            [PreserveSig] int RenameItems(IntPtr a, IntPtr b);
            [PreserveSig] int MoveItem(IntPtr a, IntPtr b, IntPtr c, IntPtr d);
            [PreserveSig] int MoveItems(IntPtr a, IntPtr b);
            [PreserveSig] int CopyItem(IntPtr a, IntPtr b, IntPtr c, IntPtr d);
            [PreserveSig] int CopyItems(IntPtr a, IntPtr b);
            [PreserveSig] int DeleteItem(IShellItem item, IFileOperationProgressSink sink);
            [PreserveSig] int DeleteItems(IntPtr a);
            [PreserveSig] int NewItem(IntPtr a, uint b, IntPtr c, IntPtr d, IntPtr e);
            [PreserveSig] int PerformOperations();
            [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int hr);
            [PreserveSig] int PreRenameItem(uint f, IntPtr a, IntPtr n);
            [PreserveSig] int PostRenameItem(uint f, IntPtr a, IntPtr n, int hr, IntPtr created);
            [PreserveSig] int PreMoveItem(uint f, IntPtr a, IntPtr d, IntPtr n);
            [PreserveSig] int PostMoveItem(uint f, IntPtr a, IntPtr d, IntPtr n, int hr, IntPtr created);
            [PreserveSig] int PreCopyItem(uint f, IntPtr a, IntPtr d, IntPtr n);
            [PreserveSig] int PostCopyItem(uint f, IntPtr a, IntPtr d, IntPtr n, int hr, IntPtr created);
            [PreserveSig] int PreDeleteItem(uint f, IntPtr a);
            [PreserveSig] int PostDeleteItem(uint f, IntPtr a, int hr, IShellItem created);
            [PreserveSig] int PreNewItem(uint f, IntPtr d, IntPtr n);
            [PreserveSig] int PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint attr, int hr, IntPtr created);
            [PreserveSig] int UpdateProgress(uint total, uint done);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }

        sealed class Sink : IFileOperationProgressSink
        {
            public bool NoBin; public int Result; public string Where;
            const uint RecycleIfPossible = 0x80;   // TSF_DELETE_RECYCLE_IF_POSSIBLE: 휴지통에 넣을 수 없는 것에는 없다
            public int PreDeleteItem(uint f, IntPtr a) { if ((f & RecycleIfPossible) != 0) return 0; NoBin = true; return unchecked((int)0x80004004); }   // E_ABORT
            public int PostDeleteItem(uint f, IntPtr a, int hr, IShellItem created) { Result = hr; if (created != null) created.GetDisplayName(0x80058000, out Where); return 0; }
            public int StartOperations() => 0; public int FinishOperations(int hr) => 0; public int PreRenameItem(uint f, IntPtr a, IntPtr n) => 0; public int PostRenameItem(uint f, IntPtr a, IntPtr n, int hr, IntPtr c) => 0;
            public int PreMoveItem(uint f, IntPtr a, IntPtr d, IntPtr n) => 0; public int PostMoveItem(uint f, IntPtr a, IntPtr d, IntPtr n, int hr, IntPtr c) => 0; public int PreCopyItem(uint f, IntPtr a, IntPtr d, IntPtr n) => 0; public int PostCopyItem(uint f, IntPtr a, IntPtr d, IntPtr n, int hr, IntPtr c) => 0;
            public int PreNewItem(uint f, IntPtr d, IntPtr n) => 0; public int PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint at, int hr, IntPtr c) => 0; public int UpdateProgress(uint t, uint d) => 0; public int ResetTimer() => 0; public int PauseTimer() => 0; public int ResumeTimer() => 0;
        }
    }
}
