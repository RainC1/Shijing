using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private async Task CheckAppearance(string lake){
            int columns=shelfColumns;
            double width=shelfCardWidth;
            var order=shelfItems.Select(p=>p.Id).ToArray();
            Check(!options.Mosaic&&shelfTiles.Values.All(t=>t.Art.Children.Count==1),"large photos fill the album covers");
            CheckShelfBounds("LargeCover","large-cover picker inside window");
            CheckShelfBounds("MosaicCover","mosaic picker inside window");
            CheckShelfBounds("FavoriteFolders","album tabs still fit");
            var first=shelfTiles[0].Preview.Images[0];
            KeyDown(Key.Home);
            KeyDown(Key.Right);
            Click("MosaicCover");await AwaitShelf(false,6);
            Check(Preferences.Load().Mosaic&&shelfColumns>columns&&shelfCardWidth<width,"denser layout persists independently of window width");
            Check(shelfItems.Select(p=>p.Id).SequenceEqual(order)&&shelfCursor==1,"switch keeps cursor, album order and pins");
            Check(shelfTiles.Values.All(t=>t.Preview.Images.Count==Math.Min(3,t.Preview.Total)),"two- and three-picture collages");
            Check(shelfTiles[0].Entry.Location==lake&&shelfTiles[0].Entry.Pinned,"selected layout leaves pinned item first");
            Snapshot("shelf-mosaic");
            var preview=shelfTiles[0].Preview;
            KeyDown(Key.V);await AwaitShelf(false,6);
            Check(!Preferences.Load().Mosaic&&shelfColumns==columns&&shelfTiles[0].Art.Children.Count==1&&
                Object.ReferenceEquals(preview,shelfTiles[0].Preview),"V switches back without re-reading the folder");
            Check(first.PixelWidth==shelfTiles[0].Preview.Images[0].PixelWidth,"switching covers keeps preview size");
            ShelfSearchBox.Text="湖光";await AwaitShelf(false,1);
            Click("MosaicCover");await AwaitShelf(false,1);
            Check(ShelfSearchBox.Text=="湖光"&&shelfItems.Single().Location==lake,"cover switch preserves the search");
            Click("ClearShelfSearch");FocusViewer();await AwaitShelf(false,6);
            for(int i=0;i<9;i++)Click(i%2==0?"LargeCover":"MosaicCover");
            await AwaitShelf(false,6);
            Check(!options.Mosaic&&shelfTiles.Values.All(t=>t.Art.Children.Count==1),"rapid cover changes publish only the last request");
            KeyDown(Key.Home);KeyDown(Key.Apps);
            Check(quickOpen&&quickButtons.Any(b=>AutomationProperties.GetAutomationId(b)=="AlbumAnalysis"),
                "keyboard reaches the album management menu");
            KeyDown(Key.Escape);Check(!quickOpen&&shelfOpen,"escape closes the menu and leaves the album page");
            ShelfAction("ShelfOptions",lake);await Task.Delay(100);Snapshot("shelf-menu");CloseQuick();

            Click("Settings");Click("AppearanceTab");win.UpdateLayout();
            Check(Get<StackPanel>("AppearanceOptions").IsVisible&&Get<RadioButton>("FaceSans").IsChecked==true,
                "appearance opens with the default clean sans");
            Check(Get<RadioButton>("UseLargeCover").IsChecked==true,"settings mirror the album toolbar");
            Snapshot("appearance");
            TypeSpecimen();
            foreach(InterfaceFace face in Enum.GetValues(typeof(InterfaceFace))){
                Get<RadioButton>("Face"+face).IsChecked=true;win.UpdateLayout();
                Check(options.Face==face&&Preferences.Load().Face==face&&win.FontFamily==BodyFace(face),
                    "body face applied and saved "+face);
                Check(shelfTiles[0].Name.FontFamily==TitleFace(face)&&Get<TextBlock>("ShelfTitle").FontFamily==TitleFace(face),
                    "existing album and page titles restyle immediately "+face);
                Check(ShelfSearchBox.FontFamily==win.FontFamily&&Get<Button>("ShelfAdd").FontFamily==win.FontFamily,
                    "input and commands follow selected body font "+face);
                if(face==InterfaceFace.Round){
                    GlyphTypeface glyph;
                    var family=new FontFamily(new Uri("pack://application:,,,/"),"./fonts/#LXGW 975 Yuan SC");
                    var typeface=new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
                    Check(typeface.TryGetGlyphTypeface(out glyph)&&glyph.FontUri.Scheme=="pack"&&
                        glyph.FamilyNames.Values.Contains("LXGW 975 Yuan SC")&&glyph.CharacterToGlyphMap.ContainsKey('景'),
                        "embedded 975 Yuan resolves locally with Chinese glyphs");
                }
                if(face==InterfaceFace.Serif)Check(win.FontFamily==BodyFace(InterfaceFace.Sans)&&headingFace!=win.FontFamily,
                    "serif is restricted to headings");
                Click("Done");await Task.Delay(60);Snapshot("face-"+face);
                Click("Settings");Click("AppearanceTab");
            }
            Get<RadioButton>("FaceRound").IsChecked=true;
            Get<RadioButton>("UseMosaicCover").IsChecked=true;await AwaitShelf(false,6);
            Check(options.Mosaic&&shelfTiles[0].Art.Children.Count==2&&Preferences.Load().Face==InterfaceFace.Round,
                "settings reflow visible albums without losing the selected font");
            Click("FeelTab");Click("Defaults");
            Check(options.Mosaic&&options.Face==InterfaceFace.Round,"viewing defaults preserve appearance");
            Click("AppearanceTab");Get<RadioButton>("FaceSans").IsChecked=true;
            Get<RadioButton>("UseLargeCover").IsChecked=true;
            PressOn(ShelfCanvas);Check(!prefs.IsVisible,"clicking away closes appearance");
            win.Width=690;win.Height=440;await Task.Delay(180);
            CheckShelfBounds("MosaicCover","compact picker on minimum window");
            CheckShelfBounds("FavoriteFolders","last category fits on minimum window");
            AssertInside("FavoriteFolders","AlbumTabs");
            var tabs=Get<StackPanel>("AlbumTabs");
            var sort=Get<Button>("ShelfSort");
            var end=Get<Button>("FavoriteFolders").TranslatePoint(new Point(Get<Button>("FavoriteFolders").ActualWidth,0),tabs);
            Check(end.X<=sort.TranslatePoint(new Point(),tabs).X,"no overlap between tabs and cover controls");
            Snapshot("shelf-large-small");
            Click("MosaicCover");await AwaitShelf(false,6);
            Check(shelfColumns>=3&&shelfTiles[0].Root.ActualHeight+10<=ShelfScroll.ViewportHeight,"compact covers fit minimum window");
            Snapshot("shelf-mosaic-small");
            Click("Settings");Click("AppearanceTab");win.UpdateLayout();
            AssertInside("AppearanceTab","Prefs");AssertInside("SystemTab","Prefs");
            Check(Get<ScrollViewer>("SettingsScroll").ScrollableHeight>0,"appearance scrolls on small displays");
            Click("Done");Click("LargeCover");shelfCursor=-1;
            win.Width=1200;win.Height=790;await AwaitShelf(false,6);
        }
        private async Task CheckCoverScrolling(){
            ShelfScroll.ScrollToVerticalOffset(shelfPitch*12+7);await Task.Delay(160);
            int first=(int)(ShelfScroll.VerticalOffset/shelfPitch)*shelfColumns;
            Check(first>10&&shelfTiles.ContainsKey(first),"middle cover row materialized");
            Click("MosaicCover");await AwaitShelf(false,148);
            Check(shelfTiles.ContainsKey(first)&&shelfTiles.Count<36&&!shelfTiles.ContainsKey(0),
                "middle row survives relayout without loading the whole library");
            shelfCursor=first+1;Click("LargeCover");await AwaitShelf(false,148);
            Check(shelfTiles.ContainsKey(shelfCursor)&&shelfCursor==first+1,"keyboard focus retained across grid sizes");
        }
        // Generate the side-by-side type reference with the same WPF faces,
        // weights, fallback and shaping as the window, including the pack URI.
        private void TypeSpecimen(){
            const int w=1600,h=680;
            var board=new Canvas{Background=Brush("#151719"),Width=w,Height=h};
            var labels=new[]{"清晰黑体","柔和圆体","书卷标题","原版"};
            var names=new[]{cleanFaceName,"霞鹜 975 圆体",headingFaceName+" · 仅标题","微软雅黑 UI"};
            foreach(InterfaceFace face in Enum.GetValues(typeof(InterfaceFace))){
                int i=(int)face;
                double y=20+160*i;
                var line=new Canvas();
                var block=new Border{Background=Brush(i==0?"#20322F":"#1C2023"),CornerRadius=new CornerRadius(20),
                    Width=w-40,Height=148,Child=line};
                Canvas.SetTop(block,y);Canvas.SetLeft(block,20);board.Children.Add(block);
                var demo=new Canvas();TextStyle(demo,face);line.Children.Add(demo);
                WriteSpecimenText(line,18,13,15,labels[i],cleanFace,FontWeights.Medium,i==0?"#99EACE":"#D2DEE0");
                WriteSpecimenText(line,18,39,12,names[i],cleanFace,FontWeights.Normal,"#A8B9BF");
                WriteSpecimenText(demo,185,18,24,"湖光山色",TitleFace(face),FontWeights.SemiBold,"#F1F4F6");
                WriteSpecimenText(demo,325,23,16,"我的相册",BodyFace(face),FontWeights.Normal,"#E1E6E8");
                WriteSpecimenText(demo,448,24,15,"旅行 2026 · 128 张",BodyFace(face),FontWeights.Normal,"#D5DCDE");
                WriteSpecimenText(demo,633,25,14,"继续第 4 张  →",BodyFace(face),FontWeights.Normal,"#92DEC5");
            }
            board.Measure(new Size(w,h));board.Arrange(new Rect(0,0,w,h));board.UpdateLayout();
            var pixels=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            pixels.Render(board);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(pixels));
            using(var stream=File.Create(Path.Combine(Path.GetDirectoryName(logFile),"font-proof.png")))png.Save(stream);
        }
        private static void WriteSpecimenText(Canvas row,double x,double y,double size,string text,FontFamily font,
            FontWeight weight,string color){
            // Set the type size in device pixels, avoiding a bitmap enlargement
            // of the legacy Display-mode glyphs when rendering off-screen.
            var label=new TextBlock{Text=text,FontFamily=font,FontWeight=weight,FontSize=2*size,Foreground=Brush(color)};
            Canvas.SetLeft(label,2*x);Canvas.SetTop(label,2*y);row.Children.Add(label);
        }
    }
}
