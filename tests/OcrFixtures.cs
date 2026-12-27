using System;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    // All test images are generated on this computer. Only the saved raster
    // is passed to the viewer, without title, EXIF, prompt or text metadata.
    internal static class OcrFixtures {
        private static SolidColorBrush Paint(string color){
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }
        private static void Print(DrawingContext dc,string words,double x,double y,double size,string color,
                                  string family="Microsoft YaHei UI",bool bold=false){
            var face=new Typeface(new FontFamily(family),FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal);
            dc.DrawText(new FormattedText(words,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                face,size,Paint(color),1),new Point(x,y));
        }
        private static void Draw(string path,int w,int h,Action<DrawingContext> action){
            var board=new DrawingVisual();
            using(var dc=board.RenderOpen())action(dc);
            var pixel=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            pixel.Render(board);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(pixel));
            using(var s=File.Create(path))png.Save(s);
        }
        internal static void Ticket(string path,double rotation=-12){
            Draw(path,1100,800,dc=>{
                var backdrop=new LinearGradientBrush(Color.FromRgb(32,61,64),Color.FromRgb(10,29,35),50);
                dc.DrawRectangle(backdrop,null,new Rect(0,0,1100,800));
                dc.PushTransform(new RotateTransform(rotation,550,400));
                for(int i=11;i>0;i--)dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(10,0,8,12)),null,
                    new Rect(125-i,163-i,850+i*2,508+i*2),19,19);
                dc.DrawRoundedRectangle(Paint("#FBF4DE"),null,new Rect(125,146,850,508),18,18);
                dc.PushClip(new RectangleGeometry(new Rect(125,146,850,508),18,18));
                dc.DrawRectangle(Paint("#186158"),null,new Rect(124,145,852,180));
                dc.DrawEllipse(Paint("#F4BF76"),null,new Point(845,216),44,44);
                dc.DrawGeometry(Paint("#508C72"),null,Geometry.Parse("M520,325 L675,230 762,265 840,228 908,256 975,187 975,325 Z"));
                dc.DrawGeometry(Paint("#103F40"),null,Geometry.Parse("M520,325 L690,271 800,301 868,270 975,287 975,325 Z"));
                dc.DrawGeometry(Paint("#F4BF76"),null,Geometry.Parse("M125,323 L975,323 975,328 125,328 Z"));
                dc.Pop();
                Print(dc,"湖畔音乐会",175,184,59,"#FFF4CC","SimSun",true);
                Print(dc,"周末特别场",180,264,23,"#C3EEE2");
                Print(dc,"日期   2026 年 12 月 26 日",178,365,33,"#163F3D");
                Print(dc,"地点   星光花园东门",178,426,33,"#163F3D");
                Print(dc,"座位   12 排 08 号",178,487,33,"#163F3D");
                dc.DrawLine(new Pen(Paint("#D8CAA9"),2),new Point(179,563),new Point(918,563));
                dc.DrawLine(new Pen(Paint("#D8CAA9"),2),new Point(692,369),new Point(692,528));
                Print(dc,"入场时间",744,381,25,"#55776B");
                Print(dc,"19:30",736,425,57,"#25554D","Segoe UI",true);
                Print(dc,"票号  867251",179,584,24,"#456258");
                Print(dc,"请提前十五分钟入场",682,586,23,"#456258");
                dc.Pop();
            });
        }
        internal static void Lines(string path,bool clear){
            Draw(path,880,340,dc=>{
                if(!clear)dc.DrawRectangle(Paint("#121D27"),null,new Rect(0,0,880,340));
                Print(dc,"夜间列车",62,38,52,"#FFFFFF","Microsoft YaHei UI",true);
                Print(dc,"下一站  临海公园",65,122,38,"#F5F6FB");
                Print(dc,"Train D825   Gate 06",66,198,32,"#DFE8EF","Segoe UI");
                Print(dc,"欢迎乘坐本次列车",68,263,20,"#FFFFFF");
            });
        }
        internal static void Small(string path){
            Draw(path,860,480,dc=>{
                dc.DrawRectangle(Paint("#FFFEFD"),null,new Rect(0,0,860,480));
                Print(dc,"取件提醒",68,42,24,"#141D2D","Microsoft YaHei UI",true);
                Print(dc,"您的包裹已到达樱花大道服务站，请及时领取。",70,103,16,"#364051");
                Print(dc,"取件码   753684",68,157,30,"#185F6A");
                Print(dc,"地址   北门右侧自提柜",70,240,15,"#334054");
                Print(dc,"营业时间   08:00 - 21:30",70,284,14,"#4B5969");
                Print(dc,"如需帮助，请在工作时间联系服务台。",70,360,13,"#647281");
            });
        }
        internal static void Blank(string path){
            Draw(path,520,280,dc=>dc.DrawRectangle(Paint("#F0F0F0"),null,new Rect(0,0,520,280)));
        }
    }
}
