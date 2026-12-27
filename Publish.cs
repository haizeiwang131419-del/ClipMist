using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

partial class PanelApp {
#if !LAB
    // Prepare all formats before opening the clipboard. Avoid OLE delayed rendering
    // and the second clipboard-open attempt made by OleFlushClipboard.
    [DllImport("user32.dll",SetLastError=true)] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetClipboardData(uint format,IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr h);
    sealed class FormatBlock:IDisposable {
        public uint Format;
        public IntPtr Block;
        public FormatBlock(uint fmt,byte[] bytes,int start=0){
            if(fmt==0 || bytes.Length<=start)throw new InvalidDataException();
            Format=fmt;
            Block=GlobalAlloc(0x42,(UIntPtr)(bytes.Length-start));
            if(Block==IntPtr.Zero)throw new OutOfMemoryException();
            var p=GlobalLock(Block);
            if(p==IntPtr.Zero){Dispose();throw new OutOfMemoryException();}
            try{Marshal.Copy(bytes,start,p,bytes.Length-start);}
            finally{GlobalUnlock(Block);}
        }
        public void Commit(){
            if(SetClipboardData(Format,Block)==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            Block=IntPtr.Zero; // Windows now owns this HGLOBAL.
        }
        public void Dispose(){if(Block!=IntPtr.Zero){GlobalFree(Block);Block=IntPtr.Zero;}}
    }
    static byte[] BitmapDib(Item a){
        var bitmap=a.ReadyImage??Item.Decode(a.Png,0);
        var enc=new BmpBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(bitmap,PixelFormats.Bgr24,null,0)));
        using(var stream=new MemoryStream()){enc.Save(stream);return stream.ToArray();}
    }
#endif
    uint Publish(Item a,uint initial){
#if LAB
        var data=a.AsData();MarkOwn(data);
        LabClipboard.SetDataObject(data,true);
        return GetClipboardSequenceNumber();
#else
        var formats=new List<FormatBlock>();
        try{
            formats.Add(new FormatBlock(RegisterClipboardFormat(OwnFormat),new byte[]{1}));
            if(a.Png.Length>0){
                formats.Add(new FormatBlock(RegisterClipboardFormat("PNG"),a.Png));
                formats.Add(new FormatBlock(8,BitmapDib(a),14));
            }
            if(a.Html.Length>0)formats.Add(new FormatBlock(RegisterClipboardFormat(DataFormats.Html),Encoding.UTF8.GetBytes(a.Html+"\0")));
            if(a.Rtf.Length>0)formats.Add(new FormatBlock(RegisterClipboardFormat(DataFormats.Rtf),Encoding.Default.GetBytes(a.Rtf+"\0")));
            if(a.Text.Length>0)formats.Add(new FormatBlock(13,Encoding.Unicode.GetBytes(a.Text+"\0")));
            if(a.Files.Length>0){
                byte[] paths=Encoding.Unicode.GetBytes(String.Join("\0",a.Files)+"\0\0");
                byte[] drop=new byte[20+paths.Length];drop[0]=20;drop[16]=1;
                Buffer.BlockCopy(paths,0,drop,20,paths.Length);
                formats.Add(new FormatBlock(15,drop));
            }
            if(formats.Count<2)throw new InvalidDataException();
            // Single-click text writes have a dedicated STA and can wait longer.
            int retries=app.Dispatcher.CheckAccess()?3:20;
            for(int i=0;!OpenClipboard(handle);i++){
                if(i>=retries)throw new InvalidOperationException("clipboard busy");
                System.Threading.Thread.Sleep(6);
            }
            try{
                if(GetClipboardSequenceNumber()!=initial)throw new InvalidOperationException("clipboard changed");
                if(!EmptyClipboard())throw new InvalidOperationException("cannot clear clipboard");
                foreach(var format in formats)format.Commit();
            }finally{CloseClipboard();}
            return GetClipboardSequenceNumber();
        }finally{foreach(var format in formats)format.Dispose();}
#endif
    }
}
