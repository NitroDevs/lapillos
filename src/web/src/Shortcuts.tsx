import { CloseButton } from "./CloseButton";
import { useEffect, useRef } from "react";

/** Every key the map answers to, in the order a reader would reach for them. */
const MAP_KEYS: [keys: string[], what: string][] = [
  [["←", "→", "↑", "↓"], "Point to the nearest Concept that way"],
  [["Enter"], "Open the Concept pointed to"],
  [["Ctrl", "click"], "Explore a topic for later, without leaving this one"],
  [["Esc"], "Step back: to the open Concept, then the whole map"],
  [["Backspace"], "Back to the Concept read before"],
  [["F"], "Show the whole map"],
  [["B"], "Collapse the branch pointed to, or show it again"],
  [["C"], "Show or hide Cross-links"],
  [["A"], "Show or hide how long ago each Concept was explored"],
  [["T"], "Show the Timeline or the map, once the journey has dates"],
  [["?"], "Show this list"],
];

const READING_KEYS: [keys: string[], what: string][] = [
  [["↑", "↓"], "Scroll the text"],
  [["Esc"], "Leave the question box, back to the text"],
];

const REPLAY_KEYS: [keys: string[], what: string][] = [
  [["←", "→"], "A step back or on"],
  [["Space"], "Play or pause"],
  [["Esc"], "Stop the Replay"],
];

const TIMELINE_KEYS: [keys: string[], what: string][] = [
  [["↑", "↓"], "In the list, choose the Event before or after"],
  [["Home", "End"], "Choose the first or last Event"],
  [["Esc"], "Back to the map"],
];

/** Lists the map's keyboard shortcuts. */
export function Shortcuts({ onClose }: { onClose: () => void }) {
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    dialog.current?.showModal();
  }, []);

  return (
    <dialog
      ref={dialog}
      className="models shortcuts"
      aria-labelledby="shortcuts-title"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
    >
      <header className="dialog-heading">
        <h2 id="shortcuts-title">Keyboard shortcuts</h2>
        <CloseButton onClose={onClose} autoFocus />
      </header>
      <Keys caption="On the map" keys={MAP_KEYS} />
      <Keys caption="While reading" keys={READING_KEYS} />
      <Keys caption="On the Timeline" keys={TIMELINE_KEYS} />
      <Keys caption="During a Replay" keys={REPLAY_KEYS} />
    </dialog>
  );
}

function Keys({
  caption,
  keys,
}: {
  caption: string;
  keys: [keys: string[], what: string][];
}) {
  return (
    <table>
      <caption>{caption}</caption>
      <tbody>
        {keys.map(([k, what]) => (
          <tr key={what}>
            <th scope="row">
              {k.map((key, i) => (
                <span key={key}>
                  {i > 0 && " "}
                  <kbd>{key}</kbd>
                </span>
              ))}
            </th>
            <td>{what}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
