using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace Shijing {
    internal sealed partial class Viewer {
        private readonly ThumbnailStore previewStore=new ThumbnailStore(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
#if SELFTEST
            "qa-previews-"+Guid.NewGuid().ToString("N")+".sqlite3"));
#else
            "Shijing.thumbnails.sqlite3"));
#endif
        private bool clearingPreviews;
        private void HookPreviewStore(){
            var setting=Get<CheckBox>("SavePreviews");
            setting.IsChecked=!options.NoPreviews;
            previewStore.Enable(!options.NoPreviews);
            setting.Click+=delegate{
                options.NoPreviews=setting.IsChecked!=true;
                previewStore.Enable(!options.NoPreviews);
                if(!options.Save())Tip("缩略图偏好仅本次有效");
                if(options.NoPreviews)ClearPreviewStore();else ShowPreviewInfo();
            };
            On("ClearPreviews",ClearPreviewStore);
        }
        private void ShowPreviewInfo(){
            long size=previewStore.Size;
            string usage=size<32768?"0":size<104858?"<0.1":(size/1048576.0).ToString("0.0");
            Text("PreviewInfo",clearingPreviews?"正在清空…":options.NoPreviews&&size<32768?
                "已关闭磁盘缓存。仅在当前运行期间保留预览。":
                "本机缓存 "+usage+" MB / "+ThumbnailStore.LimitMiB+" MB，仅保存图库小图。");
            Get<Button>("ClearPreviews").IsEnabled=!clearingPreviews&&size>0;
            Get<CheckBox>("SavePreviews").IsEnabled=!clearingPreviews;
        }
        private async void ClearPreviewStore(){
            if(clearingPreviews)return;
            clearingPreviews=true;previewStore.Invalidate();ShowPreviewInfo();
            bool ok=await Task.Run(()=>previewStore.Clear());
            clearingPreviews=false;
            if(closed)return;
            ShowPreviewInfo();
            if(!ok)Text("PreviewInfo","清空失败，请确认目录可写，并关闭其他拾景窗口后重试。");
            else Tip("图库缩略图缓存已清空，原图和标记已保留");
        }
    }
}
