using System;
using System.Threading;
using System.Windows.Threading;
using System.Linq;

partial class PanelApp {
    Dispatcher worker,clickWriter;
    int generation,writeTime;
    uint pending,readSequence;
    Item recentWrite;
    bool busy,again;
    void StartReader(){
        worker=NewWorker("ClipMist clipboard reader");
        clickWriter=NewWorker("ClipMist clipboard writer");
    }
    Dispatcher NewWorker(string name){
        Dispatcher dispatcher=null;
        var ready=new ManualResetEventSlim();
        var thread=new Thread(new ThreadStart(delegate{
            dispatcher=Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })){IsBackground=true,Name=name};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();ready.Wait();
        app.Exit+=delegate{dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);};
        return dispatcher;
    }
    void CancelPendingReads(){
        generation++;reader.Stop();again=false;recentWrite=null;
    }
    static bool SameContent(Item a,Item b){
        if(a==null || b==null)return false;
        if(a.Text.Length!=0)return a.Text==b.Text;
        if(a.Files.Length!=0)return a.Files.SequenceEqual(b.Files);
        if(a.Png.Length!=0)return a.Png.SequenceEqual(b.Png);
        return a.Html==b.Html && a.Rtf==b.Rtf;
    }
    void ReadPending(){
        var seq=GetClipboardSequenceNumber();
        if(paused || writing || own==seq || seq==readSequence)return;
        if(busy){if(pending!=seq)again=true;return;}
        busy=true;pending=seq;
        int epoch=generation;
        // A clipboard relay may strip custom formats when re-publishing a text payload.
        var prior=unchecked((uint)(Environment.TickCount-writeTime))<1200?recentWrite:null;
        worker.BeginInvoke(new Action(delegate{
            Item next=null;
            byte[] packed=null;
            bool failed=false;
            try{
                if(seq==GetClipboardSequenceNumber()){
                    next=Item.Read();
                    if(SameContent(next,prior))next=null;
                    if(next!=null)packed=next.Pack();
                }
            }catch{failed=true;}
            app.Dispatcher.BeginInvoke(new Action(delegate{
                busy=false;
                if(!paused && epoch==generation && seq!=own){
                    if(failed){
                        if(seq==GetClipboardSequenceNumber()){
                            if(++failures<6)reader.Start();else Notice("本次复制未保存","请再复制一次");
                        }
                    }else{
                        readSequence=seq;
                        if(next!=null)try{Capture(next,packed);}catch{Notice("暂时无法保存记录","请检查本机存储空间");}
                    }
                }
                if(again){again=false;reader.Stop();ReadPending();}
            }));
        }));
    }
}
