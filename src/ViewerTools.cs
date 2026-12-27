using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private static readonly string[] MatNames={"跟随画布","棋盘格","白色","黑色"};
        private static readonly Brush[] Mats={null,CheckerBrush(),Brush("#FFFFFF"),Brush("#000000")};
        private static Brush CheckerBrush(){
            var pattern=new DrawingGroup();
            using(var dc=pattern.Open()){
                dc.DrawRectangle(Brush("#CED2D5"),null,new Rect(0,0,22,22));
                var gray=Brush("#A2ABB1");
                dc.DrawRectangle(gray,null,new Rect(0,0,11,11));
                dc.DrawRectangle(gray,null,new Rect(11,11,11,11));
            }
            var brush=new DrawingBrush(pattern){TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
                Viewport=new Rect(0,0,22,22),ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,22,22)};
            brush.Freeze();return brush;
        }

        // Keep squares screen-sized and clip the backing to the actual image.
        // The photo itself is never flattened, including when copied.
        private static void PositionMat(Border mat,Matrix m,int w,int h){
            if(mat.Background==null||w<=0||h<=0){
                mat.Visibility=Visibility.Collapsed;return;
            }
            Point a=m.Transform(new Point(0,0)),b=m.Transform(new Point(w,h));
            Canvas.SetLeft(mat,Math.Min(a.X,b.X));Canvas.SetTop(mat,Math.Min(a.Y,b.Y));
            mat.Width=Math.Abs(a.X-b.X);mat.Height=Math.Abs(a.Y-b.Y);
            mat.Visibility=Visibility.Visible;
        }
        private void UpdateMat(){
            var mat=Get<Border>("AlphaMat");
            mat.Background=Mats[options.Alpha];
            if(picture==null)mat.Visibility=Visibility.Collapsed;
            else PositionMat(mat,singleTransform,picture.Width,picture.Height);
            foreach(var pane in panes){
                pane.Mat.Background=mat.Background;
                if(pane.Ready)PositionMat(pane.Mat,pane.Frame.Transform,pane.Preview.Width,pane.Preview.Height);
            }
            Get<Border>("LensMat").Background=mat.Background;
            var button=Get<Button>("AlphaButton");
            Accent(button,options.Alpha!=0);
            button.ToolTip="透明区域 · "+MatNames[options.Alpha]+"    A 切换";
            AutomationProperties.SetName(button,"透明区域底色 · "+MatNames[options.Alpha]);
        }
        private void SetMat(int value){
            options.Alpha=value;
            SaveOptions();
            Tip("透明区域 · "+MatNames[value]);
        }
        private void ToggleTopmost(){
            win.Topmost=!win.Topmost;
            var button=Get<Button>("StayOnTop");
            string label=win.Topmost?"取消窗口置顶":"窗口置顶";
            Get<RotateTransform>("PinTilt").Angle=win.Topmost?0:36;
            Accent(button,win.Topmost);
            button.ToolTip=label+"  Ctrl + Shift + T";
            AutomationProperties.SetName(button,label);
            Tip(win.Topmost?"窗口已置顶 · 仅本次有效":"已取消置顶");
        }
        private static readonly string[] SettingsPages={"Feel","Library","Appearance","System"};
        private void ShowOptions(string tab){
            if(tab=="Appearance")BuildFaceSamples();
            if(tab=="Library")ShowWordStatus();
            foreach(string name in SettingsPages){
                Show(name+"Options",tab==name);
                Accent(Get<Button>(name+"Tab"),tab==name);
            }
            Show("FeelHint",tab=="Feel");Show("Defaults",tab=="Feel");
            if(tab=="System")RefreshRegistration(null);
            Get<ScrollViewer>("SettingsScroll").ScrollToTop();
        }
        private void HookViewerTools(){
            On("StayOnTop",ToggleTopmost);
            On("AlphaButton",()=>SetMat((options.Alpha+1)%4));
            HookAppearance();
            foreach(string tab in SettingsPages){
                string name=tab;On(name+"Tab",()=>ShowOptions(name));
            }
            for(int i=0;i<4;i++){
                int mat=i; Option("Mat"+i,()=>options.Alpha=mat);
            }
            foreach(int step in new[]{10,20,40}){
                int value=step;Option("Step"+step,()=>options.WheelStep=value);
            }
            foreach(int power in new[]{2,4,8}){
                int value=power;Option("Power"+power,()=>options.LensPower=lensPower=value);
            }
            HookLens();
            HookPeek();
            HookSingleDetail();
            HookRegistration();
        }
        private bool ToolKey(KeyEventArgs e){
            if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.T){
                if(!e.IsRepeat)ToggleTopmost();e.Handled=true;return true;
            }
            if(inGallery||Reading||prefs.IsVisible||quickOpen||infoFile!=null||index<0||
                Keyboard.Modifiers!=ModifierKeys.None)return false;
            if(e.Key==Key.Escape&&(lensOn||lensHeld)){
                StopLens();e.Handled=true;return true;
            }
            if(e.Key==Key.A||e.Key==Key.M){
                if(!e.IsRepeat){
                    if(e.Key==Key.A)SetMat((options.Alpha+1)%4);
                    else ToggleLens();
                }
                e.Handled=true;return true;
            }
            return false;
        }
        private double WheelFactor(int delta){
            return Math.Pow(1+options.WheelStep/100.0,delta/120.0);
        }
        // Precision wheels deliver several small deltas per notch. Do not let
        // them flip through a whole folder, or combine unrelated gestures.
        private sealed class WheelSteps {
            private int remainder,lastTick;
            internal int Add(int delta,int time){
                if(delta==0)return 0;
                if(unchecked((uint)(time-lastTick))>400||Math.Sign(remainder)!=Math.Sign(delta))remainder=0;
                lastTick=time;
                remainder+=Math.Max(-1200,Math.Min(1200,delta));
                int steps=remainder/120;
                remainder%=120;
                return steps;
            }
            internal void Clear(){remainder=0;}
        }
        private readonly WheelSteps pageWheel=new WheelSteps(),stripWheel=new WheelSteps(),lensWheel=new WheelSteps();
        private void WheelPage(int delta){
            int steps=pageWheel.Add(delta,Environment.TickCount);
            if(steps!=0)Move(-Math.Sign(steps));
        }
    }
}
