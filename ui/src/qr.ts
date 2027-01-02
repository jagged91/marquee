/** Draws a QR code for a short address: bytes, medium error correction, versions 1 to 6. That's up to 106 characters. */
const KINDS: [number, number, number][] = [[10, 1, 16], [16, 1, 28], [26, 1, 44], [18, 2, 32], [24, 2, 43], [16, 4, 27]]; // check bytes, blocks and data bytes in each
const EXP: number[] = [], LOG: number[] = []; for (let i = 0, x = 1; i < 255; i++) { EXP[i] = x; LOG[x] = i; x = x & 128 ? (x << 1) ^ 285 : x << 1; }
const times = (a: number, b: number) => (a && b ? EXP[(LOG[a] + LOG[b]) % 255] : 0);

/** What's left after dividing by the code's polynomial, which is how a reader notices and repairs damage. */
function check(data: number[], n: number) {
  let g = [1]; for (let i = 0; i < n; i++) { const next = new Array(g.length + 1).fill(0); g.forEach((c, j) => { next[j] ^= c; next[j + 1] ^= times(c, EXP[i]); }); g = next; }
  const r = [...data, ...new Array(n).fill(0)]; for (let i = 0; i < data.length; i++) { const f = r[i]; if (f) g.forEach((c, j) => { r[i + j] ^= times(c, f); }); } return r.slice(data.length);
}
const MASKS: ((y: number, x: number) => boolean)[] = [(y, x) => (y + x) % 2 === 0, (y) => y % 2 === 0, (_, x) => x % 3 === 0, (y, x) => (y + x) % 3 === 0, (y, x) => ((y >> 1) + Math.floor(x / 3)) % 2 === 0, (y, x) => ((y * x) % 2) + ((y * x) % 3) === 0, (y, x) => (((y * x) % 2) + ((y * x) % 3)) % 2 === 0, (y, x) => (((y + x) % 2) + ((y * x) % 3)) % 2 === 0];

/** How hard a pattern is to read. The mask with the lowest score wins. */
function score(m: boolean[][]) {
  const n = m.length; let s = 0, dark = 0;
  for (const turned of [false, true]) for (let a = 0; a < n; a++) {
    const line = Array.from({ length: n }, (_, b) => (turned ? m[b][a] : m[a][b])); let run = 1;
    for (let b = 1; b <= n; b++) if (b < n && line[b] === line[b - 1]) run++; else { if (run >= 5) s += run - 2; run = 1; }
    const t = line.map((v) => (v ? "1" : "0")).join(""); for (const p of ["10111010000", "00001011101"]) for (let i = t.indexOf(p); i >= 0; i = t.indexOf(p, i + 1)) s += 40;
  }
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) { if (m[y][x]) dark++; if (y && x && m[y][x] === m[y - 1][x] && m[y][x] === m[y][x - 1] && m[y][x] === m[y - 1][x - 1]) s += 3; }
  return s + Math.floor(Math.abs((dark * 100) / (n * n) - 50) / 5) * 10;
}

/** The squares, row by row. True is dark. A mask is only given when comparing with another drawer. */
export function qr(text: string, only?: number): boolean[][] {
  const bytes = [...new TextEncoder().encode(text)], v = KINDS.findIndex(([, b, d]) => b * d - 2 >= bytes.length); if (v < 0) throw new Error("That address is too long for a code.");
  const [ec, blocks, each] = KINDS[v], n = 21 + v * 4, room = blocks * each; let bits = "0100" + bytes.length.toString(2).padStart(8, "0") + bytes.map((b) => b.toString(2).padStart(8, "0")).join("") + "0000";
  const data: number[] = []; for (bits = bits.padEnd(Math.ceil(bits.length / 8) * 8, "0"); bits; bits = bits.slice(8)) data.push(parseInt(bits.slice(0, 8), 2)); for (let i = 0; data.length < room; i++) data.push(i % 2 ? 17 : 236);
  const parts = Array.from({ length: blocks }, (_, i) => data.slice(i * each, (i + 1) * each)), checks = parts.map((p) => check(p, ec)), all: number[] = [];
  for (let i = 0; i < each; i++) for (const p of parts) all.push(p[i]); for (let i = 0; i < ec; i++) for (const c of checks) all.push(c[i]);
  const m = Array.from({ length: n }, () => new Array<boolean>(n).fill(false)), fixed = Array.from({ length: n }, () => new Array<boolean>(n).fill(false)), put = (y: number, x: number, on: boolean) => { if (y >= 0 && x >= 0 && y < n && x < n) { m[y][x] = on; fixed[y][x] = true; } };
  for (let i = 0; i < n; i++) { put(6, i, i % 2 === 0); put(i, 6, i % 2 === 0); }
  if (v) for (let y = -2; y <= 2; y++) for (let x = -2; x <= 2; x++) put(n - 7 + y, n - 7 + x, Math.max(Math.abs(y), Math.abs(x)) !== 1);
  for (const [cy, cx] of [[3, 3], [3, n - 4], [n - 4, 3]]) for (let y = -4; y <= 4; y++) for (let x = -4; x <= 4; x++) { const d = Math.max(Math.abs(y), Math.abs(x)); put(cy + y, cx + x, d !== 2 && d !== 4); }
  const label = (mask: number) => {
    let r = mask << 10; for (let i = 14; i >= 10; i--) if ((r >> i) & 1) r ^= 0x537 << (i - 10); const f = ((mask << 10) | r) ^ 0x5412, bit = (i: number) => ((f >> i) & 1) === 1; // medium correction is 00
    for (let i = 0; i < 15; i++) { put(i < 6 ? i : i < 8 ? i + 1 : n - 15 + i, 8, bit(i)); put(8, i < 8 ? n - 1 - i : i < 9 ? 7 : 14 - i, bit(i)); } put(n - 8, 8, true);
  };
  label(0); let k = 0;
  for (let right = n - 1, up = true; right > 0; right -= 2, up = !up) { if (right === 6) right--; for (let i = 0; i < n; i++) for (const x of [right, right - 1]) { const y = up ? n - 1 - i : i; if (!fixed[y][x]) { m[y][x] = k < all.length * 8 && ((all[k >> 3] >> (7 - (k & 7))) & 1) === 1; k++; } } }
  const plain = m.map((r) => [...r]), turn = (mask: number) => { for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) if (!fixed[y][x]) m[y][x] = plain[y][x] !== MASKS[mask](y, x); label(mask); };
  let best = only ?? 0; if (only === undefined) { let low = Infinity; for (let i = 0; i < 8; i++) { turn(i); const s = score(m); if (s < low) { low = s; best = i; } } } turn(best); return m;
}
