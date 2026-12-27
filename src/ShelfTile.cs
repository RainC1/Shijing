using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private sealed class ShelfTile {
            internal readonly Grid Root,Art;
            internal readonly SavedPlace Entry;
            internal readonly PhotoGroup Group;
            internal readonly int Index;
            internal readonly TextBlock Name;
            internal readonly Button Open;
            internal ShelfPreview Preview{get;private set;}
            internal bool Requested,Ready;
            private readonly TextBlock detail,quantity;
            private readonly Border outline,tag,track,meter;
            private readonly double width;
            private readonly bool mosaic;
            private readonly Button more;
            private bool selected,firstOnly;
            private static Button ActionButton(string id,string label,Action click){
                var button=new Button{Padding=new Thickness(0),Margin=new Thickness(0),MinWidth=0,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=label};
                Identify(button,id,label);
                button.Click+=delegate{click();};
                return button;
            }
            private static TextBlock Label(string text,string color,double size){
                return new TextBlock{Text=text,Foreground=Brush(color),FontSize=size,
                    TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
            }
            internal ShelfTile(Viewer viewer,SavedPlace entry,int index,double w,double h,PhotoGroup group=null){
                Entry=entry;Index=index;width=w;Group=group;
                bool book=entry!=null&&entry.IsBook;
                string title=group!=null?group.DisplayName:book&&entry.SingleFile?Path.GetFileNameWithoutExtension(entry.Title):entry.Title;
                if(String.IsNullOrEmpty(title))title=entry.Title;
                string parent=entry==null?null:Path.GetDirectoryName(entry.Location);
                if(entry!=null&&viewer.duplicateTitles.Contains(entry.Title)&&!String.IsNullOrEmpty(parent))title+="  ·  "+DirectoryLabel(parent);
                string hint=group!=null?group.Label+" · "+title+" · "+group.Files.Count+" 张":entry.Location;
                mosaic=!book&&viewer.options.Mosaic;
                double imageHeight=h-64,round=book?6:mosaic?8:11;
                Root=new Grid{Width=w,Height=h,Background=Brush("Transparent")};
                var main=new StackPanel{Width=w};
                Open=group==null?ActionButton("OpenShelf"+index,(book?"阅读 ":"打开相册 ")+title,()=>viewer.VisitPlace(entry)):
                    ActionButton("OpenGroup"+index,"打开"+group.Label+" "+title,()=>viewer.OpenGroup(group));
                Open.Height=h-30;Open.VerticalAlignment=VerticalAlignment.Top;
                Open.Template=(ControlTemplate)viewer.win.FindResource("CoverTemplate");
                Open.ToolTip=hint;
                var cover=new Grid{Height=imageHeight,Width=w,Clip=new RectangleGeometry(new Rect(0,0,w,imageHeight),round,round),
                    Background=Brush(book?"#262F32":"#232B2E")};
                Art=new Grid();
                Art.Children.Add(Glyph(group!=null?GroupGlyph(group.Kind):book?BookShape:FolderGlyph,"#73878A",35));cover.Children.Add(Art);
                quantity=Label(book?entry.SingleFile?Path.GetExtension(entry.Location).TrimStart('.').ToUpperInvariant():"目录":"…","#F4F7F8",11);
                tag=new Border{CornerRadius=new CornerRadius(5),Padding=new Thickness(7,2,7,2),Margin=new Thickness(8,8,8,book?10:8),
                    Background=Brush("#D211191F"),Child=quantity,VerticalAlignment=VerticalAlignment.Bottom,
                    HorizontalAlignment=HorizontalAlignment.Right,Visibility=book&&entry.SingleFile?Visibility.Visible:Visibility.Collapsed};
                cover.Children.Add(tag);
                if(book){
                    var shadow=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,0)};
                    shadow.GradientStops.Add(new GradientStop(Color.FromArgb(135,4,12,14),0));
                    shadow.GradientStops.Add(new GradientStop(Color.FromArgb(23,215,240,244),.32));
                    shadow.GradientStops.Add(new GradientStop(Color.FromArgb(66,5,17,18),.53));
                    shadow.GradientStops.Add(new GradientStop(Color.FromArgb(0,0,0,0),1));
                    shadow.Freeze();
                    cover.Children.Add(new Border{Width=15,Background=shadow,HorizontalAlignment=HorizontalAlignment.Left});
                    cover.Children.Add(new Border{Width=3,Margin=new Thickness(0,2,1,2),Background=Brush("#55E4E0D8"),
                        HorizontalAlignment=HorizontalAlignment.Right});
                    track=new Border{Height=4,Background=Brush("#BD202D30"),VerticalAlignment=VerticalAlignment.Bottom,
                        Visibility=Visibility.Collapsed};
                    meter=new Border{Background=Brush("#8DE3C5"),Width=0,HorizontalAlignment=HorizontalAlignment.Left};
                    track.Child=meter;cover.Children.Add(track);
                }
                outline=new Border{CornerRadius=new CornerRadius(round),BorderThickness=new Thickness(1),BorderBrush=Brush("#23FFFFFF")};
                cover.Children.Add(outline);
                main.Children.Add(cover);
                var titleRow=new DockPanel{Margin=new Thickness(1,5,33,0),Height=29};
                if(entry!=null&&entry.Pinned){
                    var pin=Glyph(PinShape,"#8DE3C5",13);
                    pin.Fill=Brush("#568D7D");pin.IsHitTestVisible=false;
                    if(w>=154){
                        pin.Margin=new Thickness(0,0,7,0);titleRow.Children.Add(pin);
                    }else{
                        cover.Children.Add(new Border{Child=pin,Margin=new Thickness(7),Background=Brush("#C9142126"),
                            Padding=new Thickness(4),CornerRadius=new CornerRadius(5),VerticalAlignment=VerticalAlignment.Top,
                            HorizontalAlignment=HorizontalAlignment.Left,IsHitTestVisible=false});
                    }
                }
                Name=Label(title,"#F1F4F6",book?(w<131?13:14):mosaic?14:16);
                Name.SetResourceReference(TextBlock.FontFamilyProperty,"HeadingFace");
                Name.FontWeight=book||mosaic?FontWeights.Medium:FontWeights.SemiBold;
                titleRow.Children.Add(Name);
                main.Children.Add(titleRow);Open.Content=main;Root.Children.Add(Open);

                more=ActionButton((group==null?"ShelfOptions":"GroupOptions")+index,"管理 "+title,()=>OpenMenu(viewer));
                more.HorizontalContentAlignment=HorizontalAlignment.Center;
                more.Width=31;more.Height=27;more.HorizontalAlignment=HorizontalAlignment.Right;
                more.VerticalAlignment=VerticalAlignment.Top;more.Margin=new Thickness(0,imageHeight+6,0,0);
                more.ToolTip=(group!=null?"管理"+group.Label:book?"管理书籍":"管理相册")+"  Shift + F10";
                var dots=new StackPanel{Orientation=Orientation.Horizontal};
                for(int dot=0;dot<3;dot++)dots.Children.Add(new System.Windows.Shapes.Ellipse{
                    Width=3,Height=3,Fill=Brush("#BCC8CE"),Margin=new Thickness(1.5,0,1.5,0)});
                more.Content=dots;Root.Children.Add(more);

                Root.MouseEnter+=delegate{Highlight(selected);};
                Root.MouseLeave+=delegate{Highlight(selected);};
                Root.MouseRightButtonUp+=(s,e)=>{
                    ShowMenu(viewer,e.GetPosition(viewer.Get<Grid>("Root")));e.Handled=true;
                };
                var bar=new DockPanel{VerticalAlignment=VerticalAlignment.Bottom,Height=30};
                if(group!=null){
                    var add=ActionButton("AddGroupFiles"+index,"添加图片到 "+title,()=>viewer.PickGroupFiles(group));
                    add.Height=27;add.HorizontalAlignment=HorizontalAlignment.Left;
                    detail=Label("＋ 添加图片","#99DDC7",13);add.Content=detail;bar.Children.Add(add);
                    quantity.Text=group.Files.Count.ToString("N0")+" 张";tag.Visibility=Visibility.Visible;
                }else{
                    var resume=ActionButton("ResumeShelf"+index,book?"继续阅读 "+title:"继续查看 "+title,()=>viewer.VisitPlace(entry,true));
                    resume.Height=26;resume.HorizontalAlignment=HorizontalAlignment.Left;resume.MaxWidth=w;resume.ToolTip=hint;
                    detail=Label(entry.Number>0?"上次第 "+entry.Number+(book?" 页":" 张"):"正在读取…","#ACBBC1",book&&w<131?12:13);
                    detail.Margin=new Thickness(1,0,1,0);resume.Content=detail;
                    bar.Children.Add(resume);
                }
                Root.Children.Add(bar);
            }
            internal void OpenMenu(Viewer viewer){
                Point where=more.TranslatePoint(new Point(more.ActualWidth-1,more.ActualHeight),viewer.Get<Grid>("Root"));
                // Align the menu beneath its own ellipsis instead of the next
                // album. A right-click still opens it at the pointer.
                where.X-=Group==null?260:266;
                ShowMenu(viewer,where);
            }
            private void ShowMenu(Viewer viewer,Point where){
                if(viewer.pendingRemoval!=null||!viewer.shelfOpen)return;
                if(Group!=null)viewer.GroupMenu(Group,where);
                else if(Entry.IsBook)viewer.BookContext(Entry,where);
                else viewer.AlbumContext(Entry,where);
            }
            internal void Highlight(bool active){
                selected=active;
                outline.BorderBrush=Brush(active?"#8DE3C5":Root.IsMouseOver?"#84CBB9":"#17FFFFFF");
                outline.BorderThickness=new Thickness(active?2:1);
                if(firstOnly)detail.Opacity=active||Root.IsMouseOver?1:0;
            }
            private Border Photo(BitmapSource image){
                var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill,AlignmentX=AlignmentX.Center,
                    AlignmentY=Entry!=null&&Entry.IsBook?AlignmentY.Top:AlignmentY.Center};
                brush.Freeze();return new Border{Background=brush};
            }
            internal void Fill(ShelfPreview preview){
                Ready=true;Preview=preview;
                var images=preview.Images;
                if(images.Count>0){
                    Art.Children.Clear();
                    Art.ColumnDefinitions.Clear();Art.RowDefinitions.Clear();
                    if(!mosaic||images.Count==1)Art.Children.Add(Photo(images[0]));
                    else{
                        Art.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(images.Count==3?1.74:1,GridUnitType.Star)});
                        Art.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
                        Art.Children.Add(Photo(images[0]));
                        var more=new Grid{Margin=new Thickness(2,0,0,0)};
                        if(images.Count==3){
                            more.RowDefinitions.Add(new RowDefinition());more.RowDefinitions.Add(new RowDefinition());
                            var lower=Photo(images[2]);lower.Margin=new Thickness(0,2,0,0);Grid.SetRow(lower,1);more.Children.Add(lower);
                        }
                        more.Children.Add(Photo(images[1]));Grid.SetColumn(more,1);Art.Children.Add(more);
                    }
                }
                if(Group!=null)return;
                if(preview.Problem!=null){
                    detail.Text=preview.Problem;detail.Foreground=Brush("#E6B59E");
                    return;
                }
                if(Entry.IsBook){
                    detail.Text=preview.Page>0?"第 "+preview.Page+" / "+preview.Total+" 页":"未读  ·  "+preview.Total+" 页";
                    if(preview.Page>0){
                        track.Visibility=Visibility.Visible;
                        meter.Width=Math.Round(width*preview.Page/Math.Max(1.0,preview.Total));
                    }
                    detail.ToolTip=detail.Text;
                    if(width<135||preview.Total>999){
                        detail.Text=preview.Page>0?preview.Page+"/"+preview.Total:"未读";
                        if(detail.Text.Length>6&&width<125)
                            detail.Text=Math.Floor(100.0*preview.Page/Math.Max(1,preview.Total))+"%";
                    }
                }else{
                    string count=preview.Total.ToString("N0")+" 张";
                    string scope=Entry.SyncWords.HasValue?Entry.Recursive?"自动更新 · 含子目录":"自动更新":Entry.Recursive?"含子目录":"";
                    tag.Visibility=mosaic||scope.Length>0?Visibility.Visible:Visibility.Collapsed;
                    quantity.Text=mosaic?(scope.Length==0?"":scope+" · ")+count:scope;
                    detail.Text="";
                    if(!mosaic)detail.Inlines.Add(new Run(count+(preview.Page>0?"  ·  ":"")){Foreground=Brush("#ABB8BF")});
                    if(preview.Page>0)detail.Inlines.Add(new Run("继续第 "+preview.Page.ToString("N0")+" 张  →"));
                    firstOnly=mosaic&&preview.Page==0;
                    if(firstOnly)detail.Text="从第一张查看  →";
                    detail.Opacity=!firstOnly||selected||Root.IsMouseOver?1:0;
                    detail.Foreground=Brush("#ACBBC1");
                }
                if(preview.Page>0)detail.Foreground=Brush("#94DBC5");
            }
        }
    }
}
