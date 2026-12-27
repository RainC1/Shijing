using System;
using System.IO;
using System.Windows;
using System.Reflection;
using System.Windows.Markup;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("拾景")]
[assembly: AssemblyProduct("拾景")]
[assembly: AssemblyDescription("本地图片查看器")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]
[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]

namespace Shijing {
    internal static class Program {
        [STAThread]
        public static int Main(string[] args) {
            try {
                var app = new Application();
                var asm = Assembly.GetExecutingAssembly();
                Window window;
                using (Stream xaml=asm.GetManifestResourceStream("Main.xaml"))
                    window=(Window)XamlReader.Load(xaml);
                using (Stream ico=asm.GetManifestResourceStream("Logo.ico")) {
                    var icons=BitmapDecoder.Create(ico,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
                    window.Icon=icons.Frames[icons.Frames.Count-1];
                }
                var viewer = new Viewer(window);
                window.Left = SystemParameters.WorkArea.Left + Math.Max(0,(SystemParameters.WorkArea.Width-window.Width)/2);
                window.Top = SystemParameters.WorkArea.Top + Math.Max(0,(SystemParameters.WorkArea.Height-window.Height)/2);
#if SELFTEST
                Smoke.Run(app, viewer, window, args);
#else
                if(args.Length>0) {
                    if(!Array.Exists(args,ReaderBook.ArchiveName))
                        ((FrameworkElement)window.FindName("Welcome")).Visibility=Visibility.Collapsed;
                }
                window.Loaded+=delegate{viewer.StartViewer(args);};
#endif
                return app.Run(window);
            } catch(Exception ex) {
#if SELFTEST
                File.WriteAllText(args[0], ex.ToString());
#else
                MessageBox.Show("未能启动拾景。\n"+ex.GetBaseException().Message,"拾景",MessageBoxButton.OK,MessageBoxImage.Error);
#endif
                return 1;
            }
        }
    }
}
