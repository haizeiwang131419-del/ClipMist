using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

partial class PanelApp {
    const string OwnFormat="ClipMist.Own.v1";
    static void MarkOwn(DataObject obj){
        if(obj!=null)obj.SetData(OwnFormat,new MemoryStream(new byte[]{1}),false);
    }
    internal static bool IsOwn(IDataObject obj){
        return obj!=null && obj.GetDataPresent(OwnFormat,false);
    }
    Item[] OrderedSelection(){
        var selected=new HashSet<Item>(list.SelectedItems.Cast<Item>());
        if(selected.Count==0)return new Item[0];
        return list.Items.Cast<Item>()
            .Select((a,i)=>new{Item=a,Index=i})
            .Where(x=>selected.Contains(x.Item))
            .OrderBy(x=>x.Item.Time)
            .ThenByDescending(x=>x.Index)
            .Select(x=>x.Item)
            .ToArray();
    }
    void CopySelected(){
        var items=OrderedSelection();
        if(items.Length==0)return;
        if(clickBusy){
            afterClick=delegate{if(OrderedSelection().SequenceEqual(items))CopySelected();};
            return;
        }
        CancelGroup();
        if(items.Length==1){ClickItem(items[0]);return;}
        if(items.All(a=>a.Files.Length>0 && a.Png.Length==0)){
            var files=items.SelectMany(a=>a.Files).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var merged=new Item{Files=files};
            merged.Describe();
            if(Copy(merged))Notice("已合并复制 "+files.Length+" 个文件","切回目标位置，按 Ctrl + V 粘贴");
            return;
        }
        if(items.All(a=>a.Files.Length==0 && a.Png.Length==0 && a.Text.Length>0)){
            var merged=Item.TextItem(String.Join(Environment.NewLine,items.Select(a=>a.Text)));
            if(Copy(merged))Notice("已合并复制 "+items.Length+" 条文本","切回目标位置，按 Ctrl + V 粘贴");
            return;
        }
        if(items.Any(a=>a.Png.Length>0) && items.All(a=>a.Files.Length==0 && (a.Png.Length>0 || a.Text.Length>0))){
            MergePictures(items);return;
        }
        Notice("无法将这些内容合并","请用「顺序粘贴」逐条贴");
    }
}
