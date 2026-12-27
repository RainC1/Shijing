using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using IconPath=System.Windows.Shapes.Path;

namespace Shijing {
    internal sealed partial class Viewer {
        private sealed class GalleryCard {
            internal readonly string File;
            internal readonly Border Root;
            internal readonly Image Image;
            internal readonly Button Pick,Heart;
            internal readonly TextBlock Badge,Status;
            internal readonly IconPath Icon;
            internal bool Failed,Chosen,Favorited;
            private readonly Viewer owner;
            internal GalleryCard(Viewer viewer,string file){
                owner=viewer;
                File=file;
                string name=Path.GetFileName(file);
                var grid=new Grid{ClipToBounds=true};
                grid.RowDefinitions.Add(new RowDefinition());
                grid.RowDefinitions.Add(new RowDefinition{Height=new GridLength(GalleryLayout.Caption)});
                Root=new Border{BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(6),Child=grid,
                    Cursor=Cursors.Hand,Background=Brush("#1E2226"),BorderBrush=Brush("#272B2E"),ClipToBounds=true};
                AutomationProperties.SetName(Root,name);
                Status=new TextBlock{Text="⋯",Foreground=Brush("#829099"),FontSize=14,
                    VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
                Image=new Image{Stretch=Stretch.Uniform,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
                RenderOptions.SetBitmapScalingMode(Image,BitmapScalingMode.HighQuality);
                grid.Children.Add(Status);grid.Children.Add(Image);
                if(viewer.results!=null)viewer.AddResultBadge(grid,file);
                var caption=new DockPanel{Margin=new Thickness(9,0,9,0)};
                Grid.SetRow(caption,1);
                grid.Children.Add(caption);
                Badge=new TextBlock{FontSize=11,VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("#FFD684")};
                DockPanel.SetDock(Badge,Dock.Right);
                caption.Children.Add(Badge);
                string tags=viewer.collections.TagLine(file);
                if((viewer.multipleAlbums||viewer.activeGroup!=null||viewer.activeAlbum!=null&&viewer.activeAlbum.Recursive)&&viewer.results==null&&!viewer.allFavorites){
                    var album=new TextBlock{Text=DirectoryLabel(Path.GetDirectoryName(file)),MaxWidth=95,
                        Margin=new Thickness(7,0,3,0),FontSize=11,VerticalAlignment=VerticalAlignment.Center,
                        TextTrimming=TextTrimming.CharacterEllipsis,Foreground=Brush("#9BB7B2")};
                    DockPanel.SetDock(album,Dock.Right);caption.Children.Add(album);
                }
                var label=new TextBlock{Text=name,ToolTip=file,VerticalAlignment=VerticalAlignment.Center,FontSize=12,
                    Foreground=Brush("#D2D9DF"),TextTrimming=TextTrimming.CharacterEllipsis};
                caption.Children.Add(label);
                var cover=new Button{Padding=new Thickness(0),Margin=new Thickness(0),Height=Double.NaN,
                    MinWidth=0,Opacity=0,ToolTip=file,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch};
                Grid.SetRowSpan(cover,2);
                FoundPhoto found;
                if(viewer.results!=null&&viewer.results.Displayed.TryGetValue(file,out found)&&found.Excerpt!=null)
                    cover.ToolTip=found.Excerpt+"\n"+file;
                if(!String.IsNullOrEmpty(tags))cover.ToolTip=tags+"\n"+cover.ToolTip;
                // Search reserves this corner for ranked results and OCR excerpts.
                if(viewer.results==null&&!String.IsNullOrEmpty(tags)){
                    var tagged=new TextBlock{Text=tags,MaxWidth=130,FontSize=11,Foreground=Brush("#B9F3DB"),
                        TextTrimming=TextTrimming.CharacterEllipsis};
                    grid.Children.Add(new Border{VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left,
                        Margin=new Thickness(8,7,8,7),Background=Brush("#D4192F29"),CornerRadius=new CornerRadius(5),
                        Padding=new Thickness(7,3,7,3),Child=tagged});
                }
                Identify(cover,"GalleryImage","查看 "+name);
                cover.Click+=delegate{viewer.ClickPhoto(file,false,Keyboard.Modifiers);};
                grid.Children.Add(cover);
                Pick=new Button{Width=29,MinWidth=29,Height=28,Margin=new Thickness(7),Padding=new Thickness(0),
                    FontSize=13,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,
                    ToolTip="选择图片",Visibility=Visibility.Collapsed};
                Identify(Pick,"SelectPhoto","选择 "+name);
                Pick.Click+=delegate{viewer.ClickPhoto(file,true,Keyboard.Modifiers);};
                grid.Children.Add(Pick);
                Icon=Glyph(HeartShape,"#FFFFFF",16);
                Heart=new Button{Width=29,Height=28,MinWidth=29,Padding=new Thickness(0),Content=Icon,
                    Margin=new Thickness(7),Background=Brush("#CC181B1E"),
                    VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Right};
                Heart.Click+=delegate{viewer.FocusGalleryFile(file,false);viewer.ChangeMark(file,MarkField.Favorite,0);};
                grid.Children.Add(Heart);
                Root.MouseEnter+=delegate{Hover(true);};
                Root.MouseLeave+=delegate{Hover(false);};
            }
            private void Hover(bool hover){
                Pick.Visibility=hover||Chosen||owner.pickMode?Visibility.Visible:Visibility.Collapsed;
                Heart.Visibility=hover||Favorited?Visibility.Visible:Visibility.Collapsed;
            }
            internal void Update(PhotoMark mark,int sequence,bool cursor){
                Chosen=sequence>0;Favorited=mark.Favorite;
                Root.BorderBrush=Brush(Chosen?"#8DE3C5":cursor?"#627A7A":"#272B2E");
                Badge.Text=MarkText(mark,false);
                Badge.Foreground=Brush(mark.Flag<0?"#F1A590":mark.Flag>0?"#93E1C4":"#FFD684");
                Pick.Width=sequence>9999?58:sequence>99?44:29;
                Pick.Content=Chosen?(sequence>999999?"✓":sequence.ToString()):"○";
                Pick.Foreground=Brush(Chosen?"#153931":"#FFFFFF");
                Pick.Background=Brush(Chosen?"#8DE3C5":"#CC181B1E");
                Pick.ToolTip=Chosen?"移出选择":"选择图片，按住 Shift 可连续选择";
                Icon.Stroke=Brush(mark.Favorite?"#FF96A3":"#FFFFFF");
                Icon.Fill=mark.Favorite?Icon.Stroke:Brush("Transparent");
                Heart.ToolTip=mark.Favorite?"取消收藏":"加入收藏";
                Identify(Heart,"GalleryHeart",Heart.ToolTip.ToString()+" "+Path.GetFileName(File));
                Hover(Root.IsMouseOver);
            }
            internal void SetPicture(Picture pic){
                if(pic==null){
                    Failed=true;Status.Text="无法预览";return;
                }
                Status.Visibility=Visibility.Collapsed;
                Image.Source=pic.Bitmap;
            }
        }
    }
}
