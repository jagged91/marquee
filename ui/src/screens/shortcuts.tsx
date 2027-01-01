import { Glyph, Sheet } from "../components";

/** Everything a keyboard can do. Also opened from Settings. */
const LIST: [string, [string[], string][]][] = [
  ["Getting around", [[["\u2190 \u2191 \u2192 \u2193"], "Move"], [["Enter", "Space"], "Select"], [["Esc", "Backspace"], "Back"], [["Tab", "Shift Tab"], "Next or previous tab"], [["1 \u2013 7"], "Go straight to a tab"], [["Home", "End"], "First or last"], [["Page Up", "Page Down"], "Previous or next letter"]]],
  ["Finding and changing", [[["/", "Ctrl F"], "Search"], [["A \u2013 Z"], "Search by typing"], [["F2"], "Options"], [["F4"], "Filter"], [["F6"], "Installed only, in the library"]]],
  ["Anywhere", [[["F1"], "Quick menu"], [["F8"], "Notifications"], [["F6"], "Media"], [["Ctrl Alt Home"], "Home button, also during a game"], [["?"], "This list"]]],
];
export function Shortcuts({ onClose }: { onClose: () => void }) {
  return <Sheet label="Keyboard shortcuts" side onClose={onClose} hints={[["b", "Close"]]}><h1>Keyboard shortcuts</h1><p class="lead">Everything works with a keyboard too. <Glyph b="b" /> goes back.</p>{LIST.map(([t, l]) => <><h2>{t}</h2>{l.map(([k, what]) => <div class="item shortcut" key={what} data-f tabIndex={-1}><span><b>{what}</b></span><span class="value">{k.map((x) => <span class="glyph pill key" translate={false} key={x}>{x}</span>)}</span></div>)}</>)}</Sheet>;
}
