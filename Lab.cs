#if LAB
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Clipboard=LabClipboard;
static class LabClipboard {
    public static uint sequence;
    public static Action notify;
    static IDataObject current=new DataObject();
    public static void SetText(string s){var d=new DataObject();d.SetText(s);SetDataObject(d,true);}
    public static int writeDelay;
    public static void SetDataObject(object data,bool persist){if(writeDelay>0)System.Threading.Thread.Sleep(writeDelay);current=(IDataObject)data;sequence++;notify();}
    public static int delay,reads;
    public static IDataObject GetDataObject(){
        var d=current;reads++;
        if(delay>0)System.Threading.Thread.Sleep(delay);
        return d;
    }
    public static string GetText(){return current.GetData(DataFormats.UnicodeText) as string;}
    public static bool ContainsImage(){return current.GetDataPresent(DataFormats.Bitmap);}
    public static System.Windows.Media.Imaging.BitmapSource GetImage(){return (System.Windows.Media.Imaging.BitmapSource)current.GetData(DataFormats.Bitmap);}
}
partial class PanelApp {
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] keys);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref System.Runtime.InteropServices.ComTypes.STGMEDIUM medium);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    void CheckOle(string format,string expected){
        var obj=(System.Runtime.InteropServices.ComTypes.IDataObject)Clipboard.GetDataObject();
        var fmt=new System.Runtime.InteropServices.ComTypes.FORMATETC{
            cfFormat=unchecked((short)DataFormats.GetDataFormat(format).Id),
            dwAspect=System.Runtime.InteropServices.ComTypes.DVASPECT.DVASPECT_CONTENT,
            lindex=-1,tymed=System.Runtime.InteropServices.ComTypes.TYMED.TYMED_HGLOBAL};
        System.Runtime.InteropServices.ComTypes.STGMEDIUM med;
        obj.GetData(ref fmt,out med);
        try{
            IntPtr p=GlobalLock(med.unionmember);
            Require(p!=IntPtr.Zero,"OLE handle "+format);
            try{
                if(format==DataFormats.Rtf)Require(Marshal.PtrToStringAnsi(p)==expected,"OLE RTF");
                else if(expected!=null)Require(Marshal.PtrToStringUni(p)==expected,"OLE text");
                else Require(Marshal.ReadByte(p)==(format=="PNG"?137:1),"OLE marker");
            }finally{GlobalUnlock(med.unionmember);}
        }finally{ReleaseStgMedium(ref med);}
        Log("Windows OLE "+format+" OK");
    }
    static void Log(string msg){File.AppendAllText("lab.log",msg+Environment.NewLine);}
    public static int Isolate(){
        File.WriteAllText("lab.log","Isolated clipboard adapter, off-screen WPF window\n");
        return Main(new[]{"--test"});
    }
    void Pump(int ms){
        var frame=new DispatcherFrame();
        var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
        t.Tick+=delegate{t.Stop();frame.Continue=false;};
        t.Start();Dispatcher.PushFrame(frame);
    }
    void Mod(int vk){
        var keys=new byte[256];if(vk!=0){keys[vk]=128;keys[vk==17?162:160]=128;}
        SetKeyboardState(keys);
    }
    void CtrlC(){
        Mod(17);
        var key=new KeyEventArgs(Keyboard.PrimaryDevice,HwndSource.FromHwnd(handle),Environment.TickCount,Key.C){RoutedEvent=Keyboard.PreviewKeyDownEvent};
        list.RaiseEvent(key);Mod(0);
        Log("Ctrl+C handled="+key.Handled);
    }
    void Choose(int ix,int vk){
        var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(ix);
        Mod(vk);
        var ev=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left);
        ev.RoutedEvent=UIElement.MouseLeftButtonDownEvent;
        row.RaiseEvent(ev);
        ClickRow(row);
        Mod(0);
    }
    static Item SampleImage(byte red,byte green,byte blue){
        int w=440,h=116;
        byte[] rgb=new byte[w*h*3];
        for(int i=0;i<rgb.Length;i+=3){rgb[i]=blue;rgb[i+1]=green;rgb[i+2]=red;}
        var b=System.Windows.Media.Imaging.BitmapSource.Create(w,h,96,96,System.Windows.Media.PixelFormats.Bgr24,null,rgb,w*3);
        var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
        using(var stream=new MemoryStream()){enc.Save(stream);var a=new Item{Png=stream.ToArray()};a.Describe();return a;}
    }
    void AwaitMerge(uint seq){
        for(int i=0;i<100 && Clipboard.sequence==seq;i++)Pump(35);
        Require(Clipboard.sequence!=seq && Clipboard.ContainsImage(),"merged image missing");
        Require(IsOwn(Clipboard.GetDataObject()),"merge marker");
        Pump(110);
    }
    void VerifyRichImages(string rtf,int count){
        var doc=new System.Windows.Documents.FlowDocument();
        var range=new System.Windows.Documents.TextRange(doc.ContentStart,doc.ContentEnd);
        using(var stream=new MemoryStream(System.Text.Encoding.ASCII.GetBytes(rtf)))range.Load(stream,DataFormats.Rtf);
        int found=0;
        for(var t=doc.ContentStart;t!=null;t=t.GetNextContextPosition(System.Windows.Documents.LogicalDirection.Forward)){
            var element=t.GetAdjacentElement(System.Windows.Documents.LogicalDirection.Forward) as Image;
            if(element!=null && element.Source!=null)found++;
        }
        Log("WPF rich text import, images="+found);
        Require(found==count,"missing inline images");
    }
    // All foreground, key and clipboard I/O in these tests is local to the lab.
    bool labSlack,labRegistered,labKeysDown,labSendOk=true;
    string labProcess="Slack";
    string labRoom="room-1";
    System.Collections.Generic.List<string> deliveries=new System.Collections.Generic.List<string>();
    void BeginTestPaste(){
        labSlack=true;Pump(100);
        Require(labRegistered,labProcess+" hotkey not armed");
        bool handled=false;
        Messages(handle,0x0312,(IntPtr)3,(IntPtr)0x560002,ref handled);
        Require(handled && !labRegistered,"one-shot trigger");
    }
    void AwaitPaste(params string[] expected){
        for(int n=0;n<110 && bundle!=null;n++)Pump(40);
        Require(!labRegistered && bundle==null,"one-shot released");
        Require(deliveries.SequenceEqual(expected),"separate outputs: "+String.Join(",",deliveries));
        deliveries.Clear();labSlack=false;
    }
    void CheckPictures(){
        var a=SampleImage(20,110,230);Capture(a);
        var b=SampleImage(250,140,30);Capture(b);
        win.UpdateLayout();Choose(1,0);Choose(0,17);
        uint seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        Require(Clipboard.GetImage().PixelHeight==116,"must not stitch");
        Require(all.Count==2 && !labRegistered,"outside Slack stays unbound");
        CheckOle("PNG",null);
        VerifyRichImages((string)Clipboard.GetDataObject().GetData(DataFormats.Rtf),2);
        Shot("ready");
        labKeysDown=true;BeginTestPaste();Pump(160);
        Require(deliveries.Count==0,"wait for modifiers");
        labKeysDown=false;AwaitPaste("blue","orange");
        Require(all.Count==2,"no echo");
        Log("Two original images, one paste, key release and no echo OK");
        labProcess="ChatGPT";
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        BeginTestPaste();AwaitPaste("blue","orange");
        Log("Two-image paste elapsed="+elapsed.ElapsedMilliseconds+"ms");
        Require(elapsed.ElapsedMilliseconds<880,"two-image dispatch slow");
        Log("Codex (ChatGPT.exe) two independent images OK");
        ClearHistory();Capture(a);
        string caption="测试通过 · A {B} \\ OK\r\n第二行 🚙";
        Capture(Item.TextItem(caption));win.UpdateLayout();Choose(1,0);Choose(0,16);
        seq=Clipboard.sequence;
        B("Merge").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));AwaitMerge(seq);
        var mixed=Clipboard.GetImage();
        Require(mixed.PixelHeight==116,"caption baked into image");
        var rtf=(string)Clipboard.GetDataObject().GetData(DataFormats.Rtf);
        Require(rtf.Contains(@"\pngblip") && rtf.IndexOf(@"\pngblip")<rtf.IndexOf("OK"),"RTF order");
        CheckOle(DataFormats.Rtf,rtf);
        VerifyRichImages(rtf,1);
        using(var box=new System.Windows.Forms.RichTextBox()){
            box.Rtf=rtf;
            Require(box.Text.Contains("测试通过") && box.Text.Contains("第二行") && box.Text.Contains("{B}") && box.Text.Contains("🚙") && box.Text.Contains("\n"),"Windows rich text import");
        }
        BeginTestPaste();AwaitPaste("blue",caption);
        Require(all.Count==2,"mixed self capture");
        Log("Screenshot and text via Shift+button, Windows rich text import OK");
        Capture(SampleImage(250,140,30));list.SelectAll();win.UpdateLayout();Shot("compact");
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        rtf=(string)Clipboard.GetDataObject().GetData(DataFormats.Rtf);
        Require(rtf.IndexOf(@"\pngblip")<rtf.IndexOf("OK") && rtf.LastIndexOf(@"\pngblip")>rtf.IndexOf("OK"),"triple order");
        BeginTestPaste();AwaitPaste("blue","orange",caption);
        VerifyRichImages(rtf,2);
        Log("Codex editable text + two images OK");
        labProcess="Codex";
        ClearHistory();Capture(Item.TextItem("First"));Capture(SampleImage(20,110,230));
        list.SelectAll();seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        rtf=(string)Clipboard.GetDataObject().GetData(DataFormats.Rtf);
        Require(rtf.IndexOf("First")<rtf.IndexOf(@"\pngblip"),"reverse order");
        BeginTestPaste();AwaitPaste("blue","First");
        Log("Codex.exe text remains separate after image OK");
        foreach(string process in new[]{"Weixin","WeChat","WXWork","ms-teams","Feishu","DingTalk","Discord","QQ","Telegram"}){
            Require(SupportedComposer(process),"unsupported process "+process);
        }
        labProcess="Weixin";
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        BeginTestPaste();AwaitPaste("First","blue");
        Log("Weixin mixed paste OK");
        labProcess="chrome";
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        labSlack=true;Pump(90);Require(!labRegistered,"unexpected browser auto-binding");
        B("Merge").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump(70);
        BeginTestPaste();AwaitPaste("First","blue");
        Log("One-time other app mode OK");
        labProcess="Slack";
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        BeginTestPaste();Pump(230);labRoom="room-2";AwaitPaste("First");
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        BeginTestPaste();Pump(220);Clipboard.SetText("Other content");AwaitPaste("First");
        Require(Clipboard.GetText()=="Other content","must keep external clipboard");
        Pump(190);
        list.SelectAll();seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        BeginTestPaste();labSlack=false;AwaitPaste();
        seq=Clipboard.sequence;CtrlC();AwaitMerge(seq);
        labSendOk=false;BeginTestPaste();AwaitPaste();labSendOk=true;
        Log("Focus, room, external copy, key dispatch failure cancellation OK");
        ClearHistory();
    }
    void Lab(){
        try{
            testing=false;
            SetUp();
            string[] data={"Alpha 甲","Beta 乙","Gamma 丙"};
            foreach(string s in data){Clipboard.SetText(s);Pump(165);}
            Log("external count="+all.Count);
            Require(all.Count==3,"external capture");
            win.UpdateLayout();
            Choose(2,0);Pump(100);
            Log("mouse selection="+list.SelectedIndex+" copied="+(Clipboard.GetText()==data[0]));
            Require(list.SelectedIndex==2 && Clipboard.GetText()==data[0],"routed click");
            Clipboard.writeDelay=350;
            var sw=Stopwatch.StartNew();
            Choose(0,0);
            long handledAt=sw.ElapsedMilliseconds;
            Choose(1,0);
            Pump(45);
            Log("350ms simulated slow write: click handler="+handledAt+"ms, second selection by "+sw.ElapsedMilliseconds+"ms");
            Require(handledAt<160 && sw.ElapsedMilliseconds<310 && list.SelectedIndex==1,"highlight waits on write");
            Clipboard.writeDelay=0;Pump(750);
            Require(Clipboard.GetText()==data[1],"latest click must win");
            sw.Restart();
            for(int i=0;i<40;i++){Choose(i%3,0);Require(list.SelectedIndex==i%3,"instant selection "+i);}
            Log("40 clicks ms="+sw.ElapsedMilliseconds);
            Pump(240);
            Require(Clipboard.GetText()==data[2] && all.Count==3,"rapid clicks copied latest only");
            Log("after clicks count="+all.Count);
            Choose(2,0);Choose(0,17);
            Log("Ctrl selection="+list.SelectedItems.Count);
            CtrlC();Pump(170);
            var output=new System.Windows.Controls.TextBox{AcceptsReturn=true};
            var other=new Window{Left=-10000,ShowInTaskbar=false,ShowActivated=false,Content=output,Width=250,Height=100};other.Show();
            output.SelectedText=Clipboard.GetText();
            bool merged=output.Text==data[0]+"\r\n"+data[2];
            Log("Ctrl-click, Ctrl+C to separate textbox="+merged);
            Choose(2,0);Choose(0,16);
            Log("Shift selection="+list.SelectedItems.Count);
            Shot("multiselect");
            CtrlC();Pump(180);
            CheckOle(DataFormats.UnicodeText,String.Join("\r\n",data));
            CheckOle("ClipMist.Own.v1",null);
            Shot("merged");
            bool range=Clipboard.GetText()==String.Join("\r\n",data);
            Log("Shift-click, Ctrl+C="+range+" history="+all.Count);
            // Re-publish the same data with a new clipboard sequence number, as a clipboard relay would.
            var orig=all.Last();
            ClickItem(orig);Pump(90);
            var echo=Clipboard.GetDataObject();
            var replay=new DataObject();
            foreach(string fmt in echo.GetFormats(false)){
                if(fmt.StartsWith("ClipMist") || fmt==DataFormats.UnicodeText)replay.SetData(fmt,echo.GetData(fmt,false));
            }
            Clipboard.SetDataObject(replay,true);Pump(210);
            Log("after re-publish count="+all.Count);
            Require(all.Count==3 && merged && range,"clipboard regression");
            Require(IsOwn(replay),"missing marker");
            writeTime=unchecked(Environment.TickCount-8000);
            Clipboard.SetDataObject(replay,true);Pump(150);
            Require(all.Count==3,"delayed marked echo");
            ClickItem(orig);Pump(90);Clipboard.SetText(orig.Text);Pump(150);
            Require(all.Count==3,"stripped marker echo");
            Log("Delayed and stripped echoes OK");
            int readStart=Clipboard.reads;
            for(int i=0;i<500;i++)Clipboard.notify();
            Pump(190);
            Require(Clipboard.reads-readStart<=1 && all.Count==3,"event storm");
            Log("500 repeated notifications, reads="+(Clipboard.reads-readStart));
            var before=all.ToArray();
            list.SelectAll();B("Merge").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(Clipboard.GetText()==String.Join("\r\n",data),"merge button");
            Require(all.SequenceEqual(before),"no reorder");
            search.Text="Gamma";win.UpdateLayout();Choose(0,0);CtrlC();Pump(100);
            Require(Clipboard.GetText()==data[2],"filtered copy");
            search.Clear();list.UnselectAll();win.UpdateLayout();
            Log("Merge button, order, search OK");
            Clipboard.delay=430;
            Clipboard.SetText("Slow source");
            sw.Restart();Pump(120);
            Choose(0,0);
            Pump(55);var elapsed=sw.ElapsedMilliseconds;
            Log("430ms read, UI click finished by "+elapsed+"ms");
            Require(elapsed<340 && Clipboard.GetText()==data[2],"UI blocked");
            Clipboard.delay=0;Pump(530);
            Require(all.Count==4 && all[0].Text=="Slow source","worker capture");
            Clipboard.SetText("New input");Pump(180);
            Require(all.Count==5 && all[0].Text=="New input","next external copy");
            Clipboard.delay=300;Clipboard.SetText("Late capture");Pump(110);
            ClearHistory();Clipboard.delay=0;Pump(390);
            Require(all.Count==0 && ReadStore().Count==0,"clear race");
            Log("New external copies, clear while busy OK");
            CheckPictures();
            foreach(string f in new[]{"A","B"}){var file=new Item{Files=new[]{Path.GetFullPath(f+".txt")}};file.Describe();Capture(file);}
            list.SelectAll();CtrlC();
            var files=Clipboard.GetDataObject().GetData(DataFormats.FileDrop) as string[];
            Require(files!=null && files.Length==2 && files[0].EndsWith("A.txt"),"files");
            Log("Mixed selection, file groups OK");
            ClearHistory();
            for(int i=0;i<205;i++)Capture(Item.TextItem("row-"+i.ToString("000")));
            Pump(120);win.UpdateLayout();
            Require(all.Count==200 && list.Items.Count==200 && all.Last().Text=="row-005","retention");
            int realized=Enumerable.Range(0,list.Items.Count).Count(j=>list.ItemContainerGenerator.ContainerFromIndex(j)!=null);
            Log("200 records, realized UI rows="+realized);
            Require(realized<50,"virtualization");
            sw.Restart();list.SelectAll();CtrlC();
            Log("select + merge 200 entries ms="+sw.ElapsedMilliseconds);
            var lines=Clipboard.GetText().Split(new[]{"\r\n"},StringSplitOptions.None);
            Require(lines.Length==200 && lines.First()=="row-005" && lines.Last()=="row-204","batch ordering");
            list.UnselectAll();
            search.Text="row-203";win.UpdateLayout();Choose(0,0);
            search.Clear();win.UpdateLayout();
            Require(list.SelectedItems.Count==1 && ((Item)list.SelectedItem).Text=="row-203","search restore");
            Delete((Item)list.SelectedItem);
            Require(all.Count==199 && list.Items.Count==199 && list.SelectedItems.Count==0,"delete");
            Log("Retention, large selection, filtered selection, delete OK");
            ClearHistory();
            var shot=new DataObject();shot.SetImage(Item.Decode(File.ReadAllBytes("merged.png"),0));
            Clipboard.SetDataObject(shot,true);
            for(int i=0;i<25 && all.Count==0;i++)Pump(100);
            Require(all.Count==1 && all[0].Png.Length>0 && all[0].Thumb.IsFrozen,"background image capture");
            ClickItem(all[0]);Require(Clipboard.ContainsImage(),"copy image");Pump(120);
            Require(all.Count==1,"no duplicate image");
            Log("Image read, thumbnail, copy OK");
            ClearHistory();
            Log("PASS");app.Shutdown(0);
        }catch(Exception e){Log(e.ToString());app.Shutdown(1);}
    }
}
class Runner {
    [STAThread] public static int Main(){try{return PanelApp.Isolate();}catch(Exception e){File.AppendAllText("lab.log",e.ToString());return 2;}}
}
#endif
