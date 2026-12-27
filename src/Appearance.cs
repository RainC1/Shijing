using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly FontFamily classicFace=new FontFamily("Segoe UI, Microsoft YaHei UI");
        private readonly FontFamily roundFace=new FontFamily(new Uri("pack://application:,,,/"),
            "./fonts/#LXGW 975 Yuan SC, Microsoft YaHei UI, Segoe UI");
        private FontFamily cleanFace,headingFace;
        private string cleanFaceName,headingFaceName;
        private bool samplesBuilt;
        private InterfaceFace? appliedFace;

        // TryGetGlyphTypeface can succeed with a substitute. Check both the
        // family and a Chinese character before advertising a system face.
        private static bool HasFace(string name){
            try{
                var face=new Typeface(new FontFamily(name),FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
                GlyphTypeface glyph;
                return face.TryGetGlyphTypeface(out glyph)&&glyph.FamilyNames.Values.Any(n=>
                    String.Equals(n,name,StringComparison.OrdinalIgnoreCase))&&glyph.CharacterToGlyphMap.ContainsKey('景');
            }catch(ArgumentException){return false;}
             catch(System.IO.IOException){return false;}
             catch(System.IO.FileFormatException){return false;}
        }
        private void HookAppearance(){
            if(HasFace("Noto Sans SC")){
                cleanFaceName="Noto Sans SC";
                cleanFace=new FontFamily("Noto Sans SC, Microsoft YaHei UI, Segoe UI");
            }else if(HasFace("DengXian")){
                cleanFaceName="等线";
                cleanFace=new FontFamily("DengXian, Microsoft YaHei UI, Segoe UI");
            }else{
                cleanFaceName="系统黑体";cleanFace=classicFace;
            }
            foreach(InterfaceFace style in Enum.GetValues(typeof(InterfaceFace))){
                InterfaceFace face=style;
                Option("Face"+face,()=>options.Face=face);
            }
            On("LargeCover",()=>SetCovers(false));
            On("MosaicCover",()=>SetCovers(true));
            Get<RadioButton>("UseLargeCover").Checked+=delegate{if(!adjusting)SetCovers(false);};
            Get<RadioButton>("UseMosaicCover").Checked+=delegate{if(!adjusting)SetCovers(true);};
        }
        private FontFamily BodyFace(InterfaceFace face){
            return face==InterfaceFace.Round?roundFace:face==InterfaceFace.Classic?classicFace:cleanFace;
        }
        private FontFamily TitleFace(InterfaceFace face){
            if(face!=InterfaceFace.Serif)return BodyFace(face);
            if(headingFace==null){
                bool noto=HasFace("Noto Serif SC");
                headingFaceName=noto?"Noto Serif SC":"宋体";
                headingFace=new FontFamily(noto?"Noto Serif SC, SimSun, Microsoft YaHei UI":"SimSun, Microsoft YaHei UI");
            }
            return headingFace;
        }
        private static void TextStyle(DependencyObject target,InterfaceFace face){
            bool classic=face==InterfaceFace.Classic;
            TextOptions.SetTextFormattingMode(target,classic?TextFormattingMode.Display:TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(target,classic?TextRenderingMode.Auto:TextRenderingMode.Grayscale);
        }
        private void ApplyAppearance(){
            if(appliedFace!=options.Face){
                win.FontFamily=BodyFace(options.Face);
                win.Resources["HeadingFace"]=TitleFace(options.Face);
                TextStyle(win,options.Face);
                appliedFace=options.Face;
            }
            Get<RadioButton>("Face"+options.Face).IsChecked=true;
            DrawCoverPicker();
        }
        private void BuildFaceSamples(){
            if(samplesBuilt)return;
            samplesBuilt=true;
            FaceSample(InterfaceFace.Sans,"清晰黑体",cleanFaceName);
            FaceSample(InterfaceFace.Round,"柔和圆体","霞鹜 975 圆体");
            TitleFace(InterfaceFace.Serif);
            FaceSample(InterfaceFace.Serif,"书卷标题",headingFaceName+" · 仅标题");
            FaceSample(InterfaceFace.Classic,"原版","微软雅黑 UI");
        }
        private void FaceSample(InterfaceFace face,string label,string name){
            var button=Get<RadioButton>("Face"+face);
            var panel=new StackPanel();
            var heading=new DockPanel();
            var info=new TextBlock{Text=name,FontSize=12,Foreground=Brush("#B2BFC5"),VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(info,Dock.Right);
            heading.Children.Add(info);
            heading.Children.Add(new TextBlock{Text=label,Foreground=Brush("#C9D5D9"),FontWeight=FontWeights.Medium,FontSize=13});
            panel.Children.Add(heading);
            var sample=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,4,0,0)};
            TextStyle(sample,face);
            sample.Children.Add(new TextBlock{Text="湖光山色",FontFamily=TitleFace(face),
                FontWeight=FontWeights.SemiBold,FontSize=18,Foreground=Brush("#F4F7F7"),VerticalAlignment=VerticalAlignment.Center});
            sample.Children.Add(new TextBlock{Text="旅行 2026  ·  128 张",FontFamily=BodyFace(face),
                FontSize=13,Foreground=Brush("#C4D1D3"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,3,0,0)});
            panel.Children.Add(sample);
            button.Content=panel;
            AutomationProperties.SetName(button,label+" · "+name);
        }
        private void DrawCoverPicker(){
            bool mosaic=options.Mosaic;
            Get<RadioButton>(mosaic?"UseMosaicCover":"UseLargeCover").IsChecked=true;
            foreach(string key in new[]{"LargeCover","MosaicCover"}){
                var button=Get<Button>(key);
                bool on=(key=="MosaicCover")==mosaic;
                button.Background=Brush(on?"#344F48":"Transparent");
                button.Foreground=Brush(on?"#A5F3D9":"#BFCDD1");
                button.FontWeight=on?FontWeights.Medium:FontWeights.Normal;
                AutomationProperties.SetItemStatus(button,on?"已选中":"未选中");
            }
        }
        private void SetCovers(bool mosaic){
            if(options.Mosaic==mosaic||pendingRemoval!=null)return;
            options.Mosaic=mosaic;
            adjusting=true;
            try{DrawCoverPicker();}finally{adjusting=false;}
            if(shelfOpen&&!shelfBooks)ReflowCovers();
            if(!options.Save())Tip("无法写入设置，封面样式仅本次有效");
        }
    }
}
