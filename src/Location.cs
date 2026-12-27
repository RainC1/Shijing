using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Shijing {
    internal sealed partial class Viewer {
        private CancellationTokenSource pathScan;
        private bool addingToShelf;
        private TextBox PathBox { get { return Get<TextBox>("FolderPath"); } }
        private bool PathOpen { get { return Get<Grid>("FolderShade").Visibility==Visibility.Visible; } }

        private void HookLocation(){
            On("Folder", OpenFolder);
            On("BrowseFolder", BrowseLocation);
            On("BrowseBookFile",BrowseShelfBooks);
            On("SubmitFolder", SubmitLocation);
            On("DismissFolder", CloseLocation);
            On("CancelFolder", CloseLocation);
            var shade=Get<Grid>("FolderShade");
            shade.MouseLeftButtonDown+=(sender,e)=>{
                if(e.OriginalSource==shade){ CloseLocation(); e.Handled=true; }
            };
            PathBox.TextChanged+=delegate {
                Show("FolderPlaceholder",PathBox.Text.Length==0);
                Show("FolderError",false);
            };
            DataObject.AddPastingHandler(PathBox,delegate(object sender,DataObjectPastingEventArgs e) {
                if(PathBox.IsReadOnly)return;
                string value=null;
                if(e.DataObject.GetDataPresent(DataFormats.FileDrop)){
                    var files=e.DataObject.GetData(DataFormats.FileDrop) as string[];
                    if(files!=null&&files.Length==1)value=files[0];
                } else if(e.DataObject.GetDataPresent(DataFormats.UnicodeText)){
                    value=e.DataObject.GetData(DataFormats.UnicodeText) as string;
                }
                if(value==null||value.Length>32767)return;
                try {
                    // Explorer's "Copy as path" puts quotes around the full path.
                    // Replace the old location even if the caret was moved earlier.
                    value=CleanLocation(value);
                    PathBox.Text=value;
                    PathBox.CaretIndex=value.Length;
                    e.CancelCommand();
                } catch(IOException) { /* Ordinary partial text follows normal editing rules. */ }
            });
        }

        private void OpenFolder(){
            if(shelfOpen){OpenShelfDialog();return;}
            string file=Reading?readerBook.Pages[readerPage].Source:current;
            OpenLocation(file==null?"":Path.GetDirectoryName(file));
        }

        private void OpenLocation(string value,bool adding=false){
            CloseDetails();CloseQuick();
            if(pathScan!=null)CancelLookup();
            ClosePrefs();EndPan();EndComparePan();
            Show("Tip",false);
            addingToShelf=adding;
            Text("FolderTitle",!adding?"打开文件夹":shelfBooks?"添加到书架":"添加相册");
            Text("FolderHelp",!adding?"粘贴本地文件夹、图片或 ZIP / CBZ 漫画包路径，按 Enter 打开。":
                shelfBooks?"粘贴图片文件夹、ZIP / CBZ 漫画包或多页 TIFF 的本地路径。":
                "粘贴本地图片文件夹的路径。只添加链接，不移动图片。");
            Show("AlbumChildren",adding&&!shelfBooks);
            Get<CheckBox>("AlbumChildren").IsChecked=false;
            Get<Button>("BrowseFolder").Content=adding?"选择文件夹…":"浏览…";
            Show("BrowseBookFile",adding&&shelfBooks);
            LookupState(false);
            Show("FolderShade",true);
            PathBox.Text=value??"";
            Show("FolderError",false);
            PathBox.Focus();
            Keyboard.Focus(PathBox);
            PathBox.SelectAll();
        }

        private void LookupState(bool busy){
            PathBox.IsReadOnly=busy;
            Get<Button>("SubmitFolder").IsEnabled=!busy;
            Get<Button>("SubmitFolder").Content=busy?"读取中…":addingToShelf?"添加":"打开";
            Get<Button>("BrowseFolder").IsEnabled=!busy;
            Get<Button>("BrowseBookFile").IsEnabled=!busy;
            Get<CheckBox>("AlbumChildren").IsEnabled=!busy;
        }

        private void CancelLookup(){
            if(pathScan!=null)pathScan.Cancel();
            pathScan=null;
            LookupState(false);
        }

        private void CloseLocation(){
            if(!PathOpen)return;
            CancelLookup();
            Show("FolderShade",false);
            addingToShelf=false;
            PathBox.Text="";
            FocusViewer();
        }

        private void PathProblem(string problem){
            Text("FolderError",problem);Show("FolderError",true);
            PathBox.Focus();PathBox.SelectAll();
        }

        private void BrowseLocation(){
            if(pathScan!=null)return;
            string selected;
            try { selected=FolderPicker.Browse(win,current==null?null:Path.GetDirectoryName(current)); }
            catch(Exception){
                PathProblem("系统文件夹选择器暂时不可用，请在上方粘贴本地路径。");
                return;
            }
            if(selected==null){PathBox.Focus();return;}
            PathBox.Text=selected;
            if(addingToShelf&&!shelfBooks){PathBox.Focus();PathBox.SelectAll();return;}
            SubmitLocation();
        }

        private bool LocationKey(KeyEventArgs e) {
            if(!PathOpen)return false;
            if(e.Key==Key.Escape){
                CloseLocation();e.Handled=true;
            } else if(e.Key==Key.Enter && (PathBox.IsKeyboardFocusWithin||e.OriginalSource==PathBox)){
                SubmitLocation();e.Handled=true;
            } else if(e.Key==Key.L && (Keyboard.Modifiers&ModifierKeys.Control)!=0) {
                PathBox.Focus();PathBox.SelectAll();e.Handled=true;
            }
            // Leave Ctrl+V, Ctrl+A, navigation and editing to the text box.
            return true;
        }

        private static string CleanLocation(string text) {
            string value=(text??"").Trim();
            if(value.Length>=2 && value[0]=='"' && value[value.Length-1]=='"')
                value=value.Substring(1,value.Length-2);
            if(value.StartsWith("%",StringComparison.Ordinal))
                value=Environment.ExpandEnvironmentVariables(value);
            if(value.Length<3||!Char.IsLetter(value[0])||value[1]!=':'||(value[2]!='\\'&&value[2]!='/'))
                throw new IOException("请输入本机完整路径，例如 D:\\照片。");
            return value;
        }

        private async void SubmitLocation(){
            if(!PathOpen||pathScan!=null)return;
            if(addingToShelf){AddShelfItems(new[]{PathBox.Text},true);return;}
            var job=new CancellationTokenSource();
            pathScan=job;
            var token=job.Token;
            string raw=PathBox.Text;
            Show("FolderError",false);
            LookupState(true);
            try {
                string location=CleanLocation(raw);
                if(Reading||ReaderBook.ArchiveName(location)){
                    await OpenReaderInput(new[]{location},true,token);
                    return;
                }
                // Validate and enumerate in the background before replacing a working view.
                var opened=await Task.Run(delegate {
                    var input=new[]{location};
                    string first=PhotoCatalog.First(input);
                    var found=PhotoCatalog.Collect(input,token);
                    int at=first==null?0:found.FindIndex(p=>String.Equals(first,p,StringComparison.OrdinalIgnoreCase));
                    return Tuple.Create(found,Math.Max(0,at));
                },token);
                if(closed||token.IsCancellationRequested||pathScan!=job)return;
                CloseLocation();
                BeginOpen(false);
                paths=opened.Item1;
                Request(opened.Item2);
                CompleteGalleryOpen();
            } catch(OperationCanceledException) {
            } catch(Exception ex) {
                if(!closed&&!token.IsCancellationRequested&&pathScan==job){
                    LookupState(false);
                    PathProblem(ex is IOException ? ex.Message : "无法打开此位置，请检查路径和访问权限。");
                }
            } finally {
                if(pathScan==job){pathScan=null;LookupState(false);}
                job.Dispose();
            }
        }

        private void PasteLocation(){
            try { PasteLocation(Clipboard.GetDataObject()); }
            catch(ExternalException){Tip("剪贴板正忙，请稍后再粘贴");}
        }

        private void PasteLocation(IDataObject data){
            try {
                if(data!=null&&data.GetDataPresent(DataFormats.FileDrop)){
                    var files=data.GetData(DataFormats.FileDrop) as string[];
                    if(shelfOpen&&files!=null&&files.Length>0){AddShelfItems(files,false);return;}
                    if(files!=null&&files.Length>1){Open(files);return;}
                    if(files!=null&&files.Length==1){OpenLocation(files[0]);SubmitLocation();return;}
                }
                if(data!=null&&data.GetDataPresent(DataFormats.UnicodeText)) {
                    string text=((data.GetData(DataFormats.UnicodeText) as string)??"").Trim();
                    if(text.Length>0 && text.Length<=32767 && text.IndexOfAny(new[]{'\n','\r'})<0){
                        // Only accept a local path, never paste arbitrary clipboard data into the viewer.
                        CleanLocation(text);
                        if(shelfOpen){AddShelfItems(new[]{text},false);return;}
                        OpenLocation(text);SubmitLocation();return;
                    }
                }
            } catch(ExternalException){
                Tip("剪贴板正忙，请稍后再粘贴");return;
            } catch(IOException) { }
            Tip("请先复制本地文件夹或图片的完整路径");
        }
    }
}
