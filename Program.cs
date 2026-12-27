using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

partial class PanelApp {
    Window win;
    Application app;
    ListBox list;
    TextBox search;
    Item fakeCopy;
    Queue<Item> queue=new Queue<Item>();
    bool testing,paused,closing;
    string home;
    Forms.NotifyIcon tray;
    EventWaitHandle wake;
    DispatcherTimer tip;
    [STAThread] static int Main(string[] args){
        bool tests=args.Contains("--test");
        string root=tests?Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipMist");
        Directory.CreateDirectory(root);
        try{
            var logic=new PanelApp{home=root,testing=tests};
            if(!tests){
                bool created;
                logic.wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ClipMist.Show.v1",out created);
                if(!created){if(!args.Contains("--background"))logic.wake.Set();return 0;}
            }
            return logic.Run(args.Contains("--background"));
        }catch(Exception e){
            File.WriteAllText(tests?"test-result.txt":Path.Combine(root,"startup-error.txt"),e.ToString());return 1;
        }
    }
    string Resource(string name){
        using(var r=new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name)))return r.ReadToEnd().TrimStart('\uFEFF');
    }
    T Get<T>(string name) where T:class{return (T)win.FindName(name);}
    Button B(string name){return Get<Button>(name);}
    void Label(string name,string s){Get<TextBlock>(name).Text=s;}
    void Visible(string name,bool value){Get<UIElement>(name).Visibility=value?Visibility.Visible:Visibility.Collapsed;}
    void Bind(string name,Action action){B(name).Click+=delegate{action();};}
    bool Showing(string name){return Get<UIElement>(name).Visibility==Visibility.Visible;}
    int Run(bool background){
        app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        folder=Path.Combine(home,"History");Directory.CreateDirectory(folder);
        win=(Window)XamlReader.Parse(Resource("Window.xaml").Replace("<!--THEME-->",Resource("Theme.xaml")));
        list=Get<ListBox>("Clips");search=Get<TextBox>("Search");
        tip=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2.4)};
        tip.Tick+=delegate{UpdateFooter();};
        var work=SystemParameters.WorkArea;
        win.Height=Math.Min(win.Height,work.Height);
        win.Left=testing?-10000:work.Right-win.Width-12;
        win.Top=work.Top+(work.Height-win.Height)/2;
        if(!testing)LoadPlace();
        PinStyle();
        Get<Grid>("Grip").MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(e.LeftButton==MouseButtonState.Pressed){win.DragMove();SavePlace();}
        };
        Bind("Pin",delegate{win.Topmost=!win.Topmost;PinStyle();SavePlace();});
        Bind("Hide",Hide);Bind("Reset",delegate{search.Clear();search.Focus();});
        Bind("Help",delegate{ShowHelp(!Showing("Guide"));});
        Bind("Done",delegate{ShowHelp(false);});
        Bind("Learn",delegate{if(search.Text.Length>0)search.Clear();else ShowHelp(true);});
        Bind("Clear",ConfirmClear);Bind("Cancel",CancelClear);Bind("Erase",ClearHistory);
        Bind("Select",delegate{if(list.SelectedItems.Count==list.Items.Count)list.UnselectAll();else list.SelectAll();});
        Bind("Merge",ToggleOtherApps);
        Bind("Sequence",delegate{if(bundle!=null)CancelGroup();else if(queue.Count>0)StopQueue();else StartQueue();});
        search.TextChanged+=delegate{Refresh();};
        list.SelectionChanged+=delegate{mergeVersion++;UpdateFooter();};
        list.AddHandler(Button.ClickEvent,new RoutedEventHandler(delegate(object obj,RoutedEventArgs e){
            var btn=e.OriginalSource as Button;
            if(btn!=null && (string)btn.Tag=="DeleteClip"){e.Handled=true;Delete((Item)btn.DataContext);}
        }));
        Item down=null;
        list.PreviewMouseLeftButtonDown+=delegate(object o,MouseButtonEventArgs e){down=Keyboard.Modifiers==ModifierKeys.None?Under(e):null;};
        list.PreviewMouseLeftButtonUp+=delegate(object o,MouseButtonEventArgs e){
            if(down!=null && Under(e)==down && Keyboard.Modifiers==ModifierKeys.None && list.SelectedItems.Count==1 && list.SelectedItem==down)ClickItem(down);
            down=null;
        };
        win.PreviewKeyDown+=delegate(object o,KeyEventArgs e){
            if(e.Key==Key.Escape){
                e.Handled=true;
                if(Showing("Dialog"))CancelClear();else if(Showing("Guide"))ShowHelp(false);else Hide();
            }else if(!Showing("Dialog") && !Showing("Guide")){
                if(e.Key==Key.C && Keyboard.Modifiers==ModifierKeys.Control && list.SelectedItems.Count>0
                    && !(search.IsKeyboardFocusWithin && search.SelectionLength>0)){
                    e.Handled=true;if(!e.IsRepeat)CopySelected();return;
                }
                if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control){search.Focus();search.SelectAll();e.Handled=true;}
                if(e.Key==Key.Enter && (list.IsKeyboardFocusWithin || search.IsKeyboardFocusWithin)){
                    e.Handled=true;
                    if(list.SelectedItems.Count>1)StartQueue();
                    else if(list.Items.Count>0){if(list.SelectedItem==null)list.SelectedIndex=0;ClickItem((Item)list.SelectedItem);}
                }
            }
        };
        win.Closing+=delegate(object o,System.ComponentModel.CancelEventArgs e){if(!closing && !testing){e.Cancel=true;Hide();}};
        all=ReadStore();Refresh();
