using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private sealed class WordPage {
            internal WordResult Original;
            internal string Draft;
        }
        private readonly Dictionary<WordMode,WordPage> wordPages=new Dictionary<WordMode,WordPage>();
        private readonly Dictionary<WordMode,WordPage> selectedPages=new Dictionary<WordMode,WordPage>();
        private WordMode wordMode;
        private WordPage wordCurrent;
        private FoundPhoto wordPhoto;
        private CancellationTokenSource wordJob;
        private bool wordAdjusting;
        private string wordFile;
        private bool WordsOpen{get{return wordFile!=null;}}
        private TextBox WordEditor{get{return Get<TextBox>("WordEditor");}}
        private bool Inspecting{get{return WordsOpen||infoFile!=null;}}
        private bool HasWordMode(WordMode mode){
            return mode==WordMode.Quick||new OcrPack(OcrPack.Root,mode).Available;
        }
        private WordMode CopyMode{get{return HasWordMode(options.CopyMode)?options.CopyMode:WordMode.Quick;}}
        private static string WordSample(){
            foreach(WordMode mode in new[]{WordMode.Mobile,WordMode.Accurate}){
                var pack=new OcrPack(OcrPack.Root,mode);
                if(!pack.Available)continue;
                var file=new FileInfo(Path.Combine(pack.Folder,"识别样图.png"));
                if(PhotoCatalog.IsLocalContent(file)&&PhotoCatalog.CanIndex(file.Attributes)&&file.Length>0&&file.Length<=1024*1024)
                    return file.FullName;
            }
            return null;
        }
        private void ShowWordStatus(){
            bool mobile=HasWordMode(WordMode.Mobile),accurate=HasWordMode(WordMode.Accurate);
            Show("WordTry",!Reading&&WordSample()!=null);
            string engines=mobile&&accurate?"轻量增强、高精度":mobile?"轻量增强":accurate?"高精度":"";
            Text("WordInstallState",engines.Length==0?"系统快速可用。要启用增强模式，请将可选模型包解压到拾景所在目录。":
                "已安装"+engines+"。右键图片选择「增强文字识别」可切换模式，当前复制使用"+OcrPack.Label(CopyMode)+"。");
        }
        private void HookWords(){
            On("WordTry",()=>{
                string file=WordSample();
                if(file!=null)OpenWords(file);
                else ShowWordStatus();
            });
            var shade=Get<Grid>("WordShade");
            shade.PreviewMouseDown+=(s,e)=>{if(e.OriginalSource==shade){CloseWords();e.Handled=true;}};
            On("WordClose",CloseWords);
            On("WordRetry",()=>ReadWords(wordMode));
            On("WordCopy",CopyFromPanel);
            On("WordReset",()=>{
                if(wordCurrent==null)return;
                WordEditor.Text=wordCurrent.Original.Text;
                WordEditor.ScrollToHome();WordEditor.Focus();
            });
            On("WordDefault",()=>{
                if(!WordsOpen||wordCurrent==null||!HasWordMode(wordMode))return;
                options.CopyMode=wordMode;
                bool saved=options.Save();
                WordControls();
                WordHint(saved?"右键「复制图中文字」将使用"+OcrPack.Label(wordMode)+"。":"当前目录无法保存，复制偏好仅本次有效。",!saved);
            });
            foreach(WordMode value in Enum.GetValues(typeof(WordMode))){
                WordMode choice=value;
                Get<RadioButton>("Word"+choice).Checked+=delegate{
                    if(WordsOpen&&!wordAdjusting&&choice!=wordMode)ReadWords(choice);
                };
            }
            WordEditor.TextChanged+=delegate{
                if(wordCurrent==null||wordAdjusting)return;
                wordCurrent.Draft=WordEditor.Text;
                WordControls();WordInstructions();
            };
            WordEditor.SelectionChanged+=delegate{if(!wordAdjusting&&wordCurrent!=null)WordControls();};
            HookWordPreview();
        }
        private void WordHint(string message,bool warning=false){
            Text("WordHint",message);
            Get<TextBlock>("WordHint").Foreground=Brush(warning?"#EFBB8D":"#ADBCC2");
        }
        private void WordInstructions(){
            if(wordChoosing)WordHint("在左侧拖出矩形，松开后只识别框内文字。按 Esc 取消框选。");
            else if(wordCurrent!=null&&wordCurrent.Original.Limited){
                WordHint("原图文字较多，仅显示部分结果。可框选需要的区域继续识别。",true);
            }else if(wordCrop.HasValue){
                WordHint("当前只识别框内文字。返回整图前，请先复制需要保留的选区内容。");
            }else if(!Get<RadioButton>("WordMobile").IsEnabled&&!Get<RadioButton>("WordAccurate").IsEnabled){
                WordHint("增强模式需要可选模型包。请解压到拾景所在目录，重新打开此面板。");
            }else if(wordCurrent!=null&&wordCurrent.Draft!=wordCurrent.Original.Text){
                WordHint("已校对，修改只在此窗口保留。选中文字后可单独复制。");
            }else WordHint("滚轮缩放原图，拖动查看。右侧可直接校对，选中文字后可单独复制。");
        }
        private void WordControls(){
            bool show=wordCurrent!=null,marked=wordMode==options.CopyMode;
            var copy=Get<Button>("WordCopy");
            bool selected=show&&WordEditor.SelectionLength>0;
            copy.IsEnabled=show&&!String.IsNullOrWhiteSpace(selected?WordEditor.SelectedText:wordCurrent.Draft);
            copy.Content=selected?"复制选中":wordCrop.HasValue?"复制框内文字":"复制全部";
            Show("WordReset",show&&wordCurrent.Draft!=wordCurrent.Original.Text);
            var pin=Get<Button>("WordDefault");
            Show("WordDefault",!marked);Show("WordPinned",marked);
            pin.IsEnabled=show&&!marked;
            string summary=wordMode==WordMode.Quick?"Windows OCR":"PP-OCRv5";
            if(show){
                int length=selected?WordEditor.SelectionLength:wordCurrent.Draft.Length;
                summary=(selected?"已选 ":"")+length.ToString("N0")+" 字符   ·   "+
                    (wordCurrent.Original.Milliseconds/1000.0).ToString("0.00")+" 秒";
            }
            Text("WordSummary",summary);
        }
        private void WordNotice(string message,bool busy,bool retry=false){
            bool visible=message!=null;
            Show("WordNotice",visible);
            Show("WordBusy",busy);Get<ProgressBar>("WordBusy").IsIndeterminate=busy;
            Show("WordRetry",retry);Text("WordMessage",message);
            WordEditor.IsEnabled=!visible;
            WordEditor.IsReadOnly=visible;
        }
        private void OpenWords(string file){
            if(String.IsNullOrWhiteSpace(file)||PathOpen||Reading)return;
            BeginCopy();CloseDetails();ClosePrefs();CloseQuick();ClosePeek();
            StopLens();EndPan();EndComparePan();ClearDragCue();
            wordPhoto=FoundPhoto.Inspect(file);
            if(wordPhoto==null){Tip("无法打开这张图片，请先检查本地文件");return;}
            wordFile=file;
            Text("WordFileName",Path.GetFileName(file));
            Get<TextBlock>("WordFileName").ToolTip=Path.GetFileName(file);
            bool mobile=HasWordMode(WordMode.Mobile),accurate=HasWordMode(WordMode.Accurate);
            foreach(WordMode mode in new[]{WordMode.Mobile,WordMode.Accurate}){
                var button=Get<RadioButton>("Word"+mode);
                button.IsEnabled=mode==WordMode.Mobile?mobile:accurate;
                button.ToolTip=button.IsEnabled?
                    (mode==WordMode.Mobile?"PP-OCRv5 轻量模型，适合快速提取中文和数字":"PP-OCRv5 高精度模型，适合小字和复杂图片，耗时较长"):
                    "请将"+OcrPack.Label(mode)+"模型包解压到拾景所在目录，再打开此面板。";
            }
            Show("WordShade",true);
            LoadWordPhoto(wordPhoto);
            // Start with the fast local model. A user who prefers accuracy
            // can pin that model for both this panel and direct copying.
            WordMode initial=options.CopyMode==WordMode.Accurate&&accurate?WordMode.Accurate:
                mobile?WordMode.Mobile:accurate?WordMode.Accurate:WordMode.Quick;
            ReadWords(initial);
            if(win.IsActive)Get<RadioButton>("Word"+initial).Focus();
        }
        private void StopWordJob(){
            var job=wordJob;
            wordJob=null;
            if(job!=null)job.Cancel();
        }
        private void SetWordEditor(WordPage page){
            wordAdjusting=true;
            try{
                wordCurrent=page;
                // Prevent Undo from revealing another mode's or image's text.
                WordEditor.IsUndoEnabled=false;
                WordEditor.Text=page==null?"":page.Draft;
                WordEditor.IsUndoEnabled=true;
                WordEditor.Select(0,0);WordEditor.ScrollToHome();
            }finally{wordAdjusting=false;}
            WordControls();
        }
        private void ShowWords(WordPage page){
            SetWordEditor(page);
            if(page.Original.Text.Length==0)WordNotice("没有识别出文字\n可以试试其他模式。",false);
            else WordNotice(null,false);
            WordInstructions();
        }
        private async void ReadWords(WordMode mode){
            if(!WordsOpen||wordPhoto==null)return;
            StopWordJob();
            wordMode=mode;
            wordAdjusting=true;
            try{Get<RadioButton>("Word"+mode).IsChecked=true;}finally{wordAdjusting=false;}
            WordPage page;
            var region=wordCrop;
            var pages=region.HasValue?selectedPages:wordPages;
            if(pages.TryGetValue(mode,out page)){ShowWords(page);return;}
            SetWordEditor(null);WordInstructions();
            WordNotice("正在准备…",true);
            var job=wordJob=new CancellationTokenSource();
            var token=job.Token;
            var stamp=wordPhoto;
            try{
                var result=await Task.Run(()=>{
                    stamp.Check();
                    var copy=FoundPhoto.Inspect(stamp.File);
                    return EnhancedOcr.Read(copy,mode,token,status=>Later(()=>{
                        if(!closed&&wordJob==job)Text("WordMessage",status);
                    }),region);
                },token);
                if(closed||wordJob!=job)return;
                stamp.Check();
                result.Text=WindowsLines(result.Text);
                page=new WordPage{Original=result,Draft=result.Text};
                pages[mode]=page;
                ShowWords(page);
            }catch(OperationCanceledException){}
             catch(Exception e){
                if(closed||wordJob!=job)return;
                WordNotice(WordFailure(e,mode),false,true);
                WordHint("本次没有复制文字。可切换模式，或检查图片和模型后重试。",true);
            }finally{
                if(wordJob==job)wordJob=null;
                job.Dispose();
            }
        }
        private static string WordFailure(Exception e,WordMode mode){
            return e is IOException||e is InvalidDataException?e.Message:
                mode==WordMode.Quick?"系统识别失败，请检查 Windows 文字识别语言。":
                "增强识别未完成，请检查模型包和 Windows ML 支持。";
        }
        private static string WindowsLines(string text){return text.Replace("\r\n","\n").Replace("\n","\r\n");}
        private void CopyFromPanel(){
            if(!WordsOpen||wordCurrent==null)return;
            string text=WordEditor.SelectionLength==0?WordEditor.Text:WordEditor.SelectedText;
            if(String.IsNullOrWhiteSpace(text))return;
            BeginCopy();
            try{
                var data=new DataObject();data.SetText(WindowsLines(text),TextDataFormat.UnicodeText);
                WriteClipboard(data);
                Text("WordHint","已复制"+(WordEditor.SelectionLength==0?"全部文字":"选中文字")+"，可按 Ctrl + V 粘贴。");
                Get<TextBlock>("WordHint").Foreground=Brush("#99E8CA");
            }catch(ExternalException){WordHint("剪贴板正忙，请稍后再试。",true);}
        }
        private bool WordKey(KeyEventArgs e){
            if(!WordsOpen)return false;
            if(e.Key==Key.Escape){
                if(wordChoosing)EndWordSelection();
                else CloseWords();
                e.Handled=true;
            }
            else if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.C){
                if(!e.IsRepeat)CopyFromPanel();
                e.Handled=true;
            }else if(Keyboard.Modifiers==ModifierKeys.Control&&e.Key==Key.A){
                if(wordCurrent!=null){WordEditor.Focus();WordEditor.SelectAll();}
                e.Handled=true;
            }
            // Let WPF handle editing, tab navigation and radio keys locally.
            return true;
        }
        private void CloseWords(){
            if(!WordsOpen)return;
            StopWordJob();wordFile=null;wordPhoto=null;
            ClearWordPhoto();wordPages.Clear();SetWordEditor(null);
            Text("WordFileName",null);Get<TextBlock>("WordFileName").ToolTip=null;
            WordNotice(null,false);
            Show("WordShade",false);
            if(!closed&&win.IsActive)FocusViewer();
        }
    }
}
