using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private sealed class Pane {
            internal readonly int Item;
            internal readonly string File;
            internal readonly Border Cell,Caption,DropCue,Mat;
            internal readonly Canvas Canvas;
            internal readonly TextBlock Label,Message;
            internal readonly Image Image;
            internal readonly Button Remove;
            internal ComparePose Pose=ComparePose.Fit;
            internal CompareFrame Frame;
            internal Picture Preview;
            internal int Angle;
            internal bool Failed,DetailFailed;
            internal BitmapSource Detail;
            internal Int32Rect Region;
            internal double Level;

            internal Pane(int item,string file) {
                Item=item;File=file;
                string name=Path.GetFileName(file);
                Canvas=new Canvas{ClipToBounds=true,Background=Brush("Transparent")};
                Mat=new Border{IsHitTestVisible=false,UseLayoutRounding=false};
                Canvas.Children.Add(Mat);
                Image=new Image{Stretch=Stretch.Fill,IsHitTestVisible=false,UseLayoutRounding=false};
                Canvas.Children.Add(Image);
                Label=new TextBlock{Text=name,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis};
                Caption=new Border{Child=Label,CornerRadius=new CornerRadius(4),Padding=new Thickness(7,3,7,3),
                    HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,
                    Margin=new Thickness(7,0,7,7),IsHitTestVisible=false};
                Message=new TextBlock{Text="正在读取…",Foreground=Brush("#C8D0D8"),IsHitTestVisible=false,
                    TextAlignment=TextAlignment.Center,TextWrapping=TextWrapping.Wrap,FontSize=13,
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                Remove=new Button{Content="×",ToolTip="移出对比，保留原文件",MinWidth=26,Width=26,Height=26,
                    HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Top,
                    Padding=new Thickness(0),Margin=new Thickness(5),FontSize=17,
                    Background=Brush("#D5262D33"),Foreground=Brush("#F1F4F9"),Visibility=Visibility.Collapsed};
                AutomationProperties.SetName(Remove,"移出对比 "+name);
                var content=new Grid{ClipToBounds=true};
                content.Children.Add(Canvas);
                content.Children.Add(Message);
                content.Children.Add(Caption);
                content.Children.Add(Remove);
                DropCue=new Border{Background=Brush("#BF14332C"),BorderBrush=Brush("#8DE3C5"),
                    BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(4),
                    IsHitTestVisible=false,Visibility=Visibility.Collapsed,
                    Child=new TextBlock{Text="松开替换这张图片",VerticalAlignment=VerticalAlignment.Center,
                        HorizontalAlignment=HorizontalAlignment.Center,Foreground=Brush("#C6FFEB"),FontSize=15}};
                content.Children.Add(DropCue);
                Cell=new Border{Padding=new Thickness(0),Margin=new Thickness(2.5),
                    BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(5),Child=content,
                    ClipToBounds=true};
                AutomationProperties.SetName(Cell,name);
            }

            internal void Highlight(bool active,Brush background,bool light) {
                Cell.BorderBrush=active?Brush("#8DE3C5"):Brush("Transparent");
                Cell.Background=background;
                Label.Foreground=active?Brush("#ADFFE3"):Brush("#F1F4F8");
                Caption.Background=active?Brush("#E719453D"):Brush("#CA101418");
                Message.Foreground=Brush(light?"#444F5C":"#C8D0D8");
            }
            internal Point Centre { get {return new Point(Canvas.ActualWidth/2,Canvas.ActualHeight/2);} }
            internal bool Ready {get{return Preview!=null&&Canvas.ActualWidth>=1&&Canvas.ActualHeight>=1;}}
            internal bool NeedsDetail(double dpi,out Int32Rect region,out double level){
                level=0;region=new Int32Rect();
                if(!Ready||DetailFailed||Frame.Zoom<=0)return false;
                double actual=Math.Min(1,Frame.Zoom*dpi);
                if(Preview.Bitmap.PixelWidth>=Preview.Width*actual-.5 &&
                   Preview.Bitmap.PixelHeight>=Preview.Height*actual-.5)return false;
                Int32Rect view=Frame.VisibleRegion(Preview.Width,Preview.Height,0);
                if(Detail!=null&&Level>=actual-.001&&CompareFrame.Contains(Region,view))return false;
                // Overscan so that small drags and one wheel step can reuse this buffer.
                region=Frame.VisibleRegion(Preview.Width,Preview.Height,96/dpi);
                level=Math.Min(1,actual*1.3);
                return region.Width>0&&region.Height>0;
            }
            internal void Render(double dpi,bool moving){
                if(!Ready)return;
                int w=Preview.Width,h=Preview.Height;
                Frame=CompareFrame.Measure(w,h,Angle,Canvas.RenderSize,dpi,Pose);
                Matrix m=Frame.Transform;
                PositionMat(Mat,m,w,h);
                BitmapSource pixels=Preview.Bitmap;
                if(Detail!=null && CompareFrame.Contains(Region,Frame.VisibleRegion(w,h,0))) {
                    pixels=Detail;
                    w=Region.Width;h=Region.Height;
                    m.TranslatePrepend(Region.X,Region.Y);
                }
                Image.Width=w;Image.Height=h;
                Image.Source=pixels;
                Image.RenderTransform=new MatrixTransform(m);
                RenderOptions.SetBitmapScalingMode(Image,moving?BitmapScalingMode.LowQuality:BitmapScalingMode.HighQuality);
                Canvas.Cursor=Canvas.IsMouseCaptured?Cursors.ScrollAll:
                    (Frame.W>Frame.Area.Width||Frame.H>Frame.Area.Height?Cursors.Hand:Cursors.Arrow);
            }
        }

        private Pane CreatePane(int item) {
            var pane=new Pane(item,paths[item]);
            pane.Mat.Background=Mats[options.Alpha];
            HookLensSurface(pane.Canvas,pane);
            pane.Cell.MouseEnter+=delegate {if(!PathOpen&&panning==null)pane.Remove.Visibility=Visibility.Visible;};
            pane.Cell.MouseLeave+=delegate {pane.Remove.Visibility=Visibility.Collapsed;};
            pane.Remove.Click+=delegate {RemovePane(pane);};
            var area=pane.Canvas;
            area.SizeChanged+=delegate {
                if(!Comparing||!panes.Contains(pane))return;
                pane.Label.FontSize=area.ActualWidth<270?11:12;
                pane.Caption.MaxWidth=Math.Max(1,area.ActualWidth-14);
                pane.Render(Dpi,panning!=null);
                if(activePane==pane)ShowComparisonZoom();
                QueueDetails();
            };
            area.MouseDown+=(s,e)=>{
                if(!Comparing||PathOpen)return;
                if(e.ChangedButton==MouseButton.XButton1||e.ChangedButton==MouseButton.XButton2){
                    ActivatePane(pane);
                    Move(e.ChangedButton==MouseButton.XButton1?-1:1);e.Handled=true;return;
                }
                if(e.ChangedButton!=MouseButton.Left)return;
                ActivatePane(pane);
                e.Handled=true;
                if(!pane.Ready)return;
                if(e.ClickCount==2){
                    EndComparePan();
                    if(options.Full)ToggleFull();else ToggleCompareSize(e.GetPosition(area));
                    return;
                }
                if(pane.Frame.W>area.ActualWidth||pane.Frame.H>area.ActualHeight){
                    if(area.CaptureMouse()){
                        panning=pane;
                        pane.Remove.Visibility=Visibility.Collapsed;
                        panAt=e.GetPosition(area);
                        area.Cursor=Cursors.ScrollAll;
                    }
                }
            };
            area.MouseMove+=(s,e)=>{
                if(panning!=pane)return;
                if(e.LeftButton!=MouseButtonState.Pressed){EndComparePan();return;}
                Point next=e.GetPosition(area);
                PanComparison(next-panAt);
                panAt=next;
                e.Handled=true;
            };
            area.MouseLeftButtonUp+=delegate {if(panning==pane)EndComparePan();};
            area.LostMouseCapture+=delegate {if(panning==pane)EndComparePan();};
            pane.Cell.MouseWheel+=(s,e)=>{
                e.Handled=true;
                if(PathOpen||!Comparing||e.Delta==0)return;
                ActivatePane(pane);
                if(options.Browse&&(Keyboard.Modifiers&ModifierKeys.Control)==0)WheelPage(e.Delta);
                else {pageWheel.Clear();ZoomComparison(WheelFactor(e.Delta),e.GetPosition(area),false);}
            };
            return pane;
        }
    }
}
