using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Shijing {
    // Keep the original list in its folder order for resume and comparison.
    // A sort works on a separate snapshot, including all file I/O.
    internal static class PhotoOrder {
        private sealed class Item {
            internal string File,Name;
            internal long Value;
        }
        internal static List<string> Sort(IList<string> files,int column,bool descending,CancellationToken token){
            var rows=new List<Item>(files.Count);
            foreach(string file in files){
                token.ThrowIfCancellationRequested();
                var row=new Item{File=file,Name=Path.GetFileName(file)};
                if(column!=1){
                    try{
                        var info=new FileInfo(file);
                        if(!PhotoCatalog.IsLocalContent(info))row.Value=-1;
                        else if(column==2)row.Value=info.LastWriteTimeUtc.Ticks;
                        else if(column==3)row.Value=info.Length;
                        else using(var input=info.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                            int count;
                            var size=ImageDecoder.Inspect(input,0,out count);
                            row.Value=(long)size.Width*size.Height;
                        }
                    }catch(Exception){row.Value=-1;}
                }
                rows.Add(row);
            }
            try{
                rows.Sort((x,y)=>{
                    token.ThrowIfCancellationRequested();
                    if((x.Value<0)!=(y.Value<0))return x.Value<0?1:-1;
                    int order=column==1?PhotoCatalog.NaturalCompare(x.Name,y.Name):x.Value.CompareTo(y.Value);
                    if(order!=0)return descending?-order:order;
                    order=PhotoCatalog.NaturalCompare(x.Name,y.Name);
                    return order==0?PhotoCatalog.NaturalCompare(x.File,y.File):order;
                });
            }catch(InvalidOperationException){token.ThrowIfCancellationRequested();throw;}
            token.ThrowIfCancellationRequested();
            return rows.Select(r=>r.File).ToList();
        }
    }
    internal sealed partial class Viewer {
        private static readonly string[] orderNames={"默认顺序","名称","修改日期","文件大小","分辨率"};
        private static readonly string[] orderIcons={
            "M3 6H20 M3 12H16 M3 18H12",
            "M2 18L8 4 14 18 M5 13H11 M16 9Q22 6 22 11V18 M22 13Q14 12 16 17Q18 20 22 16",
            "M3 5H21V21H3Z M7 2V8 M17 2V8 M3 11H21 M8 15H11",
            "M5 2H14L20 8V22H5Z M14 2V8H20 M9 13H16M9 17H14",
            "M2 4H22V20H2Z M6 15L10 11 14 15 17 12 20 15 M15 8H16"};
        private List<string> orderSource,orderedFiles;
        private CancellationTokenSource sortRequest;
        private bool sortFromTop;
        private void ShowPhotoSorting(){
            CloseQuick();
            for(int i=0;i<orderNames.Length;i++){
                int column=i;
                string hint=column==options.GallerySort?"✓":column==4?"按总像素":"";
                var b=MenuAction("SortBy"+i,orderIcons[i],orderNames[i],hint,
                    ()=>SetPhotoOrder(column,column==options.GallerySort?options.Descending:column>1));
                Accent(b,column==options.GallerySort);
            }
            Divider();
            for(int i=0;i<2;i++){
                bool desc=i==1;
                var b=MenuAction(desc?"SortDescending":"SortAscending",
                    desc?"M11 3V19 M5 13L11 19 17 13":"M11 19V3 M5 9L11 3 17 9",
                    desc?"降序":"升序",options.Descending==desc&&options.GallerySort!=0?"✓":"",
                    ()=>SetPhotoOrder(options.GallerySort==0?1:options.GallerySort,desc));
                Accent(b,options.Descending==desc&&options.GallerySort!=0);
            }
            var button=Get<Button>("SortPhotos");
            PlaceQuick(button.TranslatePoint(new Point(0,button.ActualHeight+3),Get<Grid>("Root")),252);
        }
        private void SetPhotoOrder(int column,bool descending){
            if(!inGallery||results!=null)return;
            options.GallerySort=column;options.Descending=descending;
            CancelSorting();sortFromTop=true;
            RefreshGallery(true);
            if(!options.Save())Tip("排序偏好仅本次有效");
        }
        private void CancelSorting(){
            if(sortRequest!=null)sortRequest.Cancel();
            sortRequest=null;orderSource=orderedFiles=null;sortFromTop=false;
        }
        private List<string> OrderPhotos(List<string> source){
            int column=options.GallerySort;
            var button=Get<Button>("SortPhotos");
            string label=column==0?"排序":orderNames[column]+(options.Descending?" ↓":" ↑");
            Text("SortLabel",label);
            button.ToolTip=column==0?"按名称、修改日期、文件大小或分辨率排序":label+"  ·  点击更换排序";
            Accent(button,column!=0);
            if(column==0||source.Count<2){
                CancelSorting();return source;
            }
            if(orderSource!=null&&orderSource.SequenceEqual(source)){
                if(sortRequest!=null)Text("SortLabel","排序中…");
                return orderedFiles??source;
            }
            if(sortRequest!=null)sortRequest.Cancel();
            orderSource=new List<string>(source);
            orderedFiles=null;
            Text("SortLabel","排序中…");
            SortPhotosAsync(orderSource,column,options.Descending);
            return source;
        }
        private async void SortPhotosAsync(List<string> snapshot,int column,bool descending){
            var job=sortRequest=new CancellationTokenSource();
            var token=job.Token;
            try{
                var sorted=await Task.Run(()=>PhotoOrder.Sort(snapshot,column,descending,token),token);
                if(closed||sortRequest!=job||!inGallery||token.IsCancellationRequested)return;
                orderedFiles=sorted;
            }catch(OperationCanceledException){return;}
            catch(Exception){
                if(sortRequest!=job||closed)return;
                orderedFiles=snapshot;Tip("暂时无法排序，已保留原顺序");
            }finally{
                if(sortRequest==job)sortRequest=null;
                job.Dispose();
            }
            if(results==null){
                bool top=sortFromTop;sortFromTop=false;
                if(!top)RememberVisiblePhoto();
                RefreshGallery(top);
            }
        }
    }
}
