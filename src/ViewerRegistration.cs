using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using EntryState=Shijing.WindowsRegistration.State;

namespace Shijing {
    internal sealed partial class Viewer {
        private WindowsRegistration registration;
        private EntryState registered;
        private string registrationOwner;

        private void HookRegistration(){
            On("RegisterViewer",()=>ChangeRegistration(true));
            On("UnregisterViewer",()=>ChangeRegistration(false));
            On("DefaultSettings",OpenDefaultSettings);
        }
        private void RefreshRegistration(string feedback){
            string message;
            try{
#if SELFTEST
                if(registration==null)throw new InvalidOperationException("测试程序未连接临时注册表。");
#else
                if(registration==null)registration=new WindowsRegistration(Registry.CurrentUser,
                    Assembly.GetExecutingAssembly().Location);
#endif
                registered=registration.Inspect(out registrationOwner);
                message=registered==EntryState.Ready?"已添加到当前用户的打开方式。打开系统设置，选择要用拾景打开的图片格式。":
                    registered==EntryState.Missing?"先将拾景添加到打开方式，再去系统设置选择图片格式。添加后，原来的默认应用保持不变。":
                    registered==EntryState.Moved?"已注册另一位置的拾景。可确认更新为当前程序。":
                    registered==EntryState.Incomplete?"拾景的打开方式不完整，可以点下方按钮修复。":
                    "检测到同名的其他注册信息，已保留原设置。";
            }catch(Exception ex){
                registered=EntryState.Conflict;
                message="暂时无法读取打开方式。"+ex.GetBaseException().Message;
            }
            Text("DefaultStatus",message);
            var add=Get<Button>("RegisterViewer");
            add.Content=registered==EntryState.Ready?"已添加 ✓":registered==EntryState.Moved?"更新程序位置":
                registered==EntryState.Incomplete?"修复打开方式":"添加到打开方式";
            add.IsEnabled=registered!=EntryState.Ready&&registered!=EntryState.Conflict;
            Show("UnregisterViewer",registered==EntryState.Ready||registered==EntryState.Incomplete);
            Text("SystemStatus",feedback);Show("SystemStatus",!String.IsNullOrEmpty(feedback));
        }
        private void ChangeRegistration(bool add){
            if(registration==null||registered==EntryState.Conflict)return;
            if(!add||registered==EntryState.Moved){
                string question=add?"将当前用户的拾景打开方式从以下位置更新为当前程序？\n\n"+registrationOwner:
                    "要移除拾景在当前用户下添加的打开方式吗？\n\n如果拾景仍是默认应用，请先在 Windows 设置中选好其他查看器。图片、收藏和书架记录将保留。";
                if(MessageBox.Show(win,question,"拾景 · Windows 打开方式",MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            }
            try{
                registration.Change(add,registrationOwner);
#if !SELFTEST
                WindowsRegistration.Notify();
#endif
                RefreshRegistration(add?"已添加。点击「默认应用设置」继续。":"已移除拾景添加的打开方式。");
            }catch(Exception ex){
                RefreshRegistration("未能完成操作。"+ex.GetBaseException().Message);
            }
        }
        private void OpenDefaultSettings(){
#if !SELFTEST
            string uri=WindowsRegistration.SettingsUri(registered==EntryState.Ready,Environment.OSVersion.Version.Build);
            try{
                Process.Start(new ProcessStartInfo(uri){UseShellExecute=true});
            }catch(Exception){
                try{Process.Start(new ProcessStartInfo("ms-settings:defaultapps"){UseShellExecute=true});}
                catch(Exception){RefreshRegistration("请在 Windows 设置中打开「应用 › 默认应用」。");}
            }
#endif
        }
    }
}
