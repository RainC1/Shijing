using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal static class SmartFixtures {
        internal static void Screenshot(string path,string title,string detail,bool longImage=false,int accent=0){
            var visual=new DrawingVisual();
            int height=longImage?7250:580;
            uint[] colors={0x1E8670,0x4477BC,0xA5713F,0x725EAC};
            uint c=colors[accent%colors.Length];
            var color=new SolidColorBrush(Color.FromRgb((byte)(c>>16),(byte)(c>>8),(byte)c));
            using(var dc=visual.RenderOpen()){
                dc.DrawRectangle(Brushes.White,null,new Rect(0,0,920,height));
                dc.DrawRectangle(color,null,new Rect(0,0,920,12));
                double y=height-460;
                dc.DrawEllipse(color,null,new Point(107,y),43,43);
                dc.PushTransform(new TranslateTransform(0,y-120));
                dc.DrawGeometry(null,new Pen(Brushes.White,7){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,
                    LineJoin=PenLineJoin.Round},Geometry.Parse("M85 120L101 136L128 104"));
                dc.Pop();
                var face=new Typeface("Microsoft YaHei UI");
                dc.DrawText(new FormattedText("拾景 · 测试样图",CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight,face,19,Brushes.SlateGray,1),new Point(702,y+217));
                if(longImage){
                    dc.DrawText(new FormattedText("第一处分段订单  883768",CultureInfo.GetCultureInfo("zh-CN"),
                        FlowDirection.LeftToRight,face,30,Brushes.Black,1),new Point(76,3132));
                    dc.DrawText(new FormattedText("第二处分段订单  552987",CultureInfo.GetCultureInfo("zh-CN"),
                        FlowDirection.LeftToRight,face,30,Brushes.Black,1),new Point(76,6266));
                }
                dc.DrawText(new FormattedText(title,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,face,44,
                    Brushes.Black,1),new Point(184,y-34));
                dc.DrawRectangle(Brushes.Gainsboro,null,new Rect(64,y+88,790,2));
                dc.DrawText(new FormattedText(detail,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,face,33,
                    Brushes.DarkSlateGray,1),new Point(68,y+133));
                dc.DrawText(new FormattedText("2026 年 12 月 24 日",CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                    face,25,Brushes.DimGray,1),new Point(68,y+215));
                dc.DrawRoundedRectangle(color,null,new Rect(62,y+310,788,78),11,11);
                dc.DrawText(new FormattedText("查看详情",CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,face,30,
                    Brushes.White,1),new Point(400,y+330));
            }
            var bmp=new RenderTargetBitmap(920,height,96,96,PixelFormats.Pbgra32);
            bmp.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(path))encoder.Save(stream);
        }
    }
}
