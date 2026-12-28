import { call } from "./bridge";
/** Interface sounds, synthesised so there are no audio files to ship or license. */
let ctx: AudioContext | null = null;
export const sound = { on: true, volume: 1 };
function tone(freq: number, to: number, len: number, gain: number, type: OscillatorType = "sine", delay = 0) {
  if (!sound.on) return;
  ctx ??= new AudioContext();
  const t = ctx.currentTime + delay, o = ctx.createOscillator(), g = ctx.createGain();
  o.type = type; o.frequency.setValueAtTime(freq, t); o.frequency.exponentialRampToValueAtTime(to, t + len);
  g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(Math.max(0.0001, gain * sound.volume), t + 0.006); g.gain.exponentialRampToValueAtTime(0.0001, t + len);
  o.connect(g).connect(ctx.destination); o.start(t); o.stop(t + len + 0.02);
}
export const sfx = {
  move: () => tone(520, 480, 0.05, 0.035, "triangle"),
  edge: () => tone(150, 110, 0.08, 0.04, "sine"),
  select: () => { tone(620, 660, 0.07, 0.05, "triangle"); tone(930, 990, 0.1, 0.035, "sine", 0.045); },
  back: () => tone(480, 320, 0.09, 0.045, "triangle"),
  tab: () => tone(700, 760, 0.06, 0.035, "sine"),
  launch: () => { [392, 523, 659, 784].forEach((f, i) => tone(f, f * 1.005, 0.32, 0.045, "triangle", i * 0.07)); },
  done: () => { tone(659, 660, 0.14, 0.05, "sine"); tone(988, 990, 0.24, 0.05, "sine", 0.1); },
  bad: () => { tone(220, 200, 0.12, 0.06, "triangle"); tone(174, 160, 0.18, 0.06, "triangle", 0.1); },
};

/** Songs from a folder the player picked, shuffled. Stops whenever something else is in front. */
class Music {
  private a: HTMLAudioElement | null = null; private list: string[] = []; private at = 0; private folder: string | null = null; private hush = false;
  async set(folder: string | null, volume: number) {
    if (this.a) this.a.volume = volume; if (folder === this.folder) return; this.folder = folder; this.a?.pause(); this.a = null; if (!folder) return;
    this.list = (await call<string[]>("music").catch(() => [])).sort(() => Math.random() - 0.5); if (!this.list.length) return;
    this.a = new Audio(); this.a.volume = volume; this.a.addEventListener("ended", () => this.next()); this.a.addEventListener("error", () => { if (this.list.length > 1) { this.list.splice(this.at % this.list.length, 1); this.next(); } }); this.next();
  }
  private next() { if (!this.a) return; this.a.src = this.list[++this.at % this.list.length]; if (!this.hush) this.a.play().catch(() => {}); }
  play() { this.hush = false; this.a?.play().catch(() => {}); }
  pause() { this.hush = true; this.a?.pause(); }
}
export const music = new Music();
