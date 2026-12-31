import { useEffect, useState } from "preact/hooks";
import { call, on } from "../bridge";
import { Bulbs, Item, Pick, PickPath, Sheet, Toggle, Write } from "../components";
import { fail } from "../state";

interface Ftp { on: boolean; running: boolean; error?: string | null; port: number; user: string; password?: string | null; access: "read" | "add" | "full"; folders: { name: string; path: string }[]; addresses: string[]; connected: number }

/** Things most people don't need. Each is off until it's turned on, and does nothing until then. */
export function Extras() {
  const [f, setF] = useState<Ftp | null>(null), [sheet, setSheet] = useState<"" | "port" | "user" | "password" | "folder">(""), [gone, setGone] = useState<{ name: string; path: string } | null>(null);
  useEffect(() => { const load = () => { call<Ftp>("ftp").then(setF).catch(fail); }; load(); return on("ftp", load); }, []);
  const set = (p: Record<string, unknown>) => call<Ftp>("ftp.set", p).then(setF).catch(fail), close = () => setSheet(""); if (!f) return <Bulbs />;
  return <><h2>File transfer</h2><p class="lead">Send games to this PC from a phone, a console or another computer, the way you would to a modded console. Files that land in your game folders join the library by themselves.</p>
    <Toggle title="FTP server" note="Runs while Universal is open, and only answers devices on your home network" on={f.on} set={(v) => set({ on: v })} />
    {f.on && f.error && <p class="needs bad">{f.error}</p>}
    {f.on && <><h2>Connect with</h2><dl class="login" translate={false}><dt translate={undefined}>Address</dt><dd>{f.addresses.length ? f.addresses.map((a) => <span key={a}>{`ftp://${a}:${f.port}`}</span>) : "-"}</dd><dt translate={undefined}>User name</dt><dd>{f.user}</dd><dt translate={undefined}>Password</dt><dd>{f.password}</dd><dt translate={undefined}>Connected now</dt><dd>{f.connected}</dd></dl>
      <p class="lead">Windows may ask whether Universal can use the network. Allow private networks. Use explicit TLS if your FTP app offers it, since plain FTP sends the password unencrypted.</p>
      <h2>Shared folders</h2>{f.folders.map((x) => <Item key={x.path} title={<span translate={false}>{x.name}</span>} note={<span translate={false}>{x.path}</span>} value="Remove" onClick={() => setGone(x)} />)}<Item title="Add a folder" onClick={() => setSheet("folder")} />
      <h2>Server settings</h2><Pick title="Access" note="What a connected device can do" value={f.access} options={[["read", "Download only"], ["add", "Download and add new files"], ["full", "Full control: replace, rename and delete"]]} set={(access) => { set({ access }); }} />
      <Item title="User name" value={<span translate={false}>{f.user}</span>} onClick={() => setSheet("user")} /><Item title="Password" value={<span translate={false}>{f.password}</span>} onClick={() => setSheet("password")} /><Item title="Make a new password" onClick={() => set({ password: "" })} /><Item title="Port" value={f.port} onClick={() => setSheet("port")} /></>}
    {sheet === "user" && <Write title="User name" value={f.user} placeholder="User name" onSave={(user) => { set({ user }); }} onClose={close} />}
    {sheet === "password" && <Write title="Password" lead="At least 6 characters. Leave it empty for a new random one." value={f.password ?? ""} placeholder="Password" onSave={(password) => { set({ password }); }} onClose={close} />}
    {sheet === "port" && <Write title="Port" lead="Consoles usually use 2121 or 5000. The usual one for computers is 21." value={String(f.port)} placeholder="2121" onSave={(t) => { set({ port: Math.round(Number(t)) || 0 }); }} onClose={close} />}
    {sheet === "folder" && <PickPath title="Choose a folder" folder onPick={(p) => { set({ folders: [...f.folders.map((x) => x.path), p] }); }} onClose={close} />}
    {gone && <Sheet label="Shared folder" onClose={() => setGone(null)}><h1 translate={false}>{gone.name}</h1><p class="lead">Devices won't see it anymore. The folder itself isn't touched.</p><Item auto title="Stop sharing" onClick={() => { set({ folders: f.folders.filter((x) => x !== gone && x.path !== gone.path).map((x) => x.path) }); setGone(null); }} /><Item title="Not now" onClick={() => setGone(null)} /></Sheet>}</>;
}
