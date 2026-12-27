using System;
using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal enum CopyChoice { Image, File, Path, Name }

    internal sealed class ClipboardImage {
        internal BitmapSource Pixels;
        internal MemoryStream Png;
        internal static ClipboardImage Encode(BitmapSource source,int clockwise) {
            if(clockwise!=0)source=new TransformedBitmap(source,new RotateTransform(clockwise));
            if(source.Format!=PixelFormats.Bgra32)
                source=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
            var pixels=new CachedBitmap(source,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            pixels.Freeze();
            var stream=new MemoryStream();
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(pixels));
            encoder.Save(stream);
            stream.Position=0;
            return new ClipboardImage{Pixels=pixels,Png=stream};
        }
        internal DataObject Data(){
            var data=new DataObject();
            data.SetData("PNG",Png,false);
            data.SetImage(Pixels);
            return data;
        }
    }

    internal sealed partial class Viewer {
        private int copyRequest;
        private CancellationTokenSource wordCopyJob;
        private int BeginCopy(){
            int serial=++copyRequest;
            var previous=wordCopyJob;
            wordCopyJob=null;
            if(previous!=null)previous.Cancel();
            return serial;
        }
#if SELFTEST
        private DataObject testClipboard;
        private string testRevealedPath;
#endif
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

        private static uint ClipboardVersion(){
#if SELFTEST
            return 0;
#else
            return GetClipboardSequenceNumber();
#endif
        }
        private void WriteClipboard(DataObject data){
#if SELFTEST
            testClipboard=data;
#else
            Clipboard.SetDataObject(data,true);
#endif
        }

        private static StringCollection FileList(string[] files){
            var list=new StringCollection();
            foreach(string file in files){
                if(!PhotoCatalog.IsLocalContent(new FileInfo(file)))throw new FileNotFoundException();
                list.Add(file);
            }
            return list;
        }
        private static DataObject FileData(string[] files){return FileData(FileList(files));}
        private static DataObject FileData(StringCollection list){
            var data=new DataObject();
            data.SetFileDropList(list);
            // COPY, even when pasted into another folder on the same volume.
            data.SetData("Preferred DropEffect",new MemoryStream(BitConverter.GetBytes(1)),false);
            return data;
        }

        private async void CopyItem(string file,CopyChoice choice){
            if(String.IsNullOrEmpty(file))return;
            int id=BeginCopy();
            uint initial=ClipboardVersion();
            try {
                DataObject data;
                string message;
                if(choice==CopyChoice.Image) {
                    int rotation=0;
                    BitmapSource frame=null;
                    if(Comparing){
                        var pane=panes.Find(p=>p.File==file);
                        if(pane!=null)rotation=pane.Angle;
                    } else if(!inGallery&&current==file&&pending==null){
                        rotation=angle;
                        if(animatedFrame)frame=photo.Source as BitmapSource;
                    }
                    Tip("正在复制图片…");
                    // Decode the complete file, never the visible crop or a thumbnail.
                    var content=await Task.Run(delegate {
                        if(frame!=null)return ClipboardImage.Encode(frame,rotation);
                        var full=cache.Get(file,0);
                        if(full.Width!=full.Bitmap.PixelWidth||full.Height!=full.Bitmap.PixelHeight||
                            (long)full.Width*full.Height>36L*1024*1024)
                            throw new InvalidDataException("这张图较大，请用「复制文件」保留完整原图");
                        return ClipboardImage.Encode(full.Bitmap,rotation);
                    });
                    if(closed||copyRequest!=id)return;
                    if(ClipboardVersion()!=initial){Tip("剪贴板内容已更新，已取消这次复制");return;}
                    data=content.Data();
                    message="已复制图片  "+content.Pixels.PixelWidth+" × "+content.Pixels.PixelHeight;
                } else if(choice==CopyChoice.File){
                    data=FileData(new[]{file});
                    message="已复制文件，可粘贴到文件夹";
                } else {
                    data=new DataObject();
                    data.SetText(choice==CopyChoice.Name?Path.GetFileName(file):file,TextDataFormat.UnicodeText);
                    message=choice==CopyChoice.Name?"已复制文件名":"已复制完整路径";
                }
                WriteClipboard(data);
                Tip(message);
            } catch(FileNotFoundException){if(copyRequest==id)Tip("找不到文件，可能已经移动");}
              catch(ExternalException){if(copyRequest==id)Tip("剪贴板正忙，请稍后再试");}
              catch(InvalidDataException e){if(copyRequest==id)Tip(e.Message);}
              catch(Exception){if(copyRequest==id)Tip("复制失败，请检查图片或改用「复制文件」");}
        }
        private async void CopyWords(string file){
            if(String.IsNullOrEmpty(file))return;
            int id=BeginCopy();
            var job=wordCopyJob=new CancellationTokenSource();
            var token=job.Token;
            uint initial=ClipboardVersion();
            var mode=CopyMode;
            bool fallback=options.CopyMode!=mode;
            Tip("正在本机识别文字   ·   "+OcrPack.Label(mode));
            try{
                var result=await Task.Run(delegate{
                    var photo=FoundPhoto.Inspect(file);
                    return EnhancedOcr.Read(photo,mode,token,progress=>Later(()=>{
                        if(!closed&&job==wordCopyJob)Tip(progress);
                    }));
                },token);
                if(closed||id!=copyRequest)return;
                if(String.IsNullOrWhiteSpace(result.Text)){Tip("未识别出文字，剪贴板内容已保留");return;}
                if(initial!=ClipboardVersion()){Tip("剪贴板内容已更新，已取消这次复制");return;}
                var data=new DataObject();data.SetText(WindowsLines(result.Text),TextDataFormat.UnicodeText);
                WriteClipboard(data);
                Tip(result.Limited?"文字较多，已复制部分内容":fallback?"未找到增强模型，已使用系统快速识别并复制":
                    "已复制图中文字   ·   "+OcrPack.Label(mode));
            }catch(OperationCanceledException){}
             catch(ExternalException){if(!closed&&id==copyRequest)Tip("无法识别或复制文字，请稍后再试");}
             catch(Exception e){if(!closed&&id==copyRequest)Tip(WordFailure(e,mode));}
            finally{if(job==wordCopyJob)wordCopyJob=null;job.Dispose();}
        }
        private async void CopyPickedFiles(){
            if(picks.Count==0)return;
            int id=BeginCopy();
            var files=picks.ToArray();
            uint initial=ClipboardVersion();
            try {
                StringCollection list;
                if(files.Length>32){
                    Tip("正在检查 "+files.Length+" 个文件…");
                    list=await Task.Run(()=>FileList(files));
                }else list=FileList(files);
                if(closed||id!=copyRequest)return;
                if(initial!=ClipboardVersion()){Tip("剪贴板内容已更新，已取消这次复制");return;}
                WriteClipboard(FileData(list));
                Tip("已复制 "+files.Length+" 个文件");
            }catch(Exception){if(!closed&&id==copyRequest)Tip("复制失败，请检查所选文件是否仍可读取");}
        }
        private void RevealFile(string path){
            try {
                if(!File.Exists(path)){Tip("找不到此文件，可能已经移动");return;}
#if SELFTEST
                testRevealedPath=path;
#else
                var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo{
                    FileName=explorer,Arguments="/select,\""+path+"\"",UseShellExecute=false
                });
#endif
            } catch(Exception) {Tip("无法在文件夹中显示此图片");}
        }
    }
}
