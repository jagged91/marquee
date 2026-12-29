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
/** A breath of filtered noise, for something sliding. */
function hush(delay: number, len: number, freq: number, gain: number) {
  if (!sound.on) return; ctx ??= new AudioContext(); const t = ctx.currentTime + delay, b = ctx.createBuffer(1, Math.ceil(ctx.sampleRate * len), ctx.sampleRate), d = b.getChannelData(0); for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;
  const s = ctx.createBufferSource(), f = ctx.createBiquadFilter(), g = ctx.createGain(); s.buffer = b; f.type = "bandpass"; f.frequency.setValueAtTime(freq * .6, t); f.frequency.exponentialRampToValueAtTime(freq * 1.8, t + len); g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(gain * sound.volume, t + len * .7); g.gain.exponentialRampToValueAtTime(0.0001, t + len); s.connect(f).connect(g).connect(ctx.destination); s.start(t);
}
export const sfx = {
  move: () => tone(520, 480, 0.05, 0.035, "triangle"),
  edge: () => tone(150, 110, 0.08, 0.04, "sine"),
  select: () => { tone(620, 660, 0.07, 0.05, "triangle"); tone(930, 990, 0.1, 0.035, "sine", 0.045); },
  back: () => tone(480, 320, 0.09, 0.045, "triangle"),
  tab: () => tone(700, 760, 0.06, 0.035, "sine"),
  launch: () => { [392, 523, 659, 784].forEach((f, i) => tone(f, f * 1.005, 0.32, 0.045, "triangle", i * 0.07)); },
  /** The sound of each medium going in. */
  start: (kind: string) => {
    const click = (at: number, f = 170) => { tone(f, f * .4, 0.1, 0.13, "sine", at); tone(1900, 700, 0.025, 0.035, "square", at); }, chord = (at: number, notes: number[], g = 0.04) => notes.forEach((f, i) => tone(f, f * 1.003, 0.7, g, "triangle", at + i * 0.045));
    switch (kind) {
      case "cart": case "card": hush(0, 0.32, 900, 0.03); click(0.52); chord(0.62, [392, 523, 659, 784]); break;
      case "front": hush(0, 0.4, 700, 0.03); click(0.42, 140); click(0.78, 210); chord(0.9, [392, 494, 587, 784]); break;
      case "disc": case "slot": hush(0.05, 0.5, 1500, 0.025); tone(70, 210, 0.95, 0.05, "sawtooth", 0.35); chord(0.72, [261, 392, 494, 659, 988], 0.034); break;
      case "handheld": case "clam": click(0.3, 240); tone(1047, 1047, 0.09, 0.05, "square", 0.72); tone(2093, 2093, 0.5, 0.035, "square", 0.8); break;
      case "tape": click(0.38, 150); for (let i = 0; i < 26; i++) tone(i % 3 ? 1200 : 2400, i % 3 ? 1200 : 2400, 0.024, 0.02, "square", 0.55 + i * 0.024); break;
      case "floppy": hush(0, 0.3, 1100, 0.025); click(0.52, 200); [0.7, 0.8, 0.84, 0.95, 1.05].forEach((x) => tone(110, 90, 0.045, 0.07, "square", x)); break;
      case "coin": tone(1568, 1568, 0.07, 0.05, "square", 0.5); tone(2093, 2093, 0.45, 0.05, "square", 0.57); click(0.46, 300); break;
      case "prompt": tone(880, 880, 0.12, 0.04, "square", 0.05); for (let i = 0; i < 9; i++) tone(1500 + (i * 97) % 300, 900, 0.018, 0.03, "square", 0.3 + i * 0.062); break;
      case "rebuilt": click(0.12, 200); for (let i = 0; i < 16; i++) tone(500 + ((i * 7) % 11) * 110, 700 + i * 60, 0.05, 0.022, "triangle", 0.3 + i * 0.034); chord(0.95, [330, 494, 659, 988]); break;
      default: sfx.launch();
    }
  },
  done: () => { tone(659, 660, 0.14, 0.05, "sine"); tone(988, 990, 0.24, 0.05, "sine", 0.1); },
  bad: () => { tone(220, 200, 0.12, 0.06, "triangle"); tone(174, 160, 0.18, 0.06, "triangle", 0.1); },
};

/** Songs from a folder the player picked, shuffled. Stops whenever something else is in front. */
class Music {
  private a: HTMLAudioElement | null = null; private list: string[] = []; private at = 0; private folder: string | null = null; private hush = false; private other = false;
  async set(folder: string | null, volume: number) {
    if (this.a) this.a.volume = volume; if (folder === this.folder) return; this.folder = folder; this.a?.pause(); this.a = null; if (!folder) return;
    this.list = (await call<string[]>("music").catch(() => [])).sort(() => Math.random() - 0.5); if (!this.list.length) return;
    this.a = new Audio(); this.a.volume = volume; this.a.addEventListener("ended", () => this.next()); this.a.addEventListener("error", () => { if (this.list.length > 1) { this.list.splice(this.at % this.list.length, 1); this.next(); } }); this.next();
  }
  private next() { if (!this.a) return; this.a.src = this.list[++this.at % this.list.length]; if (!this.hush && !this.other) this.a.play().catch(() => {}); }
  play() { this.hush = false; if (!this.other) this.a?.play().catch(() => {}); }
  /** Spotify or anything else playing goes first. */
  yield(yes: boolean) { if (yes === this.other) return; this.other = yes; if (yes) this.a?.pause(); else if (!this.hush) this.a?.play().catch(() => {}); }
  pause() { this.hush = true; this.a?.pause(); }
}
export const music = new Music();
