using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Shijing {
    internal struct PageSize {
        internal int Width,Height;
        internal bool Failed;
        internal bool Known {get{return Failed||Width>0&&Height>0;}}
        internal bool Wide {get{return !Failed&&Width>Height*1.12;}}
        internal double Aspect {get{return Width>0&&Height>0?Width/(double)Height:.71;}}
        internal PageSize(int width,int height){Width=width;Height=height;Failed=false;}
    }

    internal sealed class ReadingPage {
        internal string Source,Label,Identity;
        internal int Frame;
        internal ZipArchiveEntry Entry;
    }

    // A book never expands an archive onto disk. Entry names are display
    // strings only. All image decoders receive independent seekable streams.
    internal sealed class ReaderBook : IDisposable {
        internal const int MaxPages=50000;
        private const int MaxExpandedPage=128*1024*1024;
        internal const string PickerFilter="图片与漫画|*.cbz;*.zip;"+ImageDecoder.Patterns+
            "|漫画包|*.cbz;*.zip|"+ImageDecoder.Filter;
        internal readonly List<ReadingPage> Pages=new List<ReadingPage>();
        internal string Key,Title,Container;
        internal bool IsArchive {get{return archive!=null;}}
        internal bool MultiFrame,FolderSource;
        internal IList<string> OriginalFiles;
        internal int Start;
        internal PageSize[] Sizes;
        private ZipArchive archive;
        private readonly object archiveGate=new object();
        private volatile bool disposed;
        private byte[] recentBytes;
        private int recentEntry=-1;
        private Dictionary<string,int> pageNumbers;

        internal static bool ArchiveName(string file){
            try{
                string ext=Path.GetExtension((file??"").Trim().Trim('"'));
                return String.Equals(ext,".zip",StringComparison.OrdinalIgnoreCase)||
                       String.Equals(ext,".cbz",StringComparison.OrdinalIgnoreCase);
            }catch(ArgumentException){return false;}
        }
        internal static string Fingerprint(string id){
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-","");
        }
        internal string PageKey(int page){return Fingerprint(Pages[page].Identity);}
        internal int Locate(int index,string fingerprint){
            if(index>=0&&index<Pages.Count&&PageKey(index)==fingerprint)return index;
            if(pageNumbers==null){
                pageNumbers=new Dictionary<string,int>(StringComparer.Ordinal);
                for(int i=0;i<Pages.Count;i++)pageNumbers[PageKey(i)]=i;
            }
            int number;
            return fingerprint!=null&&pageNumbers.TryGetValue(fingerprint,out number)?number:-1;
        }
        private static FileStream LocalStream(string path){
            var file=new FileInfo(path);
            if(!PhotoCatalog.IsLocalContent(file))throw new IOException("文件已移动，或尚未保存到本地。");
            return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,
                                  32768,FileOptions.RandomAccess);
        }
        private static string ArchivePath(string value){
            string path=Path.GetFullPath(value.Trim().Trim('"'));
            if(!ArchiveName(path)||path.StartsWith(@"\\",StringComparison.Ordinal)||
               new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Network)
                throw new IOException("请选择本机的 ZIP 或 CBZ 漫画包。");
            return path;
        }
        private static bool PageName(string name){
            if(String.IsNullOrWhiteSpace(name)||name.Length>4096||name.StartsWith("/")||
               name.IndexOfAny(new[]{':','\r','\n','\0'})>=0||!ImageDecoder.Supports(name))return false;
            foreach(string part in name.Split('/'))
                if(part==".."||part=="."||part.Length==0||part.StartsWith("._",StringComparison.Ordinal)||
                   part.Equals("__MACOSX",StringComparison.OrdinalIgnoreCase))return false;
            return true;
        }
        internal static ReaderBook FromArchive(string location,CancellationToken token){
            token.ThrowIfCancellationRequested();
            string path=ArchivePath(location);
            var book=new ReaderBook{Container=path,Title=Path.GetFileName(path),Key=Fingerprint("zip|"+path.ToUpperInvariant())};
            try{
                var stream=LocalStream(path);
                try{book.archive=new ZipArchive(stream,ZipArchiveMode.Read,false,Encoding.Default);}
                catch{stream.Dispose();throw;}
                if(book.archive.Entries.Count>MaxPages*2)throw new IOException("漫画包目录过大，请分卷打开。");
                var counts=new Dictionary<string,int>(StringComparer.Ordinal);
                foreach(var entry in book.archive.Entries){
                    token.ThrowIfCancellationRequested();
                    string name=entry.FullName.Replace('\\','/');
                    if(!PageName(name))continue;
                    int duplicate;
                    counts.TryGetValue(name,out duplicate);
                    counts[name]=duplicate+1;
                    book.Pages.Add(new ReadingPage{Source=path,Label=name,Entry=entry,
                        Identity=name+"\0"+duplicate});
                    if(book.Pages.Count>MaxPages)throw new IOException("页数超过 50,000，请分卷打开。");
                }
                if(book.Pages.Count==0)throw new IOException("漫画包中没有支持的图片。");
                book.Pages.Sort((a,b)=>{
                    int order=PhotoCatalog.NaturalCompare(a.Label,b.Label);
                    return order!=0?order:String.CompareOrdinal(a.Identity,b.Identity);
                });
                token.ThrowIfCancellationRequested();
                book.Sizes=new PageSize[book.Pages.Count];
                return book;
            }catch(InvalidDataException e){
                book.Dispose();throw new IOException("无法打开漫画包，请检查它是否为完整、未加密的 ZIP 或 CBZ 文件。",e);
            }catch{book.Dispose();throw;}
        }

        internal static ReaderBook FromFiles(IList<string> files,int start,bool folder,CancellationToken token,bool openTiff=true){
            if(files==null||files.Count==0)throw new IOException("请先选择要阅读的图片。");
            if(files.Count>MaxPages)throw new IOException("一次最多阅读 50,000 页，请分批打开。");
            token.ThrowIfCancellationRequested();
            start=Math.Max(0,Math.Min(files.Count-1,start));
            var book=new ReaderBook{FolderSource=folder,OriginalFiles=files};
            string selected=files[start];
            string extension=Path.GetExtension(selected).ToLowerInvariant();
            if(openTiff&&(extension==".tif"||extension==".tiff")){
                int count=0;
                try{
                    using(var stream=LocalStream(selected))ImageDecoder.Inspect(stream,0,out count);
                }catch(Exception){count=0;}
                if(count>MaxPages)throw new IOException("TIFF 页数超过 50,000 页。");
                if(count>1){
                    book.MultiFrame=true;book.Container=selected;
                    book.Title=Path.GetFileName(selected);
                    book.Key=Fingerprint("tiff|"+selected.ToUpperInvariant());
                    for(int n=0;n<count;n++)book.Pages.Add(new ReadingPage{
                        Source=selected,Label="第 "+(n+1)+" 页",Frame=n,Identity="frame|"+n});
                    book.Sizes=new PageSize[count];
                    return book;
                }
            }
            string parent=Path.GetDirectoryName(selected);
            bool sameFolder=true;
            foreach(var file in files){
                token.ThrowIfCancellationRequested();
                if(!String.Equals(parent,Path.GetDirectoryName(file),StringComparison.OrdinalIgnoreCase))sameFolder=false;
                book.Pages.Add(new ReadingPage{Source=file,Label=Path.GetFileName(file),Identity=file.ToUpperInvariant()});
            }
            book.Title=sameFolder?new DirectoryInfo(parent).Name:"本组图片";
            book.Key=Fingerprint(folder&&sameFolder?"folder|"+parent.ToUpperInvariant():
                "selection|"+String.Join("\0",book.Pages.Select(page=>page.Identity)));
            book.Sizes=new PageSize[book.Pages.Count];
            book.Start=start;
            return book;
        }
        private Stream OpenPage(int index,CancellationToken token){
            token.ThrowIfCancellationRequested();
            if(disposed)throw new OperationCanceledException();
            var page=Pages[index];
            if(page.Entry==null)return LocalStream(page.Source);
            lock(archiveGate){
                token.ThrowIfCancellationRequested();
                if(disposed)throw new OperationCanceledException();
                if(recentEntry==index&&recentBytes!=null)return new MemoryStream(recentBytes,false);
                long size=page.Entry.Length;
                if(size<=0||size>MaxExpandedPage)throw new InvalidDataException("空白页或单页文件超过 128 MiB。");
                byte[] bytes=new byte[(int)size];
                using(var source=page.Entry.Open()){
                    int at=0;
                    while(at<bytes.Length){
                        if(disposed)throw new OperationCanceledException();
                        token.ThrowIfCancellationRequested();
                        int amount=source.Read(bytes,at,Math.Min(bytes.Length-at,65536));
                        if(amount<=0)throw new InvalidDataException("漫画页数据不完整。");
                        at+=amount;
                    }
                    if(source.ReadByte()!=-1)throw new InvalidDataException("漫画页数据长度不符。");
                }
                if(size<=32*1024*1024){recentEntry=index;recentBytes=bytes;}
                return new MemoryStream(bytes,false);
            }
        }
        internal PageSize Inspect(int index,CancellationToken token){
            try{
                using(var stream=OpenPage(index,token)){
                    int count;
                    var size=ImageDecoder.Inspect(stream,Pages[index].Frame,out count);
                    return new PageSize(size.Width,size.Height);
                }
            }catch(OperationCanceledException){throw;}
             catch(Exception){return new PageSize{Failed=true};}
        }
        internal Picture DecodePage(int index,int edge,CancellationToken token){
            using(var stream=OpenPage(index,token))
                return ImageDecoder.Decode(stream,edge,Pages[index].Frame);
        }
        internal ReadingOptions InitialLayout(CancellationToken token){
            var options=new ReadingOptions();
            if(MultiFrame){
                options.Mode=ReadingMode.Single;options.Fit=ReadingFit.Page;
            }else if(IsArchive){
                // A portrait cover on its own is a poor clue for a webtoon.
                // Check the next page too. Never scan an entire book at startup.
                for(int i=0;i<Math.Min(2,Pages.Count);i++){
                    if(!Sizes[i].Known)Sizes[i]=Inspect(i,token);
                    if(Sizes[i].Failed||Sizes[i].Aspect<.50)return options;
                }
                options.Mode=Pages.Count>=3?ReadingMode.Spread:ReadingMode.Single;
                options.Fit=ReadingFit.Page;
            }
            return options;
        }
        internal BitmapSource Region(int index,PageSize size,Int32Rect bounds,double ratio,CancellationToken token){
            using(var stream=OpenPage(index,token))
                return ImageDecoder.LoadRegion(stream,Pages[index].Frame,size.Width,size.Height,bounds,ratio);
        }
        public void Dispose(){
            disposed=true;
            if(archive==null)return;
            lock(archiveGate){
                recentBytes=null;
                if(archive!=null){archive.Dispose();archive=null;}
            }
        }
    }
}
