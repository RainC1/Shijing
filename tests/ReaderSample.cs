using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    // Original vector mini-comic. It exercises covers, portrait pairs, one
    // landscape spread and a final single page without any external artwork.
    internal sealed class ReaderSample {
        private DrawingContext d;
        private Random rnd;
        private const string Paper="#FBF4E4",Ink="#112334",Dark="#102331",Gold="#FFDC89",Red="#F06344";
        private static Brush B(string s){return new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));}
        private static Point At(double x,double y){return new Point(x,y);}
        private static Brush Sky(params string[] colors){
            var brush=new LinearGradientBrush{StartPoint=At(0,0),EndPoint=At(0,1)};
            for(int i=0;i<colors.Length;i++)brush.GradientStops.Add(new GradientStop(
                (Color)ColorConverter.ConvertFromString(colors[i]),i/(double)(colors.Length-1)));
            return brush;
        }
        private void Box(Brush fill,double x,double y,double w,double h){d.DrawRectangle(fill,null,new Rect(x,y,w,h));}
        private void Box(string fill,double x,double y,double w,double h){Box(B(fill),x,y,w,h);}
        private void Oval(string fill,double x,double y,double w,double h){d.DrawEllipse(B(fill),null,At(x,y),w,h);}
        private void Stroke(string fill,double size,double x,double y,double endX,double endY){
            d.DrawLine(new Pen(B(fill),size){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},At(x,y),At(endX,endY));
        }
        private void Path(string fill,string shape){d.DrawGeometry(B(fill),null,Geometry.Parse(shape));}
        private void Curve(string fill,double width,string shape){
            d.DrawGeometry(null,new Pen(B(fill),width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},
                Geometry.Parse(shape));
        }
        private void At(double x,double y,double s,double angle,Action draw){
            var m=Matrix.Identity;m.Scale(s,s);m.Rotate(angle);m.Translate(x,y);
            d.PushTransform(new MatrixTransform(m));draw();d.Pop();
        }
        private void Panel(int x,int y,int w,int h,Action draw){
            d.PushClip(new RectangleGeometry(new Rect(x,y,w,h)));
            d.PushTransform(new TranslateTransform(x,y));draw();d.Pop();d.Pop();
        }
        private void Caption(string s,double x,double y,double size,string color=Ink,bool bold=false,bool center=false,string font="Microsoft YaHei UI"){
            var formatted=new FormattedText(s,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,
                new Typeface(new FontFamily(font),FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),
                size,B(color),1.0);
            d.DrawText(formatted,At(center?x-formatted.Width*.5:x,y));
        }
        private void Star(double x,double y,double r,string color){
            At(x,y,r,0,()=>Path(color,"M0 -1 Q0 0 .78 0 Q0 0 0 1 Q0 0 -.78 0 Q0 0 0 -1Z"));
        }
        private void Stars(int w,int h,int count){
            for(int n=0;n<count;n++){
                int x=rnd.Next(w),y=rnd.Next(h);
                double r=.7+rnd.NextDouble()*1.35;
                if(n%18==0)Star(x,y,r*5,"#FFF3C1");
                else Oval(n%4==0?Gold:"#BFDCF2F1",x,y,r,r);
            }
        }
        private void Moon(double x,double y,double r){
            for(int i=7;i>0;i--)Oval("#08FFE5A1",x,y,r*(1+i*.09),r*(1+i*.09));
            d.DrawEllipse(Sky("#FFF7CD","#FFDC8C"),null,At(x,y),r,r);
            Oval("#1CFF9D5F",x-r*.47,y+r*.2,r*.18,r*.17);
            Oval("#1CFF9D5F",x-r*.16,y+r*.53,r*.09,r*.09);
        }
        private void Pines(double x,double y,double size,string ink){
            At(x,y,size,0,()=>{
                Path(ink,"M-3 0L-1 -105L2 -105L3 0Z M0 -116L-14 -79L-6 -83L-22 -55L-10 -59L-27 -32L-14 -35L-31 -12L0 -18L28 -11L13 -34L25 -30L11 -58L21 -54L8 -82L15 -77Z");
            });
        }
        private void Ridge(int w,int h,int y,int amplitude,int step,string color){
            var outline=new StreamGeometry();
            using(var c=outline.Open()){
                c.BeginFigure(At(-10,h+10),true,true);
                for(int x=-10;x<=w+step;x+=step){
                    double dy=amplitude*(.55*Math.Sin(x*.012+amplitude)+.21*Math.Sin(x*.019)+.24*(rnd.NextDouble()-.5));
                    c.LineTo(At(x,y+dy),true,false);
                }
                c.LineTo(At(w+step,h+10),true,false);
            }
            d.DrawGeometry(B(color),null,outline);
        }
        private void Water(int w,int h,int line,double refX,bool dawn){
            Box(dawn?Sky("#F9BC8A","#609A9F","#235368"):Sky("#629DA6","#286377","#12354D"),0,line,w,h-line);
            for(int k=0;k<w*2;k++){
                double x=rnd.Next(w),y=line+rnd.Next(h-line);
                double t=(y-line)/(h-line);
                Stroke(k%3==0?"#444DD7C1":"#5732556C",.8+t*2,x,y,x+rnd.Next(8,49)*(t+.25),y);
            }
            for(int i=0;i<h-line;i++){
                double t=rnd.NextDouble();
                double x=refX+(rnd.NextDouble()-.5)*(78+256*t);
                double y=line+(h-line)*t;
                Stroke(i%3==0?"#9BFFCB7D":"#ACFFF1BF",1+t*3,x,y,x+rnd.Next(6,40),y);
            }
            for(int i=0;i<18;i++)Star(refX+rnd.Next(-100,126),line+rnd.Next(h-line),rnd.Next(4,14),"#FDF3CF");
        }
        private void Lighthouse(double x,double y,double s,bool light){
            At(x,y,s,0,()=>{
                if(light){
                    Path("#45FFE29E","M0 -245L-1300 -485V-160L0 -215Z");
                    for(int n=5;n>0;n--)Oval("#1AFFCD64",0,-229,22*n,22*n);
                }
                Path("#EFE3C2","M-39 0L-20 -204H20L39 0Z");
                Path("#83A6A0","M7 0L4 -204H20L39 0Z");
                Path("#CE5C43","M-30 -94H30L34 -50H-34Z M-23 -169H23L27 -130H-27Z");
                Path("#793A3D","M6 -94H30L34 -50H6Z M5 -169H23L27 -130H5Z");
                Box(Ink,-34,-212,68,10);Box(Ink,-22,-251,44,39);
                Box(light?Gold:"#99B4AE",-16,-246,32,29);
                Stroke(Ink,2,0,-246,0,-219);
                Path("#DB644A","M-32 -251L0 -279L32 -251Z");
                Stroke(Ink,3,0,-277,0,-298);
                for(int k=-32;k<=32;k+=16)Stroke(Ink,2,k,-228,k,-211);
                Stroke(Ink,2,-32,-228,32,-228);
                for(int k=0;k<3;k++)Box(Ink,-11,-192+k*71,8,16);
                Path(Ink,"M-13 0V-22Q0 -38 13 -22V0Z");
                Box("#95A49B",29,-38,68,38);Box("#F9D683",47,-27,12,17);Box("#F9D683",75,-27,12,17);
                Path(Ink,"M20 -38L44 -62H77L108 -38Z");
            });
        }
        private void Shore(int w,int h,int horizon,bool day,double moonX,double moonY,double moonR,bool beacon){
            Box(day?Sky("#456B89","#CE9390","#FFD69B"):Sky("#101F3B","#23516B","#7DB3AA"),0,0,w,horizon+1);
            Stars(w,(int)(horizon*.8),w/5);
            Moon(moonX,moonY,moonR);
            Ridge(w,horizon,horizon-27,58,32,day?"#846E7D":"#386779");
            Ridge(w,horizon,horizon-4,32,19,day?"#594F65":"#24536A");
            Water(w,h,horizon,moonX,day);
            if(beacon){
                double baseY=horizon+5;
                Lighthouse(w*.8,baseY-19,Math.Min(1.3,w*.00085),day);
                for(int i=0;i<23;i++){
                    double at=w*.83+rnd.NextDouble()*w*.23;
                    Pines(at,baseY-4-(at-w*.83)*.23,.2+rnd.NextDouble()*.45,Dark);
                }
                At(w*.8,baseY,w/800.0,0,()=>Path(Dark,"M-160 8Q-103 2 -81 -15L-34 -38L23 -36L62 -27L113 -47L232 -94V11Z"));
            }
        }
        private void Cat(double x,double y,double s,bool front){
            At(x,y,s,0,()=>{
                Curve(Ink,18,"M-12 -13C-82 8 -119 -6 -113 -54Q-108 -83 -90 -66");
                Path(Ink,"M-47 -8Q-49 -34 -34 -71L-28 -108L27 -108Q29 -74 42 -48Q51 -26 45 -6Q16 7 -47 -8Z");
                Path("#0B1A29","M-46 -132L-48 -176Q-47 -182 -42 -179L-16 -157Q0 -161 16 -157L43 -178Q48 -182 48 -174L46 -132Q66 -88 0 -83Q-68 -87 -46 -132Z");
                Path(Red,"M-34 -97Q0 -89 33 -99L37 -82Q0 -72 -37 -82Z");
                Path("#E34F39","M-25 -90Q-64 -82 -83 -98Q-108 -115 -133 -100L-116 -94L-129 -83Q-109 -95 -88 -80Q-58 -60 -24 -81Z");
                if(front){
                    Path("#925256","M-41 -145L-42 -165L-28 -152Z M41 -145L42 -165L28 -152Z");
                    foreach(int sign in new[]{-1,1}){
                        Oval("#FFE290",sign*21,-126,9,11);Oval("#102434",sign*21-2,-126,4.5,8);
                        Oval(Paper,sign*21,-130,2,2);
                        Stroke("#E1C39E",1,sign*32,-114,sign*63,-118);
                        Stroke("#E1C39E",1,sign*33,-111,sign*61,-107);
                        Oval("#162F40",sign*18,-7,16,8);
                    }
                    Path("#EF9377","M-4 -114H4L0 -110Z");
                    Curve("#ABADB0",1.3,"M0 -109Q-2 -104 -7 -107 M0 -109Q2 -104 7 -107");
                }else{
                    Curve("#C67B47",5,"M26 -84L-27 -19");
                    Path("#D5793D","M-36 -52L3 -48V-24L-36 -28Z");
                    Path("#FFA860","M-36 -52L-15 -36L3 -48Z");
                    Oval(Gold,-15,-36,2,2);
                }
            });
        }
        private void Boat(double x,double y,double scale){
            At(x,y,scale,0,()=>{
                Path("#B8C9BB","M-60 -41L0 -100L61 -41Z");
                Cat(14,-30,.53,true);
                Path("#FFF3D1","M-142 -71L-79 0H73L143 -71L0 -24Z");
                Path("#B4CDCA","M-142 -71L0 -24L-79 0Z");
                Path("#E6BE87","M143 -71L73 0L0 -24Z");
                Curve("#AFDCD4",4,"M-177 -1Q-111 -10 -50 0T54 0T182 -2");
            });
        }

        private void Dock(int w,int h,int line){
            Box("#653E3D",0,line,w,h-line);
            for(int i=0;i<6;i++){
                double y=line+3+i*(h-line)/6;
                Box(i%2==0?"#9A6650":"#AE7655",0,y,w,(h-line)/6-3);
                for(int j=0;j<13;j++){
                    double left=rnd.Next(w);
                    Stroke("#50613834",1.5,left,y+rnd.Next(4,14),left+rnd.Next(13,60),y+8);
                }
            }
            for(int i=0;i<w;i+=w/4){
                Box(Dark,i+48,line-95,24,108);
                Box("#BB8456",i+48,line-95,7,108);
                Box("#E3AB70",i+45,line-100,30,7);
                double middle=i+60+w/8;
                Curve(Dark,5,String.Format(CultureInfo.InvariantCulture,
                    "M{0} {1} Q{2} {3} {4} {1}",i+60,line-64,middle,line+4,i+60+w/4));
            }
        }
        private void Envelope(double x,double y,double s,double rotation,bool open){
            At(x,y,s,rotation,()=>{
                Box("#4532202E",-155,-83,324,201);
                Box("#F6DBA5",-162,-101,324,201);
                Path("#FFF1D0","M-162 100L0 -21L162 100Z");
                if(open){
                    Path("#C98255","M-162 -101L0 10L162 -101L0 -219Z");
                    for(int i=5;i>0;i--)Oval("#32FFE182",0,-170,i*24,i*24);
                    Star(0,-170,97,"#FFF7A4");Star(0,-170,48,"#FFFFFF");
                    Star(-89,-206,17,Paper);Star(114,-153,19,Paper);Star(60,-273,13,Paper);
                }else{
                    Box("#FFF1D0",-162,-101,324,201);
                    Box("#427978",82,-80,54,61);
                    Moon(109,-52,15);
                    Caption("灯  塔   收",0,-18,29,Ink,true,true,"SimSun");
                    for(int n=0;n<6;n++)Box("#CD6649",-138+n*17,-77,12,16);
                    Stroke("#C79264",1,-91,22,90,22);
                    Stroke("#D09E76",1,-60,50,60,50);
                }
            });
        }
        private void Station(){
            Shore(728,424,283,false,576,96,47,false);
            for(int n=0;n<43;n++)Pines(rnd.Next(310),322,rnd.NextDouble()*1.4+.5,Ink);
            Ridge(728,424,374,51,40,Ink);
            At(75,65,1,0,()=>{
                Box("#935341",0,100,328,180);
                for(int n=0;n<11;n++)Box("#733C35",0,102+n*16,328,2);
                Box("#FFC56D",29,147,117,96);
                Box("#FDD28D",201,129,88,149);
                foreach(int x in new[]{69,108,243})Box("#723E30",x,140,5,107);
                Box("#723E30",23,187,125,5);
                Box("#693531",193,227,102,51);
                Path(Dark,"M-39 100L-6 17H320L364 100Z");
                Box("#E97449",-39,98,404,10);
                Box("#FCE399",71,65,177,60);Box("#345460",76,70,167,50);
                Caption("月 光 邮 局",160,76,26,Paper,true,true,"SimSun");
                for(int i=0;i<2;i++)Box(Dark,84,277+i*12,240,10);
                Cat(222,286,.42,true);
            });
            for(int j=0;j<7;j++)Stroke("#F9E6AA",3,510+j*32,271,525+j*31,271);
            Box(Ink,0,371,728,54);
            Stroke("#D58854",4,0,369,728,369);
            At(481,366,.8,0,()=>{
                Path("#AE4439","M-34 0V-109Q-32 -155 0 -154Q34 -154 34 -109V0Z");
                Box("#E66042",-31,-117,59,88);Box(Ink,-22,-110,45,9);Box(Paper,-15,-86,30,21);
            });
            Stroke(Ink,6,675,369,675,107);Stroke(Ink,7,675,107,637,107);
            Moon(637,127,16);Path(Ink,"M616 120L633 101H641L659 120Z");
        }
        private void Whale(){
            Shore(1600,1120,739,false,620,306,200,true);
            for(int i=0;i<45;i++){
                double x=rnd.Next(1400),y=655+rnd.Next(-160,215);
                if(i%3==0)Star(x,y,rnd.Next(5,18),Paper);
                else Oval("#B0B5F5E7",x,y,3,3);
            }
            At(20,36,1,0,()=>{
                Path("#142E49","M29 621Q130 578 254 654C472 699 633 416 1012 482Q1141 512 1188 626Q1152 852 808 864Q526 840 250 692Q116 751 47 682Q102 680 173 644Z");
                Path("#27546B","M200 647C496 666 612 402 1012 482Q1109 506 1143 551Q965 470 767 512Q592 571 392 652Z");
                Path("#77ADAC","M574 772C753 731 1004 804 1188 626Q1142 837 833 872Z");
                for(int i=0;i<7;i++)Curve("#456C78",4,"M779 "+(770+i*12)+"Q1036 "+(810+i*9)+" 1166 "+(663+i*10));
                Path("#183952","M795 704Q628 704 513 870Q697 871 795 704Z");
                Oval(Gold,1030,605,12,12);Oval(Ink,1034,606,8,8);
                Curve("#94B7AE",3,"M999 586Q1031 566 1053 588");
                for(int i=0;i<47;i++){
                    double x=676+rnd.Next(297),y=545+rnd.Next(117);
                    if(i%8==0)Star(x,y,11,"#E3EBC8");else Oval("#A1A9C1B4",x,y,3,3);
                }
                Curve("#BFE8DD",5,"M880 493Q850 303 743 367 M881 492Q915 311 1000 376 M865 466Q815 349 757 414");
                for(int i=0;i<39;i++){
                    int x=863+rnd.Next(-182,162),y=rnd.Next(292,480);
                    Oval("#B6D4ECE2",x,y,2,5);
                }
            });
            Ridge(1600,1120,871,46,30,"#80C6BD");
            Ridge(1600,1120,889,46,30,"#255670");
            Ridge(1600,1120,938,71,37,"#17384D");
            for(int i=0;i<87;i++){
                int x=rnd.Next(1600),y=rnd.Next(920,1120);
                if(x>325&&x<1210&&y>985&&y<1074)continue;
                Stroke("#477A92",3,x,y,x+rnd.Next(12,87),y);
            }
            Boat(785,527,1.12);
            Caption("“顺路。” 海里传来一个很低的声音。",800,1002,38,Paper,false,true,"SimSun");
        }
        private void Footer(int page){
            Stroke("#C2AB83",1.2,39,1043,759,1043);
            Caption("月 光 邮 局",39,1055,17,"#886A57",true,false,"SimSun");
            Caption("0"+page,733,1052,18,"#886A57");
        }
        private void Page(int page){
            Box(Paper,0,0,1600,1120);
            switch(page){
                case 1:
                    Shore(800,1120,751,false,537,480,126,true);
                    for(int n=0;n<31;n++)Pines(rnd.Next(156),870,rnd.NextDouble()*3+1.3,Dark);
                    Dock(800,1120,969);
                    Cat(351,1022,1.56,false);
                    Caption("月光邮局",400,136,108,Paper,true,true,"SimSun");
                    Caption("M O O N L I G H T    P O S T",400,289,21,"#FCE4B0",false,true,"Segoe UI");
                    Star(168,303,10,Gold);Star(632,303,10,Gold);
                    break;
                case 2:
                    Panel(36,40,728,424,Station);
                    Caption("末班船开走以后，邮局来了一封信。",400,494,31,Ink,false,true,"SimSun");
                    Panel(36,565,340,449,()=>{
                        Box(Sky("#89624D","#F5B067"),0,0,340,449);
                        Box("#3D4148",31,-3,278,296);Box("#28435A",46,0,248,280);
                        Stars(320,195,37);Box("#3D4148",42,128,251,10);Box("#3D4148",161,0,12,293);
                        Cat(177,431,1.82,true);
                        Box("#7F4837",0,413,340,37);
                    });
                    Panel(394,565,370,449,()=>{
                        Box("#A25F42",0,0,370,449);
                        for(int i=0;i<57;i++){
                            int x=rnd.Next(-99,367),y=rnd.Next(450);
                            Stroke("#40844634",4,x,y,x+112,y-39);
                        }
                        Envelope(182,204,.92,-16,false);
                        Oval(Ink,280,439,36,69);Oval(Ink,97,413,35,66);
                        Stroke(Gold,4,73,82,54,56);Stroke(Gold,4,99,76,93,45);Stroke(Gold,4,51,102,23,89);
                    });
                    Footer(2);break;
                case 3:
                    Panel(36,40,728,569,()=>{
                        Shore(728,569,317,false,329,146,78,true);
                        Dock(728,569,482);Cat(228,524,.89,false);
                    });
                    Caption("小黑翻出一张旧报纸，折了一艘船。",400,639,31,Ink,false,true,"SimSun");
                    Panel(36,710,728,304,()=>{
                        Water(728,304,0,356,false);Boat(354,233,1.42);
                        Star(103,148,11,Paper);Star(643,109,9,Paper);
                    });
                    Footer(3);break;
                case 4:Whale();break;
                case 5:
                    Panel(36,40,728,390,()=>{
                        Shore(728,390,238,false,128,94,49,false);
                        Lighthouse(536,284,.89,false);
                        Ridge(728,391,287,61,39,Dark);Pines(675,257,1.67,Ink);Pines(701,262,2.1,Ink);
                        Boat(122,344,.58);
                    });
                    Caption("信封里，躺着一颗没睡醒的星星。",400,462,31,Ink,false,true,"SimSun");
                    Panel(36,535,728,479,()=>{
                        Box(Sky("#112436","#5F6A71","#B6724A"),0,0,728,479);Stars(728,370,71);
                        Cat(537,467,1.89,true);
                        Envelope(246,338,1.06,-12,true);
                    });
                    Footer(5);break;
                case 6:
                    Panel(36,40,728,682,()=>{
                        Shore(728,682,443,true,167,265,103,false);
                        Lighthouse(528,440,1.35,true);Pines(666,436,2,Ink);Pines(710,413,2.9,Ink);
                        Path(Ink,"M222 469L347 449L411 415L459 404L623 405L748 339V477Z");
                        Boat(191,592,.8);
                    });
                    Caption("灯塔亮了。回家的路，忽然变得很近。",400,752,31,Ink,false,true,"SimSun");
                    Panel(36,824,728,190,()=>{
                        Box(Sky("#CF8580","#FDE0A9"),0,0,728,190);Stars(728,133,56);
                        Moon(462,124,70);
                        Ridge(728,200,145,39,36,"#385268");Ridge(728,200,165,45,22,Ink);
                        Cat(390,179,.64,false);
                    });
                    Footer(6);break;
                default:
                    Shore(800,1120,775,true,400,725,121,false);
                    Path(Dark,"M0 773L163 817L311 940L800 899V1120H0Z");
                    for(int i=0;i<21;i++)Pines(rnd.Next(128),823,rnd.NextDouble()*2+1,Dark);
                    Cat(402,980,1.54,false);
                    Caption("晚 安 。",400,333,64,Paper,true,true,"SimSun");
                    Caption("月 光 邮 局    ·    完",400,454,25,Paper,false,true,"SimSun");
                    break;
            }
        }
        private byte[] Draw(int page){
            rnd=new Random(91+page*121);
            var visual=new DrawingVisual();
            using(d=visual.RenderOpen())Page(page);
            var pixels=new RenderTargetBitmap(page==4?1600:800,1120,96,96,PixelFormats.Pbgra32);
            pixels.Render(visual);
            return ReaderFixtures.Png(pixels);
        }
        internal static void Write(string path){
            var comic=new ReaderSample();
            using(var file=File.Create(path))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create,false,Encoding.UTF8)){
                for(int i=1;i<=7;i++)ReaderFixtures.Add(zip,i.ToString("00")+".png",comic.Draw(i));
            }
        }
    }
}
