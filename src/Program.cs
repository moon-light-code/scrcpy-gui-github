using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;

namespace ScrcpyGui
{
    public static class Program
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool SetDllDirectory(string lpPathName);

        [STAThread]
        public static void Main()
        {
            BootstrapNativeAndManagedDependencies();
            LaunchWpfApplication();
        }

        private static void BootstrapNativeAndManagedDependencies()
        {
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;

            var nativeDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ScrcpyGui",
                "native");
            Directory.CreateDirectory(nativeDir);

            var loaderPath = Path.Combine(nativeDir, "WebView2Loader.dll");
            var asm = Assembly.GetExecutingAssembly();
            using (var resStream = asm.GetManifestResourceStream("ScrcpyGui.lib.WebView2Loader.dll"))
            {
                if (resStream != null)
                {
                    bool needWrite = !File.Exists(loaderPath) || new FileInfo(loaderPath).Length != resStream.Length;
                    if (needWrite)
                    {
                        using (var fs = new FileStream(loaderPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                        {
                            resStream.CopyTo(fs);
                        }
                    }
                }
            }

            if (File.Exists(loaderPath))
            {
                SetDllDirectory(nativeDir);
                LoadLibrary(loaderPath);
            }
        }

        private static Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            var shortName = new AssemblyName(args.Name).Name;
            string resourceName = null;
            if (string.Equals(shortName, "Microsoft.Web.WebView2.Core", StringComparison.OrdinalIgnoreCase))
            {
                resourceName = "ScrcpyGui.lib.Microsoft.Web.WebView2.Core.dll";
            }
            else if (string.Equals(shortName, "Microsoft.Web.WebView2.Wpf", StringComparison.OrdinalIgnoreCase))
            {
                resourceName = "ScrcpyGui.lib.Microsoft.Web.WebView2.Wpf.dll";
            }

            if (resourceName == null)
            {
                return null;
            }

            var asm = Assembly.GetExecutingAssembly();
            using (var stream = asm.GetManifestResourceStream(resourceName))
            {
                if (stream == null) return null;
                var bytes = new byte[stream.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int read = stream.Read(bytes, offset, bytes.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                return Assembly.Load(bytes);
            }
        }

        private static void LaunchWpfApplication()
        {
            var app = new Application();
            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var window = new MainWindow();
            app.Run(window);
        }
    }
}
