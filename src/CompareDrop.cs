using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;

namespace Shijing {
    internal sealed partial class Viewer {
        private Pane dropCue;
        private int dropRequest;
        private Pane DropPane(string[] pathsToDrop, Visual hit){
            if(Reading||!Comparing||PathOpen||hit==null||pathsToDrop==null||
                pathsToDrop.Length!=1||!ImageDecoder.Supports(pathsToDrop[0]))return null;
            return panes.Find(p=>hit==p.Cell||p.Cell.IsAncestorOf(hit));
        }

        private void ShowDragCue(string[] incoming,Visual hit) {
            if(incoming==null||incoming.Length==0){ClearDragCue();return;}
            Pane target=DropPane(incoming,hit);
            if(target!=dropCue){
                if(dropCue!=null)dropCue.DropCue.Visibility=Visibility.Collapsed;
                dropCue=target;
            }
            if(target!=null) {
                Show("DragHint",false);
                target.DropCue.Visibility=Visibility.Visible;
            } else {
                Text("DragText",Reading||ReaderBook.ArchiveName(incoming[0])?"松开开始阅读":
                    Comparing&&incoming.Length>1?"松开以对比所选图片":"松开鼠标查看图片");
                Show("DragHint",true);
            }
        }
        private void ClearDragCue(){
            if(dropCue!=null)dropCue.DropCue.Visibility=Visibility.Collapsed;
            dropCue=null;
            Show("DragHint",false);
        }

        private async void ReplaceDropped(Pane destination,string input){
            int id=turn,revision=++dropRequest;
            try {
                string file=await Task.Run(()=>PhotoCatalog.First(new[]{input}));
                if(!IsCurrent(id)||revision!=dropRequest||!panes.Contains(destination))return;
                if(file==null){Tip("请选择可读取的本地图片");return;}
                int at=paths.FindIndex(p=>String.Equals(p,file,StringComparison.OrdinalIgnoreCase));
                if(at<0) {
                    // Immutable snapshots keep thumbnail requests on the old
                    // selection valid until the new selection is committed.
                    paths=new List<string>(paths){file};
                    at=paths.Count-1;
                }
                Pane existing=panes.Find(p=>p.Item==at);
                if(existing!=null) {
                    ActivatePane(existing);
                    Tip("这张图片已在对比中");return;
                }
                ActivatePane(destination);
                SelectComparison(at);
            } catch(Exception) {
                if(IsCurrent(id)&&revision==dropRequest)Tip("未能读取拖入的图片");
            }
        }
    }
}