#if LAB
        win.ShowActivated=false;win.Show();app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(Lab));
#else
        if(testing){win.Show();app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(Test));}
        else{
            SetUp();
            ThreadPool.RegisterWaitForSingleObject(wake,delegate(object state,bool timedOut){app.Dispatcher.BeginInvoke(new Action(Open));},null,-1,false);
            if(!background)Open();
        }
#endif
        return app.Run();
    }
    Item Under(MouseButtonEventArgs e){
        var obj=e.OriginalSource as DependencyObject;
        while(obj is Visual && obj!=list){
            if(obj is Button)return null;
            if(obj is ListBoxItem)return ((ListBoxItem)obj).DataContext as Item;
            obj=VisualTreeHelper.GetParent(obj);
        }
        return null;
    }
    void LoadPlace(){
        try{
            using(var r=new BinaryReader(File.OpenRead(Path.Combine(home,"placement.bin")))){
                var x=r.ReadDouble();var y=r.ReadDouble();win.Topmost=r.ReadBoolean();
                var scale=System.Drawing.Graphics.FromHwnd(IntPtr.Zero);
                var pt=new System.Drawing.Point((int)((x+100)*scale.DpiX/96),(int)((y+36)*scale.DpiY/96));scale.Dispose();
                if(Forms.Screen.AllScreens.Any(s=>s.WorkingArea.Contains(pt))){win.Left=x;win.Top=y;}
            }
        }catch{}
    }
    void SavePlace(){
        if(testing)return;
        try{using(var w=new BinaryWriter(File.Create(Path.Combine(home,"placement.bin")))){w.Write(win.Left);w.Write(win.Top);w.Write(win.Topmost);}}catch{}
    }
    void PinStyle(){
        B("Pin").Foreground=win.Topmost?Brushes.DodgerBlue:Brushes.SlateGray;
        B("Pin").Content="\uE718";
        B("Pin").Background=win.Topmost?new SolidColorBrush(Color.FromRgb(224,238,255)):Brushes.Transparent;
        B("Pin").ToolTip=win.Topmost?"已置顶，点击取消":"将轻贴置顶";
    }
    void Open(){win.Show();win.Activate();if(!Showing("Guide")&&!Showing("Dialog")){search.Focus();search.SelectAll();}}
    void Hide(){CancelClear();ShowHelp(false);win.Hide();}
    void ShowHelp(bool yes){Visible("Guide",yes);Visible("Main",!yes);if(yes)B("Done").Focus();}
    void ConfirmClear(){Visible("Dialog",true);Get<Grid>("Main").IsEnabled=false;B("Cancel").Focus();}
    void CancelClear(){Visible("Dialog",false);Get<Grid>("Main").IsEnabled=true;}
    void Refresh(){
        string query=search.Text.Trim();
        var selected=list.SelectedItems.Cast<Item>().ToArray();
        var rows=all.Where(i=>query.Length==0 || i.Preview.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 || i.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToList();
        list.ItemsSource=new System.Collections.ObjectModel.ObservableCollection<Item>(rows);
        foreach(var i in selected)if(rows.Contains(i))list.SelectedItems.Add(i);
        if(rows.Count>0 && selected.Length==0)list.ScrollIntoView(rows[0]);
        UpdateListHeader();
    }
    void UpdateListHeader(){
        string query=search.Text.Trim();
        bool empty=list.Items.Count==0;
        Visible("Reset",search.Text.Length>0);Visible("Placeholder",search.Text.Length==0);
        Visible("Empty",empty);Visible("Clips",!empty);
        Label("EmptyTitle",query.Length>0?"没找到这条记录":"试着复制两段文字");
        Label("EmptyText",query.Length>0?"换个关键词，或返回查看全部记录。":"像平时一样按 Ctrl + C，或截一张图。\n记录会出现在这里，最新的排在最上面。");
        B("Learn").Content=query.Length>0?"显示全部":"看看怎么用";
        B("Select").IsEnabled=!empty;B("Clear").IsEnabled=all.Count>0;
        UpdateFooter();
    }
    void Notice(string status,string hint){tip.Stop();Visible("Merge",false);Label("Status",status);Label("Hint",hint);tip.Start();}
    void UpdateFooter(){
        tip.Stop();
        int n=list.SelectedItems.Count;
        int k=list.Items.Count;
        Label("Count",(search.Text.Trim().Length>0?"搜索结果":"最近复制")+"  "+k+(n>1?"    已选 "+n:""));
        B("Select").Content=n==k && k>0?"取消":"全选";
        Visible("Merge",n>1);
        bool pictures=n>1 && list.SelectedItems.Cast<Item>().Any(i=>i.Png.Length>0);
        B("Merge").Content=pictures?"整组复制":"合并复制";
        B("Merge").ToolTip=pictures?"微信、Slack、Codex 等可分开粘贴原图和文字 · Ctrl + C":"按复制顺序合并 · Ctrl + C";
        B("Sequence").IsEnabled=bundle!=null || queue.Count>0 || k>0;
        if(bundle!=null){
            bool running=bundle.Target!=IntPtr.Zero;
            Visible("Merge",!running);
            B("Merge").Content=bundle.OtherApps?"仅聊天":"其他应用";
            B("Merge").ToolTip=bundle.OtherApps?"恢复仅在支持的聊天应用中整组粘贴":"仅本次允许在浏览器等其他应用中整组粘贴";
            int pics=bundle.Parts.Count(i=>i.Png.Length>0);
            B("Sequence").Content=running?"停止":"取消";
            B("Sequence").ToolTip="取消本次整组粘贴";
            Label("Status",running?"正在粘贴 "+(bundle.Position+1)+" / "+bundle.Parts.Length:"已就绪 · "+pics+" 张原图"+(pics<bundle.Parts.Length?" + 文字":""));
            Label("Hint",running?"请保持当前输入框焦点":bundle.OtherApps?"其他应用 · 按 Ctrl+V":"聊天应用 · 按 Ctrl+V");
            return;
        }
        B("Sequence").Content=queue.Count>0?"结束队列":"顺序粘贴";
        Label("Status",queue.Count>0?"下一条 · "+queue.Peek().Preview:paused?"已暂停记录":pictures?"分开粘贴 · "+n+" 条":n>1?"已选 "+n+" 条 · 从早到晚":"单击复制，面板常驻");
        Label("Hint",queue.Count>0?"切到输入框，Ctrl + Alt + \u0060 逐条贴":paused?"右键托盘图标可恢复记录":pictures?"Ctrl+C 整组复制":n>1?"Ctrl+C 合并，Ctrl+V 粘贴":"Ctrl 多选，Shift 连选");
        if(queue.Count>0)Visible("Merge",false);
        if(queue.Count>0)Label("Count","待粘贴 "+queue.Count+" 条 · 从早到晚");
        B("Sequence").ToolTip=queue.Count>0?"停止顺序粘贴":n>0?"按复制时间从早到晚粘贴选中项":"未选择时使用当前列表的全部记录";
    }
    void ClickItem(Item a){
        CancelGroup();
        if(clickBusy){afterClick=delegate{if(all.Contains(a))ClickItem(a);};return;}
        if(!testing && a.Text.Length>0 && a.Png.Length==0 && a.Files.Length==0){
            CopyTextClick(a);return;
        }
        if(Copy(a))Notice("已复制  ✓","到目标位置按 Ctrl + V");
    }
    void Delete(Item a){
        CancelGroup();
        try{File.Delete(ItemFile(a));}catch{Notice("暂时无法删除","请稍后重试");return;}
        all.Remove(a);queue=new Queue<Item>(queue.Where(i=>i!=a));
        if(queue.Count==0 && bound)StopQueue();
        var live=list.ItemsSource as System.Collections.ObjectModel.ObservableCollection<Item>;
        if(live!=null){live.Remove(a);UpdateListHeader();}else Refresh();
    }
    void ClearHistory(){
        afterClick=null;CancelGroup();CancelPendingReads();StopQueue();CancelClear();
        foreach(string f in Directory.GetFiles(folder,"*.clip"))try{File.Delete(f);}catch{}
        all=ReadStore();search.Clear();Refresh();
        if(Directory.GetFiles(folder,"*.clip").Length>0)Notice("部分记录未能删除","请稍后重试");
    }
}
