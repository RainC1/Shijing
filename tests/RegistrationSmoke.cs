using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using AppEntry=Shijing.WindowsRegistration;

namespace Shijing {
    internal sealed partial class Viewer {
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        private static extern int RegLoadAppKeyW(string file,out SafeRegistryHandle hive,int access,int flags,int reserved);
        private void RegistrationChecks(string dir){
            // Private application hive, not HKCU. Even the real button path
            // cannot reach Windows settings in this build.
            SafeRegistryHandle handle;
            int result=RegLoadAppKeyW(Path.Combine(dir,"temp.hiv"),out handle,0x2001F,1,0);
            Check(result==0,"open private Windows registry fixture ("+result+")");
            using(handle)
            using(var root=RegistryKey.FromHandle(handle)){
                string path=Path.Combine(dir,@"本地 看图\拾景.exe"),prior;
                registration=new AppEntry(root,path);
                string key=@"Software\Classes\.png";
                using(var old=root.CreateSubKey(key)){old.SetValue("","Other.Image");}
                using(var old=root.CreateSubKey(AppEntry.OpenWith(".png"))){old.SetValue("Other.App","test");}
                using(var old=root.CreateSubKey(AppEntry.Registered)){old.SetValue("Other.App","Software\\Other");}
                Click("Settings");Click("SystemTab");Snapshot("windows-options");
                Check(registered==AppEntry.State.Missing&&Get<Button>("RegisterViewer").IsEnabled,
                    "opening Windows options never registers the app");
                Click("RegisterViewer");
                Check(registered==AppEntry.State.Ready&&Get<Button>("UnregisterViewer").IsVisible,
                    "explicit button registers for private current user");
                Snapshot("windows-ready");
                using(var command=root.OpenSubKey(AppEntry.Verb))
                    Check((string)command.GetValue("")=="\""+path+"\" \"%1\"","shell verb separately quotes Unicode executable and one file");
                using(var types=root.OpenSubKey(AppEntry.Types))
                    Check(types.ValueCount==AppEntry.Extensions.Length&&AppEntry.Extensions.All(x=>(string)types.GetValue(x)==AppEntry.ProgId)&&
                        types.GetValue(".exe")==null&&types.GetValue(".zip")==null,"register only supported image types");
                Check(AppEntry.Extensions.All(ext=>{
                    using(var k=root.OpenSubKey(AppEntry.OpenWith(ext)))return k.GetValue(AppEntry.ProgId)!=null;
                }),"all image extensions list alternative ProgID");
                using(var old=root.OpenSubKey(key))Check((string)old.GetValue("")=="Other.Image","existing extension default unchanged");
                Check(root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts")==null,"no writes to Explorer choices");
                using(var registeredApps=root.OpenSubKey(AppEntry.Registered))
                    Check((string)registeredApps.GetValue(AppEntry.AppName)==AppEntry.Capabilities,"registered user name and capabilities match");
                Check(AppEntry.SettingsUri(true,19045)=="ms-settings:defaultapps"&&
                    AppEntry.SettingsUri(false,26100)=="ms-settings:defaultapps"&&
                    AppEntry.SettingsUri(true,26100)=="ms-settings:defaultapps?registeredAppUser="+Uri.EscapeDataString("拾景"),
                    "Windows 10 settings and Windows 11 escaped deep link");
                registration.Change(true,path);
                using(var fileTypes=root.OpenSubKey(AppEntry.Types,true))fileTypes.DeleteValue(".ico");
                Check(registration.Inspect(out prior)==AppEntry.State.Incomplete,"partial registration detected");
                registration.Change(true,path);
                Check(registration.Inspect(out prior)==AppEntry.State.Ready,"idempotent repair restores missing value");
                string moved=Path.Combine(dir,@"新位置\拾景.exe");
                var next=new AppEntry(root,moved);
                Check(next.Inspect(out prior)==AppEntry.State.Moved&&prior==path,"moved copy must explicitly rebind");
                bool denied=false;try{next.Change(true,null);}catch(InvalidOperationException){denied=true;}
                Check(denied,"cannot bind over an unconfirmed installation");
                next.Change(true,path);
                denied=false;try{registration.Change(false,path);}catch(InvalidOperationException){denied=true;}
                Check(denied&&next.Inspect(out prior)==AppEntry.State.Ready,"old directory cannot unregister the newer installation");
                using(var k=root.OpenSubKey(AppEntry.Verb,true))k.SetValue("","another command");
                denied=false;try{next.Change(false,moved);}catch(InvalidOperationException){denied=true;}
                Check(denied&&next.Inspect(out prior)==AppEntry.State.Conflict,"modified commands protected");
                using(var k=root.OpenSubKey(AppEntry.Verb,true))k.SetValue("","\""+moved+"\" \"%1\"");
                using(var foreign=root.OpenSubKey(AppEntry.Handler,true))foreign.SetValue("another","leave");
                next.Change(false,moved);
                using(var old=root.OpenSubKey(AppEntry.OpenWith(".png")))
                    Check((string)old.GetValue("Other.App")=="test"&&old.GetValue(AppEntry.ProgId)==null,
                        "removal preserves another viewer and drops only our OpenWith entry");
                using(var old=root.OpenSubKey(AppEntry.Registered))
                    Check(old.GetValue("Other.App")!=null&&old.GetValue(AppEntry.AppName)==null,"other registered apps retained");
                using(var old=root.OpenSubKey(AppEntry.Handler))
                    Check((string)old.GetValue("another")=="leave"&&old.OpenSubKey("shell")==null,"unrelated values retained, own open verb removed");
                Check(next.Inspect(out prior)==AppEntry.State.Missing,"registration cleanly removed");
                Click("Done");registration=null;
            }
        }
    }
}
