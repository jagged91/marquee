using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Marquee.Playnite
{
    /// <summary>
    /// Marquee starts this and talks to it in lines of JSON: {"id":1,"m":"details","p":{…}} comes in on standard input,
    /// {"id":1,"r":…} or {"id":1,"e":"what went wrong"} goes out. Lines with "ev" are news nobody asked for.
    /// It ends when standard input closes, so it can't outlive Marquee.
    /// </summary>
    static class Program
    {
        static readonly object gate = new object(); static StreamWriter to;
        internal static Dispatcher Ui; internal static Host Host;
        internal static readonly JsonSerializerSettings Wire = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore, ContractResolver = new DefaultContractResolver { NamingStrategy = new CamelCaseNamingStrategy(false, true) } };

        [System.Runtime.InteropServices.DllImport("kernel32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern bool SetDllDirectory(string s);
        [STAThread]
        static int Main()
        {
            SetDllDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite")); var utf = new UTF8Encoding(false); to = new StreamWriter(Console.OpenStandardOutput(), utf) { AutoFlush = true }; var from = new StreamReader(Console.OpenStandardInput(), utf);
            Console.SetOut(TextWriter.Null); System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12 | (System.Net.SecurityProtocolType)12288;
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly; var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; Ui = app.Dispatcher; SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Ui));
            app.DispatcherUnhandledException += (s, e) => { Say("error", "" + e.Exception); e.Handled = true; };
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Say("error", "stopped: " + e.ExceptionObject);
            TaskScheduler.UnobservedTaskException += (s, e) => { Say("error", "" + e.Exception.GetBaseException()); e.SetObserved(); };
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) => { if (s is Window w && w.ShowInTaskbar && w.Left > -30000) Say("window", new { hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle.ToString() }); }));
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => Find(e.Name); Host = new Host();
            new Thread(() =>
            {
                string line; while ((line = from.ReadLine()) != null) { JObject o; try { o = JObject.Parse(line); } catch (JsonException) { continue; } Answer(o); }
                Ui.BeginInvoke(new Action(() => { try { Host.Close(); } catch { } app.Shutdown(); })); Thread.Sleep(4000); Environment.Exit(0);
            }) { IsBackground = true, Name = "commands" }.Start();
            return app.Run();
        }
        /// <summary>Where to look for libraries: here, in each extension's folder, and in Playnite's own folder if it's installed, since extensions count on what it brings along.</summary>
        internal static readonly List<string> Homes = new List<string> { AppDomain.CurrentDomain.BaseDirectory };
        static System.Reflection.Assembly Find(string full)
        {
            var want = new System.Reflection.AssemblyName(full); if (want.Name.EndsWith(".resources")) return null; bool Fits(System.Reflection.AssemblyName n) => n.Name == want.Name && (want.Version == null || n.Version.Major == want.Version.Major);
            var had = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == want.Name).ToList(); if (had.FirstOrDefault(a => Fits(a.GetName())) is System.Reflection.Assembly same) return same;
            var files = Homes.Concat(new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite") }).Select(d => Path.Combine(d, want.Name + ".dll")).Where(File.Exists).ToList();
            foreach (var strict in new[] { true, false })
            {
                foreach (var f in files) try { if (!strict || Fits(System.Reflection.AssemblyName.GetAssemblyName(f))) return System.Reflection.Assembly.LoadFrom(f); } catch (Exception e) when (e is BadImageFormatException || e is FileLoadException) { }
                if (had.Count > 0) return had[0];
            }
            return null;
        }
        static async void Answer(JObject o)
        {
            var id = o["id"]; object r = null; string e = null;
            try { r = await Task.Run(() => Host.Do((string)o["m"], o["p"] as JObject ?? new JObject())); }
            catch (Exception x) { x = x is AggregateException a ? a.GetBaseException() : x is System.Reflection.TargetInvocationException t ? t.InnerException : x; e = x.Message; Say("error", o["m"] + ": " + x); }
            Write(new { id, r, e });
        }
        static void Write(object o) { var s = JsonConvert.SerializeObject(o, Wire); lock (gate) try { to.WriteLine(s); } catch (IOException) { } }
        internal static void Say(string ev, object p) => Write(new { ev, p });
        internal static T OnUi<T>(Func<T> f) => Ui.CheckAccess() ? f() : Ui.Invoke(f);
        internal static void OnUi(Action f) { if (Ui.CheckAccess()) f(); else Ui.Invoke(f); }
        /// <summary>Waits for something that needs the window thread, without freezing it when this is the window thread.</summary>
        internal static T Wait<T>(Func<Task<T>> f)
        {
            if (!Ui.CheckAccess()) return Ui.InvokeAsync(f).Task.Unwrap().GetAwaiter().GetResult();
            var frame = new DispatcherFrame(); var t = f(); t.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default); if (!t.IsCompleted) Dispatcher.PushFrame(frame); return t.GetAwaiter().GetResult();
        }
    }
}
