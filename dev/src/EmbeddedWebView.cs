using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// WebView2 SDK assemblies are embedded in the executable; the Microsoft-signed
// native loader is materialized in WARNerd's own cache directory.
internal static class EmbeddedWebView
{
    static bool registered;
    static IntPtr loader;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr LoadLibrary(string path);

    internal static void Register()
    {
        if (registered) return;
        registered = true;
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            string name = new AssemblyName(e.Name).Name;
            string resource = name == "Microsoft.Web.WebView2.Core" ? "WebView2.Core.dll" :
                name == "Microsoft.Web.WebView2.WinForms" ? "WebView2.WinForms.dll" : null;
            if (resource == null) return null;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)) {
                if (s == null) return null;
                using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); return Assembly.Load(m.ToArray()); }
            }
        };
    }

    internal static void PrepareLoader()
    {
        if (loader != IntPtr.Zero) return;
        string arch = Environment.Is64BitProcess ? "x64" : "x86";
        string resource = "WebView2.Loader." + arch + ".dll";
        byte[] bytes;
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)) {
            if (s == null) throw new InvalidOperationException("缺少 WebView2 运行库：" + resource);
            using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); bytes = m.ToArray(); }
        }
        string dir = Path.Combine(AppState.CacheDir, "webview2", "sdk-1.0.2535.41", arch);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "WebView2Loader.dll");
        bool same = false;
        if (File.Exists(path)) {
            using (SHA256 sha = SHA256.Create()) {
                byte[] expected = sha.ComputeHash(bytes), actual = sha.ComputeHash(File.ReadAllBytes(path));
                same = expected.Length == actual.Length;
                for (int i = 0; same && i < expected.Length; i++) same = expected[i] == actual[i];
            }
        }
        if (!same) File.WriteAllBytes(path, bytes);
        loader = LoadLibrary(path);
        if (loader == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法加载 WebView2 运行库");
    }

    internal static string UserDataFolder
    {
        get { return Path.Combine(AppState.CacheDir, "webview2", "profile"); }
    }
}
