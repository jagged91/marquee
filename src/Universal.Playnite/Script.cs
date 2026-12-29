using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Management.Automation;
using System.Management.Automation.Runspaces;
using System.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace Universal.Playnite
{
    /// <summary>An extension written in PowerShell. It gets the same variables and functions as in Playnite.</summary>
    class Script
    {
        readonly Runspace run; readonly PSModuleInfo module; readonly object gate = new object();
        public Script(string file, string name, IPlayniteAPI api)
        {
            var s = InitialSessionState.CreateDefault(); typeof(InitialSessionState).GetProperty("ExecutionPolicy")?.SetValue(s, Microsoft.PowerShell.ExecutionPolicy.Bypass); s.ThreadOptions = PSThreadOptions.UseCurrentThread; run = RunspaceFactory.CreateRunspace(s); run.ApartmentState = ApartmentState.STA; run.Open(); run.SessionStateProxy.Path.SetLocation(Path.GetDirectoryName(file).Replace("[", "`[").Replace("]", "`]"));
            run.SessionStateProxy.SetVariable("PlayniteApi", api); run.SessionStateProxy.SetVariable("__logger", LogManager.GetLogger(name)); run.SessionStateProxy.SetVariable("CurrentExtensionInstallPath", Path.GetDirectoryName(file)); run.SessionStateProxy.SetVariable("CurrentExtensionDataPath", api.Paths.ExtensionsDataPath);
            module = (PSModuleInfo)Program.OnUi(() => { using (var p = PowerShell.Create()) { p.Runspace = run; return p.AddCommand("Import-Module").AddParameter("Name", file).AddParameter("PassThru").AddParameter("Force").AddParameter("ErrorAction", "Stop").Invoke()[0].BaseObject; } });
        }
        public Collection<PSObject> Call(string f, params object[] args)
        {
            if (!module.ExportedFunctions.ContainsKey(f)) return new Collection<PSObject>();
            return Program.OnUi(() => { lock (gate) using (var p = PowerShell.Create()) { p.Runspace = run; p.AddCommand(f); if (module.ExportedFunctions[f].Parameters.Count > 0) foreach (var a in args) p.AddArgument(a); var r = p.Invoke(); foreach (var e in p.Streams.Error) Program.Say("error", f + ": " + e); Runspace.DefaultRunspace = run; return r; } }); // windows it opened run their handlers on this thread later
        }
        public IEnumerable<Tuple<string, string, Action>> Menu(Game g)
        {
            var games = new List<Game> { g }; var l = g != null ? Call("GetGameMenuItems", new GetGameMenuItemsArgs { Games = games }) : Call("GetMainMenuItems", new GetMainMenuItemsArgs());
            foreach (var o in l) { if (o?.BaseObject is ScriptGameMenuItem i) yield return Tuple.Create<string, string, Action>(i.MenuSection, i.Description, () => Call(i.FunctionName, new ScriptGameMenuItemActionArgs { Games = games, SourceItem = i })); if (o?.BaseObject is ScriptMainMenuItem m) yield return Tuple.Create<string, string, Action>(m.MenuSection, m.Description, () => Call(m.FunctionName, new ScriptMainMenuItemActionArgs { SourceItem = m })); }
        }
    }
}
