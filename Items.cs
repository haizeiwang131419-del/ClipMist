#if LAB
using Clipboard=LabClipboard;
#endif
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.IO;
using System.Linq;
using System.Collections.Specialized;
class Item {
    public string Text="",Html="",Rtf="";
    public long Time=DateTime.Now.Ticks;
    public byte[] Png=new byte[0];
    public string[] Files=new string[0];
    public string Id=Guid.NewGuid().ToString("N");
    public string Preview{get;set;}
    public string Meta{get;set;}
    public string Stamp{get{var t=new DateTime(Time);return t.ToString(t.Date==DateTime.Today?"HH:mm":"MM/dd");}}
    public BitmapSource ReadyImage;
    public int ImageWidth{get{return Png.Length>=24?Big(16):0;}}
    public int ImageHeight{get{return Png.Length>=24?Big(20):0;}}
    public string Glyph{get;set;}
    public ImageSource Thumb{get;set;}
    public int Size {get{return Png.Length+2*(Text.Length+Html.Length+Rtf.Length+Files.Sum(x=>x.Length));}}
    public static Item TextItem(string s){var a=new Item{Text=s};a.Describe();return a;}
    public static BitmapImage Decode(byte[] data,int desired){
        var b=new BitmapImage();
        using(var s=new MemoryStream(data)){
            b.BeginInit();b.CacheOption=BitmapCacheOption.OnLoad;
            if(desired>0)b.DecodePixelWidth=desired;
            b.StreamSource=s;b.EndInit();b.Freeze();
        }
        return b;
    }
    public void Describe(){
        string kind="文本"; Glyph="\uE8A5";string label=Text;
        if(Files.Length>0){kind="文件";Glyph="\uE8B7";label=String.Join("、",Files.Select(p=>Path.GetFileName(p)));if(Files.Length>1)label=Files.Length+" 个文件 · "+label;}
        else if(Png.Length>0){kind="图片";Glyph="\uEB9F";Thumb=Decode(Png,84);if(String.IsNullOrWhiteSpace(label))label="图片  "+ThumbSize();}
        else if(Regex.IsMatch(Text,@"^https?://\S+$",RegexOptions.IgnoreCase)){kind="链接";Glyph="\uE71B";}
        else if(Html.Length>0 || Rtf.Length>0){kind="富文本";Glyph="\uE8D2";}
        if(String.IsNullOrWhiteSpace(label))label=kind;
        Preview=Regex.Replace(label.Substring(0,Math.Min(400,label.Length)),@"\s+"," ").Trim();
        var t=new DateTime(Time);
        Meta=kind+"   ·   "+t.ToString(t.Date==DateTime.Today?"HH:mm":"MM/dd  HH:mm");
    }
    string ThumbSize(){return Png.Length<24?"":Big(16)+" × "+Big(20);}
    int Big(int i){return Png[i]*16777216+Png[i+1]*65536+Png[i+2]*256+Png[i+3];}
    public static Item Read(){
        var d=Clipboard.GetDataObject();
        if(d==null || PanelApp.IsOwn(d) || d.GetDataPresent("Clipboard Viewer Ignore",false) || d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing",false) || d.GetDataPresent("ClipboardIgnore",false) || d.GetDataPresent("CanIncludeInClipboardHistory",false))return null;
        Item a=new Item();
        if(d.GetDataPresent(DataFormats.FileDrop))a.Files=d.GetData(DataFormats.FileDrop) as string[] ?? new string[0];
        if(a.Files.Length==0) {
            if(d.GetDataPresent(DataFormats.UnicodeText))a.Text=d.GetData(DataFormats.UnicodeText) as string??"";
            if(d.GetDataPresent(DataFormats.Html,false))a.Html=d.GetData(DataFormats.Html,false) as string??"";
            if(d.GetDataPresent(DataFormats.Rtf,false))a.Rtf=d.GetData(DataFormats.Rtf,false) as string??"";
            if(a.Text.Length==0 && Clipboard.ContainsImage()){
                var b=Clipboard.GetImage();
                if(b!=null && (long)b.PixelWidth*b.PixelHeight<42000000){
                    var enc=new PngBitmapEncoder();
                    var pic=new FormatConvertedBitmap(b,PixelFormats.Bgr24,null,0);
                    enc.Frames.Add(BitmapFrame.Create(pic));
                    using(var stream=new MemoryStream()){enc.Save(stream);a.Png=stream.ToArray();}
                }
            }
        }
        if(a.Size==0 || a.Size>16*1024*1024)return null;
        a.Describe();return a;
    }
    public DataObject AsData(){
        DataObject obj=new DataObject();
        if(Png.Length>0){
            obj.SetImage(ReadyImage??Decode(Png,0));
            obj.SetData("PNG",new MemoryStream(Png,false),false);
        }
        if(Text.Length>0)obj.SetText(Text,TextDataFormat.UnicodeText);
        if(Html.Length>0)obj.SetData(DataFormats.Html,Html);
        if(Rtf.Length>0)obj.SetData(DataFormats.Rtf,Rtf);

        if(Files.Length>0){var f=new StringCollection();f.AddRange(Files);obj.SetFileDropList(f);}
        return obj;
    }
    public byte[] Pack(){
        using(var s=new MemoryStream())using(var w=new BinaryWriter(s)){
            w.Write(Time);w.Write(Text);w.Write(Html);w.Write(Rtf);w.Write(Png.Length);w.Write(Png);
            w.Write(Files.Length);foreach(var name in Files)w.Write(name);w.Flush();
            return ProtectedData.Protect(s.ToArray(),null,DataProtectionScope.CurrentUser);
        }
    }
    public static Item Unpack(string path){
        using(var r=new BinaryReader(new MemoryStream(ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser)))){
            var a=new Item{Id=Path.GetFileNameWithoutExtension(path),Time=r.ReadInt64(),Text=r.ReadString(),Html=r.ReadString(),Rtf=r.ReadString()};
            a.Png=r.ReadBytes(r.ReadInt32());a.Files=new string[r.ReadInt32()];
            for(int i=0;i<a.Files.Length;i++)a.Files[i]=r.ReadString();
            a.Describe();return a;
        }
    }
}
partial class PanelApp {
    string folder;
    List<Item> all=new List<Item>();
    string ItemFile(Item a){return Path.Combine(folder,a.Id+".clip");}
    List<Item> ReadStore(){
        var entries=new List<Item>();
        foreach(string path in Directory.GetFiles(folder,"*.clip")){
            try{entries.Add(Item.Unpack(path));}catch{}
        }
        return entries.OrderByDescending(e=>e.Time).ToList();
    }
    void Capture(Item a,byte[] packed=null){
        if(a==null)return;
        if(all.Count>0){
            var b=all[0];
            if(a.Text==b.Text && a.Html==b.Html && a.Rtf==b.Rtf && a.Files.SequenceEqual(b.Files) && a.Png.SequenceEqual(b.Png))return;
        }
        File.WriteAllBytes(ItemFile(a),packed??a.Pack());
        all.Insert(0,a);
        long size=all.Sum(e=>(long)e.Size);
        while(all.Count>200 || size>100*1024*1024){
            var old=all.Last();size-=old.Size;File.Delete(ItemFile(old));all.Remove(old);
            queue=new Queue<Item>(queue.Where(e=>e!=old));
        }
        if(queue.Count==0 && bound)StopQueue();
        var live=list.ItemsSource as System.Collections.ObjectModel.ObservableCollection<Item>;
        if(live!=null && String.IsNullOrWhiteSpace(search.Text)){
            while(live.Count>=all.Count)live.RemoveAt(live.Count-1);
            live.Insert(0,a);
            if(list.SelectedItems.Count==0)list.ScrollIntoView(a);
            UpdateListHeader();
        }else Refresh();
    }
}
