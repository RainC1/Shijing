using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly Dictionary<int,DockPanel> groupHeadings=new Dictionary<int,DockPanel>();
        private static string ShortSize(long bytes){
            return BytesText(bytes).Split(new[]{"  ("},StringSplitOptions.None)[0];
        }
        private static void HighlightWords(TextBlock text,string line,string query){
            var terms=query.Split((char[])null,StringSplitOptions.RemoveEmptyEntries).OrderByDescending(t=>t.Length).ToList();
            text.Inlines.Clear();text.FontSize=12;
            int at=0;
            while(at<line.Length){
                int next=line.Length,length=0;
                foreach(var term in terms){
                    int found=line.IndexOf(term,at,StringComparison.OrdinalIgnoreCase);
                    if(found>=0&&found<next){next=found;length=term.Length;}
                }
                if(next>at)text.Inlines.Add(new System.Windows.Documents.Run(line.Substring(at,next-at)));
                if(length==0)break;
                text.Inlines.Add(new System.Windows.Documents.Run(line.Substring(next,length)){
                    Foreground=Brush("#9FF4D4"),FontWeight=FontWeights.Bold});
                at=next+length;
            }
        }
        private void AddResultBadge(Grid grid,string file){
            FoundPhoto photo;
            if(!results.Displayed.TryGetValue(file,out photo))return;
            bool reference=results.Reference!=null;
            string label=results.IsContent&&photo.Excerpt!=null?photo.Excerpt:results.IsContent?"第 "+photo.Rank+" 名":reference?"相似度 "+photo.Score+"%":
                (photo.Width>0?photo.Width+" × "+photo.Height+"   ·   ":"")+ShortSize(photo.Bytes);
            var text=new TextBlock{Text=label,FontSize=11,FontWeight=FontWeights.SemiBold,
                Foreground=Brush(reference&&photo.Score>=MinMatch?"#A4F5D9":"#F3F5F7"),
                TextTrimming=TextTrimming.CharacterEllipsis};
            if(results.IsContent&&photo.Excerpt!=null)HighlightWords(text,photo.Excerpt,results.Query);
            grid.Children.Add(new Border{
                CornerRadius=new CornerRadius(4),Background=Brush("#D91A2024"),
                Margin=new Thickness(7),Padding=new Thickness(7,4,7,4),
                VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left,
                IsHitTestVisible=false,Child=text
            });
        }
        private DockPanel MakeGroupHeading(int group){
            var set=results.Groups[group];
            bool versions=results.Alternative;
            var row=new DockPanel();
            var button=new Button{Content="对比本组",Padding=new Thickness(11,0,11,0),Margin=new Thickness(10,0,0,0),
                FontSize=12,Height=28,Background=Brush("#253D37"),Foreground=Brush("#9DE7CA"),
                ToolTip=set.Count>MaxPanes?"同屏对比最多 9 张，可继续换入其他图片":"并排对比这一组的图片"};
            button.Click+=delegate{CompareGroup(group);};
            Identify(button,"CompareGroup","对比第 "+(group+1)+" 组");
            DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
            var label=new TextBlock{Text="第 "+(group+1)+" 组",Foreground=Brush("#E4EBEF"),
                FontSize=14,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(label);
            var info=new TextBlock{Margin=new Thickness(14,0,0,0),VerticalAlignment=VerticalAlignment.Center,
                Foreground=Brush("#A9B4BE"),FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,
                Text=versions?set.Count+" 个版本   ·   按分辨率排列":
                    set.Count+" 份相同文件   ·   额外副本合计 "+ShortSize(set[0].Bytes*(set.Count-1))};
            row.Children.Add(info);
            return row;
        }
        private void FillHeadings(double top,double bottom){
            if(results==null||!results.IsDuplicates||results.Data==null)return;
            var headings=galleryLayout.Headings;
            if(headings.Count!=results.Starts.Count)return;
            int start=galleryLayout.FirstHeading(top),end=start;
            while(end<headings.Count&&headings[end].Top<=bottom){
                DockPanel heading;
                if(!groupHeadings.TryGetValue(end,out heading)){
                    heading=MakeGroupHeading(end);
                    groupHeadings.Add(end,heading);
                    CardsCanvas.Children.Add(heading);
                }
                Rect box=headings[end++];
                heading.Width=box.Width;heading.Height=box.Height;
                Canvas.SetLeft(heading,box.Left);Canvas.SetTop(heading,box.Top);
            }
            foreach(int i in groupHeadings.Keys.Where(n=>n<start||n>=end).ToList()){
                CardsCanvas.Children.Remove(groupHeadings[i]);
                groupHeadings.Remove(i);
            }
        }
    }
}
