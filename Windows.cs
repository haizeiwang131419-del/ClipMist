#if LAB
using Clipboard=LabClipboard;
#endif
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

partial class PanelApp {
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h,int id,uint mods,uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr h);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr h);
#if LAB
    static uint GetClipboardSequenceNumber(){return LabClipboard.sequence;}
#else
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
#endif
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint SendInput(uint n,KeyInput[] keys,int size);
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct KeyInput{
        [FieldOffset(0)]public uint type;
        [FieldOffset(8)]public ushort vk;
        [FieldOffset(12)]public uint flags;
        public static KeyInput Key(ushort key,bool release){return new KeyInput{type=1,vk=key,flags=release?2U:0U};}
    }
    IntPtr handle;
    uint own;
    int failures;
    bool bound,writing;
    DispatcherTimer reader=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(35)};
    void SetUp(){
        handle=new WindowInteropHelper(win).EnsureHandle();
        HwndSource.FromHwnd(handle).AddHook(Messages);
#if LAB
        LabClipboard.notify=delegate{bool handled=false;Messages(handle,0x031D,IntPtr.Zero,IntPtr.Zero,ref handled);};
#else
        var key=RegisterHotKey(handle,1,0x4002,0xC0);
        bool fallback=!key && RegisterHotKey(handle,1,0x4003,0x4B);
        if(!key)Label("Hotkey",fallback?"Ctrl + Alt + K":"托盘打开");
        var listen=AddClipboardFormatListener(handle);
#endif
        batchClock.Tick+=delegate{CheckBatch();};
        StartReader();
        reader.Tick+=delegate{
            reader.Stop();
            ReadPending();
        };
#if !LAB
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("打开轻贴",null,delegate{Open();});
        menu.Items.Add("使用指南",null,delegate{Open();CancelClear();ShowHelp(true);});
        var pause=menu.Items.Add("暂停记录");
        pause.Click+=delegate{
            paused=!paused;pause.Text=paused?"恢复记录":"暂停记录";
            if(paused){CancelGroup();CancelPendingReads();}
            tray.Text=paused?"轻贴 · 已暂停":"轻贴 · 剪贴板";UpdateFooter();
        };
        menu.Items.Add("退出轻贴",null,delegate{closing=true;app.Shutdown();});
        tray=new Forms.NotifyIcon{Icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location),Text="轻贴 · 剪贴板",ContextMenuStrip=menu,Visible=true};
        tray.MouseClick+=delegate(object o,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Open();};
        app.Exit+=delegate{
            CancelGroup();tray.Visible=false;tray.Dispose();RemoveClipboardFormatListener(handle);
            UnregisterHotKey(handle,1);UnregisterHotKey(handle,2);
        };
        File.WriteAllText(Path.Combine(home,"status.txt"),String.Format("PID={0} CtrlBacktick={1} Fallback={2} Listener={3}",System.Diagnostics.Process.GetCurrentProcess().Id,key,fallback,listen));
        if(!listen)Notice("无法监听剪贴板","请退出后重新打开轻贴");
#endif
    }
    IntPtr Messages(IntPtr hwnd,int msg,IntPtr id,IntPtr data,ref bool handled){
        if(msg==0x031D && !paused && !writing && GetClipboardSequenceNumber()!=own){
            failures=0;reader.Stop();reader.Start();
        }else if(msg==0x0312){
            handled=true;
            if(id.ToInt32()==1){if(win.IsVisible)Hide();else Open();}
            if(id.ToInt32()==2)Paste();
            if(id.ToInt32()==PasteId)GroupKey();
        }
        return IntPtr.Zero;
    }
    bool clickBusy;
    Action afterClick;
    void CopyTextClick(Item item){
        // Let WPF paint the new selection while OLE is waiting for the clipboard.
        // When clicks overlap, retain the last intent rather than replaying every click.
        var start=GetClipboardSequenceNumber();
        if(recentWrite==item && start==own){Notice("已复制  ✓","到目标位置按 Ctrl + V");return;}
        int ticket=mergeVersion;
        clickBusy=true;writing=true;
        clickWriter.BeginInvoke(new Action(delegate{
            bool ok=false;
            uint published=start;
            try{
                if(start==GetClipboardSequenceNumber()){
                    published=Publish(item,start);ok=true;
                }
            }catch{}
            app.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                clickBusy=false;writing=false;
                var next=afterClick;afterClick=null;
                if(ok){own=published;recentWrite=item;writeTime=Environment.TickCount;}
                if(GetClipboardSequenceNumber()!=published){
                    if(!paused){reader.Stop();reader.Start();}
                    return;
                }
                if(next!=null){next();return;}
                if(mergeVersion==ticket && bundle==null && queue.Count==0){
                    if(ok)Notice("已复制  ✓","到目标位置按 Ctrl + V");
                    else Notice("暂时无法复制","请再点击一次");
                }
            }));
        }));
    }
    bool Copy(Item a){
        if(testing){fakeCopy=a;return true;}
        if(writing)return false;
        if(a==recentWrite && own==GetClipboardSequenceNumber())return true;
        writing=true;
        try{
            own=Publish(a,GetClipboardSequenceNumber());
            recentWrite=a;writeTime=Environment.TickCount;
            return true;
        }
        catch{Notice("剪贴板暂时被占用","请再试一次");return false;}
        finally{writing=false;}
    }
    void StartQueue(){
        CancelGroup();
        var batch=list.SelectedItems.Count>0?OrderedSelection():list.Items.Cast<Item>().Reverse().ToArray();
        if(batch.Length==0)return;
        if(!testing && !bound){
            bound=RegisterHotKey(handle,2,0x4003,0xC0);
            if(!bound){Notice("顺序粘贴快捷键已被占用","关闭冲突程序后重试");return;}
        }
        queue=new Queue<Item>(batch);UpdateFooter();
    }
    void StopQueue(){
        queue.Clear();if(bound){UnregisterHotKey(handle,2);bound=false;}
        UpdateFooter();
    }
    bool pasting;
    void Paste(){
        if(pasting || queue.Count==0)return;
        if(clickBusy){afterClick=Paste;return;}
        IntPtr target=GetForegroundWindow();
        if(target==IntPtr.Zero || target==handle){Notice("先点一下目标输入框","再按 Ctrl + Alt + \u0060 粘贴");return;}
        pasting=true;
        int waits=0;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(18)};
        var batch=queue;
        timer.Tick+=delegate{
            if(++waits<180 && new[]{0x11,0x12,0xC0,0x10,0x5B,0x5C}.Any(k=>GetAsyncKeyState(k)<0))return;
            timer.Stop();pasting=false;
            if(batch!=queue || queue.Count==0 || waits>=180 || GetForegroundWindow()!=target)return;
            if(!Copy(queue.Peek()))return;
            if(GetForegroundWindow()!=target || GetClipboardSequenceNumber()!=own || batch!=queue)return;
            if(!DispatchPaste()){Notice("未能发送粘贴指令","请手动按 Ctrl + V");return;}
            queue.Dequeue();
            if(queue.Count==0){StopQueue();list.UnselectAll();Notice("本轮顺序粘贴已结束","可重新选择记录");}
            else UpdateFooter();
        };
        timer.Start();
    }
}
