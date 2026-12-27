using System;
using System.Linq;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using System.Threading;

partial class PanelApp {
    // No keyboard hook. Register just one chord only for a pending batch in a supported desktop app.
    const int PasteId=3;
    int mergeVersion;
    readonly DispatcherTimer batchClock=new DispatcherTimer(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(16)};
    readonly Stopwatch elapsed=new Stopwatch();
    sealed class Batch {
        public Item[] Parts;
        public IntPtr Target;
        public string Room;
        public int Position,Failures;
        public long NotBefore;
        public bool Staged,OtherApps;
    }
    Batch bundle;
    bool pasteBound;
    IntPtr watched;
    string activeProcess;
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder title,int capacity);
    static readonly System.Collections.Generic.HashSet<string> ChatApps=new System.Collections.Generic.HashSet<string>(
        new[]{"Slack","ChatGPT","Codex","Weixin","WeChat","WXWork","ms-teams","Teams","Feishu","Lark","DingTalk","DingTalkLite","Discord","QQ","TIM","Telegram","WhatsApp","Zoom","LINE"},StringComparer.OrdinalIgnoreCase);
    static bool SupportedComposer(string name){return ChatApps.Contains(name);}
    bool IsCodex(){
        return String.Equals(activeProcess,"ChatGPT",StringComparison.OrdinalIgnoreCase) || String.Equals(activeProcess,"Codex",StringComparison.OrdinalIgnoreCase);
    }
    void ToggleOtherApps(){
        if(bundle==null){CopySelected();return;}
        if(bundle.Target!=IntPtr.Zero)return;
        bundle.OtherApps=!bundle.OtherApps;
        watched=IntPtr.Zero;UpdateFooter();CheckBatch();
    }
    IntPtr PasteWindow(){
#if LAB
        if(!labSlack)return IntPtr.Zero;
        activeProcess=labProcess;
        var h=(IntPtr)99;
#else
        var h=GetForegroundWindow();
        if(h==IntPtr.Zero || h==handle){watched=IntPtr.Zero;return IntPtr.Zero;}
        if(h!=watched){
            watched=h;activeProcess=null;
            uint pid;
            if(GetWindowThreadProcessId(h,out pid)!=0){
                try{using(var proc=Process.GetProcessById((int)pid))activeProcess=proc.ProcessName;}
                catch{}
            }
        }
#endif
        if(String.IsNullOrEmpty(activeProcess))return IntPtr.Zero;
        if(SupportedComposer(activeProcess))return h;
        if(bundle==null || !bundle.OtherApps)return IntPtr.Zero;
        switch(activeProcess.ToLowerInvariant()){
            case "clipmist":case "conhost":case "cmd":case "windowsterminal":case "powershell":case "pwsh":case "mintty":case "wsl":
                return IntPtr.Zero;
        }
        return h;
    }
    string Room(IntPtr h){
#if LAB
        return labRoom;
#else
        var title=new StringBuilder(1024);
        if(GetWindowText(h,title,title.Capacity)==0)return "";
        var name=title.ToString();
        // Ignore the changing unread-count suffix of the desktop title.
        int last=name.LastIndexOf(" - Slack",StringComparison.OrdinalIgnoreCase);
        if(last>0){
            name=name.Substring(0,last);
            int sep=name.LastIndexOf(" - ",StringComparison.Ordinal);
            if(sep>0 && name.Substring(sep+3).Any(Char.IsDigit))name=name.Substring(0,sep);
        }
        return name;
#endif
    }
    bool BindPaste(bool active){
        if(active==pasteBound)return true;
#if LAB
        labRegistered=active;
#else
        if(active){
            if(!RegisterHotKey(handle,PasteId,0x4002,0x56))return false;
        }else UnregisterHotKey(handle,PasteId);
#endif
        pasteBound=active;return true;
    }
    void CancelGroup(string reason=null){
        ++mergeVersion;
        batchClock.Stop();BindPaste(false);watched=IntPtr.Zero;
        if(bundle==null)return;
        bundle=null;UpdateFooter();
        if(reason!=null)Notice(reason,"需要时重新选中并复制");
    }
    void MergePictures(Item[] items){
        CancelGroup();StopQueue();
        int ticket=mergeVersion;
        var seq=GetClipboardSequenceNumber();
        tip.Stop();Label("Status","正在准备原图…");Label("Hint","就绪后到目标输入框按 Ctrl+V");
        worker.BeginInvoke(new Action(delegate{
            if(Volatile.Read(ref mergeVersion)!=ticket)return;
            Item standard=null;
            Item[] parts=null;
            try{
                var pictures=items.Where(a=>a.Png.Length>0).ToArray();
                string text=String.Join(Environment.NewLine,items.Where(a=>a.Text.Length>0).Select(a=>a.Text));
                // The composer has one editable body and a separate attachment list.
                var payloads=new System.Collections.Generic.List<Item>();
                if(text.Length>0)payloads.Add(Item.TextItem(text));
                foreach(var pic in pictures)payloads.Add(new Item{Png=pic.Png});
                parts=payloads.ToArray();
                var first=pictures[0].Png;
                var decoded=Item.Decode(first,0);
                parts.First(p=>p.Png.Length!=0).ReadyImage=decoded;
                standard=new Item{Png=first,Rtf=RichCopy.Rtf(items),Text=text,ReadyImage=decoded};
            }catch{}
            app.Dispatcher.BeginInvoke(new Action(delegate{
                if(ticket!=mergeVersion)return;
                if(!OrderedSelection().SequenceEqual(items)){UpdateFooter();return;}
                if(seq!=GetClipboardSequenceNumber()){Notice("剪贴板已更新","请重新复制");return;}
                if(standard==null){Notice("图片暂时无法读取","请分批复制或用顺序粘贴");return;}
                if(!Copy(standard) || ticket!=mergeVersion)return;
                bundle=new Batch{Parts=parts};
                elapsed.Restart();batchClock.Start();UpdateFooter();CheckBatch();
            }));
        }));
    }
    void GroupKey(){
        var b=bundle;
        if(b==null || !pasteBound || b.Target!=IntPtr.Zero)return;
        BindPaste(false);
        var h=PasteWindow();
        if(h==IntPtr.Zero || own!=GetClipboardSequenceNumber()){CancelGroup("粘贴目标已变更");return;}
        // Keep Codex's editable text on the clipboard until the composer has consumed it.
        if(IsCodex() && b.Parts[0].Png.Length==0)
            b.Parts=b.Parts.Skip(1).Concat(b.Parts.Take(1)).ToArray();
        b.Target=h;b.Room=Room(h);
        if(String.IsNullOrEmpty(b.Room)){CancelGroup("无法确认目标窗口");return;}
        elapsed.Restart();UpdateFooter();
    }
    bool TargetStillActive(Batch b){
        return bundle==b && PasteWindow()==b.Target && Room(b.Target)==b.Room && own==GetClipboardSequenceNumber();
    }
    bool KeysHeld(){
#if LAB
        return labKeysDown;
#else
        return new[]{0x11,0x56,0x12,0x10,0x5B,0x5C,0x0D}.Any(k=>GetAsyncKeyState(k)<0);
#endif
    }
    bool DispatchPaste(){
#if LAB
        if(!labSendOk)return false;
        if(LabClipboard.ContainsImage()){
            var bmp=new System.Windows.Media.Imaging.FormatConvertedBitmap(LabClipboard.GetImage(),System.Windows.Media.PixelFormats.Bgr24,null,0);
            var px=new byte[3];bmp.CopyPixels(new System.Windows.Int32Rect(1,1,1,1),px,3,0);
            if(bmp.PixelHeight!=116 || bmp.PixelWidth!=440)throw new Exception("image resized");
            deliveries.Add(px[0]==230?"blue":"orange");
        }else deliveries.Add(LabClipboard.GetText());
        return true;
#else
        var keys=new[]{KeyInput.Key(17,false),KeyInput.Key(86,false),KeyInput.Key(86,true),KeyInput.Key(17,true)};
        return SendInput(4,keys,40)==4;
#endif
    }
    bool advancing;
    void CheckBatch(){
        if(bundle==null || advancing || writing)return;
        advancing=true;
        try{AdvanceBatch(bundle);}finally{advancing=false;}
    }
    void AdvanceBatch(Batch b){
        if(GetClipboardSequenceNumber()!=own){CancelGroup("已改用新复制的内容");return;}
        long now=elapsed.ElapsedMilliseconds;
        if(b.Target==IntPtr.Zero){
            if(now>120000){CancelGroup("本次整组复制已过期");return;}
            if(!BindPaste(PasteWindow()!=IntPtr.Zero)){
                CancelGroup();Notice("Ctrl+V 已被占用","请用「顺序粘贴」");
            }
            return;
        }
        if(!TargetStillActive(b)){CancelGroup("目标已变更，已停止");return;}
#if !LAB
        if(GetAsyncKeyState(1)<0 || GetAsyncKeyState(2)<0 || GetAsyncKeyState(27)<0 || GetAsyncKeyState(13)<0){
            CancelGroup("已停止，请检查草稿");return;
        }
#endif
        if(now<b.NotBefore)return;
        if(KeysHeld()){
            if(now-b.NotBefore>3500)CancelGroup("按键未松开，已停止");
            return;
        }
        var item=b.Parts[b.Position];
        if(!b.Staged){
            if(!Copy(item)){
                if(++b.Failures>=3)CancelGroup("剪贴板被占用，已停止");
                else b.NotBefore=elapsed.ElapsedMilliseconds+170;
                return;
            }
            if(bundle!=b)return;
            b.Staged=true;b.NotBefore=elapsed.ElapsedMilliseconds+42;return;
        }
        if(!TargetStillActive(b)){CancelGroup("目标已变更，已停止");return;}
        if(!DispatchPaste()){CancelGroup("粘贴中断，请检查草稿");return;}
        b.Position++;b.Failures=0;b.Staged=false;
        if(b.Position==b.Parts.Length){
            CancelGroup();Notice("已执行整组粘贴","请检查输入框里的图文");return;
        }
        long pixels=(long)item.ImageWidth*item.ImageHeight;
        bool beforeText=b.Parts[b.Position].Png.Length==0;
        int gap=item.Png.Length==0?310:(pixels>=6000000 || item.Png.Length>=3000000?520:pixels>=2000000?340:220);
        if(beforeText)gap=Math.Max(430,gap);
        b.NotBefore=elapsed.ElapsedMilliseconds+gap;
        UpdateFooter();
    }
}
