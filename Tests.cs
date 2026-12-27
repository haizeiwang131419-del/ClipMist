using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.IO;
using System.Linq;
using System.Threading;
partial class PanelApp {
    Button Trash(DependencyObject parent){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is Button && (string)((Button)child).Tag=="DeleteClip")return (Button)child;
            var found=Trash(child);if(found!=null)return found;
        }
        return null;
    }
    void ClickRow(ListBoxItem row){
        foreach(var ev in new RoutedEvent[]{UIElement.PreviewMouseLeftButtonDownEvent,UIElement.PreviewMouseLeftButtonUpEvent}){
            var click=new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,Environment.TickCount,System.Windows.Input.MouseButton.Left);
            click.RoutedEvent=ev;click.Source=row;
            list.RaiseEvent(click);
        }
    }
    void Require(bool ok,string why){if(!ok)throw new Exception(why);}
    void Shot(string name){
        win.UpdateLayout();var bmp=new RenderTargetBitmap((int)win.ActualWidth*2,(int)win.ActualHeight*2,192,192,PixelFormats.Pbgra32);
        bmp.Render(win);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create(name+".png"))enc.Save(f);
    }
    void Test(){
        string result="test-result.txt";
        try{
            Shot("welcome");
            Capture(Item.TextItem("回归测试 · 复制与粘贴"));
            Capture(Item.TextItem("https://example.org/notes"));
            Capture(Item.TextItem("输入一段测试内容，检查中文能否完整地显示在预览行中。"));
            Capture(Item.TextItem("示例项目 v1.0"));
            Capture(Item.TextItem("把会议要点整理成一份清单"));
            Capture(Item.TextItem("周五 · 读书笔记"));
            Require(list.Items.Count==6,"capture");
            var first=all[0];
            list.SelectedItem=first;
            win.UpdateLayout();
            ClickRow((ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(first));
            Require(win.IsVisible && fakeCopy==first && list.Items.Count==6,"single click, no dismiss or duplicate");
            Shot("panel");
            search.Text="回归";
            Require(list.Items.Count==1,"filtered list");
            search.Clear();
            B("Select").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            B("Sequence").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(queue.Count==6 && queue.Peek().Text.StartsWith("回归"),"oldest first");
            Shot("queue");
            var oldest=queue.Peek();
            Trash(list.ItemContainerGenerator.ContainerFromItem(oldest)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(all.Count==5 && !queue.Contains(oldest),"item deletion removes queued reference");
            StopQueue();ShowHelp(true);Shot("help");ShowHelp(false);
            var stored=ReadStore();
            Require(stored.Count==5 && stored[0].Text==first.Text,"encrypted persistence");
            ConfirmClear();Require(all.Count==5,"confirmation required");Shot("confirm");
            B("Erase").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(all.Count==0 && ReadStore().Count==0 && queue.Count==0,"clear");
            var text=Item.TextItem("复制 OK · 123");
            Require(text.AsData().GetText()==text.Text,"clipboard Unicode data");
            var png=File.ReadAllBytes("panel.png");
            var picture=new Item{Png=png};picture.Describe();
            Capture(picture);
            Require(picture.Thumb!=null && ReadStore().First().AsData().GetImage().PixelWidth>400,"image thumbnail and full size recovery");
            ClearHistory();
            var file=new Item{Files=new[]{Path.GetFullPath("panel.png")}};
            Require(file.AsData().GetFileDropList().Count==1,"file copy");
            Hide();Require(!win.IsVisible,"hide");
            win.Show();Require(win.IsVisible,"reopen");
            File.WriteAllText(result,"PASS: startup, capture, one-click copy and stay open, search, FIFO ordering, delete, encrypted save/load, clear confirmation.");
            app.Shutdown(0);
        }catch(Exception e){File.WriteAllText(result,e.ToString());app.Shutdown(1);}
    }
}
