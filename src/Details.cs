using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal sealed partial class Viewer {
        private string infoFile;
        private int infoRevision;

        private void HookDetails(){
            var shade=Get<Grid>("InfoShade");
            shade.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==shade){CloseDetails();e.Handled=true;}};
            On("CloseInfo",CloseDetails);
            On("DetailFolder",()=>{string file=infoFile;CloseDetails();RevealFile(file);});
            On("DetailCopy",()=>{string file=infoFile;CloseDetails();CopyItem(file,CopyChoice.Path);});
        }
        private void CloseDetails(){
            CloseWords();
            if(infoFile==null)return;
            infoRevision++;infoFile=null;
            Show("InfoShade",false);
            Get<Image>("DetailPreview").Source=null;
            FocusViewer();
        }
        private static string BytesText(long size){
            if(size<1024)return size+" B";
            double n=size;
            string[] names={"KB","MB","GB","TB"};
            int i=-1;
            do {n/=1024;i++;}while(n>=1024&&i<names.Length-1);
            return n.ToString("0.##")+" "+names[i]+"  ("+size.ToString("N0")+" 字节)";
        }

        private void DetailRow(string label,string value){
            if(String.IsNullOrWhiteSpace(value))return;
            var row=new DockPanel{Margin=new Thickness(0,0,2,8)};
            row.Children.Add(new TextBlock{Text=label,Width=88,Foreground=Brush("#AAB5BF")});
            row.Children.Add(new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,Foreground=Brush("#EBF1F5")});
            Get<StackPanel>("DetailRows").Children.Add(row);
        }
        private static string MetadataValue(Func<string> read){
            try{
                string value=read();
                if(String.IsNullOrWhiteSpace(value))return "";
                return value.Substring(0,Math.Min(110,value.Length)).Trim();
            }catch(Exception){return "";}
        }
        private sealed class DetailData {
            internal string Size,Changed,Created,Taken,Camera,Problem;
            internal Picture Preview;
        }
        private DetailData InspectPicture(string path){
            var result=new DetailData();
            var file=new FileInfo(path);
            if(!file.Exists){result.Problem="图片已移动或暂时无法读取";return result;}
            result.Size=BytesText(file.Length);
            result.Changed=file.LastWriteTime.ToString("yyyy-MM-dd  HH:mm:ss");
            result.Created=file.CreationTime.ToString("yyyy-MM-dd  HH:mm:ss");
            try{result.Preview=miniCache.Get(path,472);}
            catch(Exception){result.Problem="无法解码此图片";return result;}
            try {
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                    var meta=decoder.Frames[0].Metadata as BitmapMetadata;
                    if(meta!=null) {
                        result.Taken=MetadataValue(()=>meta.DateTaken);
                        string make=MetadataValue(()=>meta.CameraManufacturer);
                        string model=MetadataValue(()=>meta.CameraModel);
                        result.Camera=model.StartsWith(make,StringComparison.OrdinalIgnoreCase)?model:(make+" "+model).Trim();
                    }
                }
            } catch(Exception){/* Optional EXIF fields may be missing. */}
            return result;
        }
        private async void OpenDetails(string path){
            if(String.IsNullOrEmpty(path))return;
            CloseQuick();ClosePrefs();EndPan();EndComparePan();
            int id=++infoRevision;infoFile=path;
            Get<TextBox>("DetailPath").Text=path;
            Text("DetailName",Path.GetFileName(path));
            Get<Image>("DetailPreview").Source=null;
            var rows=Get<StackPanel>("DetailRows");rows.Children.Clear();
            DetailRow("状态","读取中…");
            Show("InfoShade",true);
            DetailData info;
            try {info=await Task.Run(()=>InspectPicture(path));}
            catch(Exception){info=new DetailData{Problem="文件不可用"};}
            if(closed||id!=infoRevision)return;
            rows.Children.Clear();
            if(info.Preview!=null){
                Get<Image>("DetailPreview").Source=info.Preview.Bitmap;
                DetailRow("分辨率",info.Preview.Width+" × "+info.Preview.Height+" 像素");
            }
            DetailRow("格式",Path.GetExtension(path).TrimStart('.').ToUpperInvariant());
            DetailRow("大小",info.Size);
            DetailRow("拍摄时间",info.Taken);
            DetailRow("拍摄设备",info.Camera);
            DetailRow("创建时间",info.Created);
            DetailRow("修改时间",info.Changed);
            DetailRow("状态",info.Problem);
        }
    }
}
