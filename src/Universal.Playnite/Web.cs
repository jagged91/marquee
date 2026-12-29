using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Events;

namespace Universal.Playnite
{
    class WebViews : IWebViewFactory
    {
        readonly string dir; public WebViews(string d) { dir = d; }
        public IWebView CreateOffscreenView() => CreateOffscreenView(new WebViewSettings()); public IWebView CreateOffscreenView(WebViewSettings s) => Program.OnUi(() => new Web(dir, s, false)); public IWebView CreateView(int w, int h) => CreateView(w, h, Colors.White); public IWebView CreateView(int w, int h, Color c) => CreateView(new WebViewSettings { WindowWidth = w, WindowHeight = h, WindowBackground = c }); public IWebView CreateView(WebViewSettings s) => Program.OnUi(() => new Web(dir, s, true));
    }
    /// <summary>A web page for an extension, mostly for signing in. Playnite uses Chromium for these, and so does WebView2.</summary>
    class Web : IWebView
    {
        [System.Runtime.InteropServices.DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v); [System.Runtime.InteropServices.DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        static Task<CoreWebView2Environment> env; readonly WebView2 view = new WebView2(); readonly Window w; readonly Task ready; readonly bool shown; TaskCompletionSource<bool> loaded = new TaskCompletionSource<bool>(); bool dialog;
        public Web(string dir, WebViewSettings s, bool show)
        {
            shown = show; w = Looks.Window(show ? "Sign in" : "Working"); w.Content = view; if (show) { w.Width = Math.Max(900, s.WindowWidth); w.Height = Math.Max(700, s.WindowHeight); }
            else { w.WindowStyle = WindowStyle.None; w.ShowInTaskbar = false; w.ShowActivated = false; w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -32000; w.Top = -32000; w.Width = 1280; w.Height = 900; w.SourceInitialized += (a, b) => { var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000); }; w.Show(); }
            ready = Begin(dir, s); w.Closed += (a, b) => { loaded.TrySetResult(false); if (!dialog) IsDisposed = true; };
        }
        async Task Begin(string dir, WebViewSettings s)
        {
            if (shown && !w.IsLoaded) { var t = new TaskCompletionSource<bool>(); w.Loaded += (a, b) => t.TrySetResult(true); await t.Task; }
            await view.EnsureCoreWebView2Async(await (env ?? (env = CoreWebView2Environment.CreateAsync(null, dir)))); var c = view.CoreWebView2; if (!string.IsNullOrEmpty(s?.UserAgent)) c.Settings.UserAgent = s.UserAgent; c.Settings.IsPasswordAutosaveEnabled = false;
            c.NewWindowRequested += (a, e) => { e.Handled = true; c.Navigate(e.Uri); }; c.NavigationStarting += (a, e) => LoadingChanged?.Invoke(this, new WebViewLoadingChangedEventArgs { IsLoading = true }); c.NavigationCompleted += (a, e) => { loaded.TrySetResult(e.IsSuccess); LoadingChanged?.Invoke(this, new WebViewLoadingChangedEventArgs { IsLoading = false }); }; c.WindowCloseRequested += (a, e) => Close();
        }
        T Do<T>(Func<CoreWebView2, Task<T>> f) => Program.Wait(async () => { await ready; return await f(view.CoreWebView2); });
        public event EventHandler<WebViewLoadingChangedEventArgs> LoadingChanged; public bool CanExecuteJavascriptInMainFrame => view.CoreWebView2 != null; public Window WindowHost => w; public bool IsDisposed { get; private set; }
        public void Open() => Program.OnUi(() => { w.Show(); w.Activate(); }); public bool? OpenDialog() => Program.OnUi(() => { dialog = true; w.Loaded += (s, e) => w.Activate(); w.ShowDialog(); return (bool?)true; });
        public async void Navigate(string u) { try { await Program.Ui.InvokeAsync(async () => { await ready; loaded = new TaskCompletionSource<bool>(); view.CoreWebView2.Navigate(u); }).Task.Unwrap(); } catch (Exception e) { Program.Say("error", "web: " + e.Message); } }
        public void NavigateAndWait(string u) => Do(async c => { loaded = new TaskCompletionSource<bool>(); c.Navigate(u); await Task.WhenAny(loaded.Task, Task.Delay(60000)); return true; });
        static async Task<string> Eval(CoreWebView2 c, string s) => JsonConvert.DeserializeObject<string>(await c.ExecuteScriptAsync(s));
        public string GetPageText() => Do(c => Eval(c, "document.body?document.body.innerText:''")); public Task<string> GetPageTextAsync() => Task.Run(() => GetPageText()); public string GetPageSource() => Do(c => Eval(c, "document.documentElement.outerHTML")); public Task<string> GetPageSourceAsync() => Task.Run(() => GetPageSource()); public string GetCurrentAddress() => Program.OnUi(() => view.Source?.ToString() ?? "");
        public Task<JavaScriptEvaluationResult> EvaluateScriptAsync(string s) => Task.Run(() => { try { var t = JToken.Parse(Do(async c => await c.ExecuteScriptAsync(s))); return new JavaScriptEvaluationResult { Success = true, Result = t is JValue v ? v.Value : t is JArray a ? (object)a.ToObject<List<object>>() : t.ToObject<System.Dynamic.ExpandoObject>() }; } catch (Exception e) { return new JavaScriptEvaluationResult { Success = false, Message = e.Message }; } });
        void Drop(Func<CoreWebView2Cookie, bool> f, string u = null) => Do(async c => { foreach (var k in (await c.CookieManager.GetCookiesAsync(u)).Where(f)) c.CookieManager.DeleteCookie(k); return true; });
        public void DeleteDomainCookies(string d) => Drop(k => k.Domain.TrimStart('.').Equals(d.TrimStart('.'), StringComparison.OrdinalIgnoreCase)); public void DeleteDomainCookiesRegex(string r) => Drop(k => Regex.IsMatch(k.Domain, r)); public void DeleteCookies(string u, string n) => Drop(k => string.IsNullOrEmpty(n) || k.Name == n, string.IsNullOrEmpty(u) ? null : u);
        public List<HttpCookie> GetCookies() => Do(async c => (await c.CookieManager.GetCookiesAsync(null)).Select(k => new HttpCookie { Name = k.Name, Value = k.Value, Domain = k.Domain, Path = k.Path, Secure = k.IsSecure, HttpOnly = k.IsHttpOnly, Expires = k.IsSession ? (DateTime?)null : k.Expires }).ToList());
        public void SetCookies(string u, string d, string n, string v, string p, DateTime e) => SetCookies(u, new HttpCookie { Domain = d, Name = n, Value = v, Path = p, Expires = e }); public void SetCookies(string u, HttpCookie k) => Do(c => { var x = c.CookieManager.CreateCookie(k.Name, k.Value, string.IsNullOrEmpty(k.Domain) ? new Uri(u).Host : k.Domain, string.IsNullOrEmpty(k.Path) ? "/" : k.Path); x.IsSecure = k.Secure; x.IsHttpOnly = k.HttpOnly; if (k.Expires is DateTime e) x.Expires = e; c.CookieManager.AddOrUpdateCookie(x); return Task.FromResult(true); });
        public void Close() => Program.OnUi(() => { if (w.IsVisible) w.Close(); }); public void Dispose() { if (IsDisposed && !shown) return; IsDisposed = true; Program.OnUi(() => { loaded.TrySetResult(false); try { view.Dispose(); w.Close(); } catch (InvalidOperationException) { } }); }
    }
}
