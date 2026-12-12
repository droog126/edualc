using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace EdualcControl {
    internal static partial class FolderPicker {
        [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
        class FileOpen {}
        [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Dialog {
            [PreserveSig] int Show(IntPtr hwnd);
            void SetFileTypes(uint n,IntPtr p);
            void SetFileTypeIndex(uint i);
            void GetFileTypeIndex(out uint i);
            void Advise(IntPtr a,out uint b);
            void Unadvise(uint a);
            void SetOptions(uint flags);
            void GetOptions(out uint flags);
            void SetDefaultFolder(Item item);
            void SetFolder(Item item);
            void GetFolder(out Item item);
            void GetCurrentSelection(out Item item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string name);
            void GetFileName(out IntPtr name);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
            void GetResult(out Item result);
            void AddPlace(Item item,uint alignment);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)]string ext);
            void Close(int reason);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr filter);
            void GetResults(out ItemArray results);
            void GetSelectedItems(out ItemArray items);
        }
        [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ItemArray {
            void BindToHandler(IntPtr ctx,IntPtr handler,IntPtr guid,out IntPtr result);
            void GetPropertyStore(int flags,IntPtr guid,out IntPtr store);
            void GetPropertyDescriptionList(IntPtr key,IntPtr guid,out IntPtr list);
            void GetAttributes(uint flags,uint mask,out uint attrs);
            void GetCount(out uint count);
            void GetItemAt(uint index,out Item result);
        }
        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Item{
            void BindToHandler(IntPtr a,IntPtr b,IntPtr c,out IntPtr d);
            void GetParent(out Item p);
            void GetDisplayName(uint form,out IntPtr name);
        }
        static void Configure(Dialog dialog,bool multiple){
            uint flags;dialog.GetOptions(out flags);
            const uint pickFolders=0x20,forceFileSystem=0x40,pathMustExist=0x800,dontAddToRecent=0x02000000,noChangeDirectory=0x8,allowMultiSelect=0x200;
            dialog.SetOptions(flags|pickFolders|forceFileSystem|pathMustExist|dontAddToRecent|noChangeDirectory|(multiple?allowMultiSelect:0u));
            dialog.SetTitle(multiple?"按住 Ctrl 或 Shift 选择多个文件夹":"选择要共享给 edualc 的文件夹");
            dialog.SetOkButtonLabel("选择文件夹");
        }
        static string[] ReadResults(ItemArray picked){
            uint count;picked.GetCount(out count);
            var paths=new List<string>();
            for(uint i=0;i<count;i++){
                Item item;picked.GetItemAt(i,out item);
                try{
                    IntPtr p;item.GetDisplayName(0x80058000,out p);
                    try{paths.Add(Marshal.PtrToStringUni(p));}finally{Marshal.FreeCoTaskMem(p);}
                }finally{Marshal.FinalReleaseComObject(item);}
            }
            return paths.ToArray();
        }
        public static string[] Choose(Window owner, bool multiple=false){
            Dialog dialog=null;
            ItemArray picked=null;
            try{
                dialog=(Dialog)new FileOpen();
                Configure(dialog,multiple);
                int result=dialog.Show(new WindowInteropHelper(owner).Handle);
                if(result==unchecked((int)0x800704C7))return new string[0];
                if(result<0)Marshal.ThrowExceptionForHR(result);
                dialog.GetResults(out picked);
                return ReadResults(picked);
            }catch(COMException){
                using(var picker=new System.Windows.Forms.FolderBrowserDialog{Description="选择要共享给 edualc 的文件夹",ShowNewFolderButton=false})
                    return picker.ShowDialog()==System.Windows.Forms.DialogResult.OK?new[]{picker.SelectedPath}:new string[0];
            }finally{
                if(picked!=null)Marshal.FinalReleaseComObject(picked);
                if(dialog!=null)Marshal.FinalReleaseComObject(dialog);
            }
        }
    }
}
