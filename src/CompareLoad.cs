using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly DispatcherTimer detailTimer=Timer(125);
        private readonly LatestWork detailWork=new LatestWork();
        private int detailRevision;

        private void LoadPreviews(int id) {
            var pendingPanes=panes.Where(p=>p.Preview==null&&!p.Failed)
                .OrderByDescending(p=>p==activePane).ToArray();
            int bound=panes.Count<=2?1536:panes.Count<=4?1280:960;
            // Two preview lanes regardless of the number of photos.
            for(int lane=0;lane<2;lane++){
                int start=lane;
                var worker=lane==0?front:ahead;
                worker.Replace(delegate{
                    for(int n=start;n<pendingPanes.Length;n+=2){
                        if(!IsCurrent(id))return;
                        var pane=pendingPanes[n];
                        Picture preview=null;
                        string error=null;
                        try {preview=cache.Get(pane.File,bound);}
                        catch(Exception ex){error=ex.Message;}
                        if(!IsCurrent(id))return;
                        Later(delegate{
                            if(!IsCurrent(id)||!panes.Contains(pane))return;
                            pane.Preview=preview;
                            if(preview==null) {
                                pane.Failed=true;
                                pane.Message.Text="无法显示此图";
                                pane.Cell.ToolTip=error;
                            } else {
                                pane.Message.Visibility=Visibility.Collapsed;
                                pane.Render(Dpi,false);
                                QueueDetails();
                            }
                            if(activePane==pane)RefreshActive();
                        });
                    }
                });
            }
        }

        private void InvalidateDetails(){
            Interlocked.Increment(ref detailRevision);
            detailTimer.Stop();
            detailWork.Replace(null);
        }
        private void QueueDetails(){
            InvalidateDetails();
            if(Comparing&&!closed&&panning==null)detailTimer.Start();
        }
        private sealed class RegionRequest {
            internal Pane Target;
            internal int Width,Height;
            internal Int32Rect Region;
            internal double Level;
        }
        private void LoadDetails(){
            if(!Comparing||closed)return;
            int id=turn, revision=detailRevision;
            var requests=new List<RegionRequest>();
            foreach(var pane in panes.OrderByDescending(p=>p==activePane)){
                Int32Rect region;double level;
                if(pane.NeedsDetail(Dpi,out region,out level)){
                    requests.Add(new RegionRequest{Target=pane,Region=region,Level=level,
                        Width=pane.Preview.Width,Height=pane.Preview.Height});
                }
            }
            if(requests.Count==0)return;
            detailWork.Replace(delegate {
                foreach(var request in requests){
                    if(!IsCurrent(id)||revision!=Volatile.Read(ref detailRevision))return;
                    var job=request;
                    BitmapSource pixels=null;
                    try {
                        pixels=ImageDecoder.LoadRegion(job.Target.File,job.Width,job.Height,job.Region,job.Level);
                    } catch(Exception) { /* Keep the working preview. */ }
                    if(!IsCurrent(id)||revision!=Volatile.Read(ref detailRevision))return;
                    Later(delegate{
                        var pane=job.Target;
                        if(!IsCurrent(id)||revision!=detailRevision||!panes.Contains(pane))return;
                        if(pixels!=null){
                            pane.Detail=pixels;pane.Region=job.Region;pane.Level=job.Level;
                            pane.Render(Dpi,false);
                        } else {
                            pane.DetailFailed=true;
                            if(activePane==pane){RefreshActive();Tip("未能读取细节，已保留预览。按 F5 可重试");}
                        }
                    });
                }
            });
        }
    }
}
