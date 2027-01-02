import { useContext, useEffect, useRef, useState, type RefObject } from "react";
import { StoneActionsContext } from "./actions";
import { useDailyCap } from "./dailyCap";
import { countCharacters } from "./highlights";
import { PinIcon } from "./PinIcon";

/** The server takes no longer highlight than this. */
const LONGEST_HIGHLIGHT = 1000;
/** Longer words are a sentence, not the name or address of a place. */
const LONGEST_PLACE = 100;

/** Words the reader selected in the text, and where in it to offer what can be done with them. */
interface Highlighted {
  section: number;
  words: string;
  start: number;
  left: number;
  top: number;
  /** There is no room below them. */
  above: boolean;
}
/** What the button needs below the words, the fade at the bottom of the text included. */
const ROOM = 100;

/** What is on screen but not in the Markdown: who wrote a Section, citations, notes, and a diagram's controls and viewer. */
const NOT_TEXT =
  ".section-marks, .cite, .note, button, summary, dialog, .save-diagram";

/** A copy of what a range holds, without what is not part of the text. */
function readable(range: Range): DocumentFragment {
  const text = range.cloneContents();
  text.querySelectorAll(NOT_TEXT).forEach((e) => e.remove());
  return text;
}

/** What is selected within one Section of the text, if anything is. */
function highlightIn(body: HTMLElement): Highlighted | null {
  const selection = getSelection();
  if (!selection || selection.isCollapsed || !selection.rangeCount) return null;
  const range = selection.getRangeAt(0).cloneRange();
  const first =
    range.startContainer instanceof Element
      ? range.startContainer
      : range.startContainer.parentElement;
  const section = first?.closest(".text > section");
  if (!section || !body.contains(section) || first!.closest(NOT_TEXT))
    return null;
  // Selecting a whole paragraph often ends at the start of whatever comes after it.
  if (!section.contains(range.endContainer))
    range.setEnd(section, section.childNodes.length);

  const text = readable(range);
  text
    .querySelectorAll("p, h1, h2, h3, h4, li, td, th")
    .forEach((e) => e.append(" "));
  const words = text.textContent
    .replace(/\s+/g, " ")
    .trim()
    .slice(0, LONGEST_HIGHLIGHT);
  const last = [...range.getClientRects()].findLast((r) => r.width > 1);
  if (!/[\p{L}\p{N}]/u.test(words) || !last) return null;
  const frame = body.getBoundingClientRect();
  const before = document.createRange();
  before.setStart(section, 0);
  before.setEnd(range.startContainer, range.startOffset);
  const start = countCharacters(readable(before).textContent);
  const position = [...body.querySelectorAll(":scope > section")].indexOf(
    section,
  );
  const above = last.bottom + ROOM > frame.bottom;
  return {
    section: position,
    words,
    start,
    left: last.left - frame.left,
    top: (above ? last.top : last.bottom) - frame.top + body.scrollTop,
    above,
  };
}

interface HighlightButtonProps {
  conceptId: string;
  body: RefObject<HTMLDivElement | null>;
  /** Something about this Concept is being written already. */
  busy: boolean;
}

/** Appears below text the reader selects, and makes a topic of it. */
export function HighlightButton({
  conceptId,
  body,
  busy,
}: HighlightButtonProps) {
  const actions = useContext(StoneActionsContext);
  const [highlighted, setHighlighted] = useState<Highlighted | null>(null);
  const [state, setState] = useState<"offered" | "naming" | "failed">(
    "offered",
  );
  const naming = useRef(false);

  useEffect(() => {
    let pressed = false;
    let timer = 0;
    // Waits until the reader has finished selecting. A phone may drop the selection as the button is tapped, so the
    // button also outlives it for long enough to be.
    const look = () => {
      clearTimeout(timer);
      timer = setTimeout(() => {
        if (pressed || naming.current) return;
        setState("offered");
        setHighlighted(highlightIn(body.current!));
      }, 150);
    };
    // Only a mouse: a finger selects by holding and by handles, which tell the page nothing of when they let go.
    const press = (e: PointerEvent) => (pressed = e.pointerType === "mouse");
    const release = () => {
      pressed = false;
      look();
    };
    const listening = new AbortController();
    const options = { signal: listening.signal, capture: true };
    document.addEventListener("selectionchange", look, options);
    document.addEventListener("pointerdown", press, options);
    document.addEventListener("pointerup", release, options);
    document.addEventListener("pointercancel", release, options);
    return () => {
      clearTimeout(timer);
      listening.abort();
    };
  }, [body]);

  // What the reader's own agent writes isn't counted against the cap.
  const capped = useDailyCap();
  const isCapped = !!capped && !actions.withAgent;
  if (!highlighted) return null;

  const explore = async (inBackground: boolean) => {
    naming.current = true;
    setState("naming");
    const made = await actions.openHighlight(
      conceptId,
      highlighted.section,
      highlighted,
      inBackground,
    );
    naming.current = false;
    if (!made) return setState("failed");
    getSelection()?.removeAllRanges();
    setHighlighted(null);
  };

  return (
    <div
      className="highlight"
      data-above={highlighted.above || undefined}
      style={
        {
          top: highlighted.top,
          "--at": `${highlighted.left}px`,
        } as React.CSSProperties
      }
      // Pressing a button would otherwise clear the selection.
      onPointerDown={(e) => e.preventDefault()}
      onMouseDown={(e) => e.preventDefault()}
    >
      <button
        disabled={
          busy || state === "naming" || (state === "failed" && isCapped)
        }
        aria-label={
          state === "offered"
            ? `Explore “${highlighted.words}” as its own topic`
            : undefined
        }
        onClick={(e) => void explore(e.ctrlKey || e.metaKey)}
      >
        {state === "naming" ? (
          "Finding its name…"
        ) : state === "failed" ? (
          isCapped ? (
            "That didn't work"
          ) : (
            "That didn't work. Try again"
          )
        ) : (
          <>
            Explore <span>“{highlighted.words}”</span>
          </>
        )}
      </button>
      {state === "offered" && (
        <button
          className="for-later"
          disabled={busy}
          onClick={() => void explore(true)}
        >
          For later
        </button>
      )}
      {state === "offered" && highlighted.words.length <= LONGEST_PLACE && (
        <button
          className="save-place"
          aria-label={`Save “${highlighted.words}” as a place`}
          onClick={() => {
            getSelection()?.removeAllRanges();
            setHighlighted(null);
            actions.addPlace(conceptId, highlighted.words);
          }}
        >
          <PinIcon />
          <span>Save place</span>
        </button>
      )}
    </div>
  );
}

/** Words highlighted before, which lead to the topic they became. Not a button, as that would not wrap with the text. */
export function HighlightLink({
  topicId,
  name,
  children,
}: {
  topicId: string;
  name: string;
  children: React.ReactNode;
}) {
  const actions = useContext(StoneActionsContext);
  return (
    <mark
      role="link"
      tabIndex={0}
      data-tip={`Go to ${name}`}
      // Edge and Chrome start no selection on something a press gives the focus to. The keyboard can still reach it.
      onMouseDown={(e) => {
        const mark = e.currentTarget;
        mark.removeAttribute("tabindex");
        setTimeout(() => (mark.tabIndex = 0));
      }}
      onClick={() => {
        // Letting go after selecting some of these words is not a click on them.
        if (getSelection()?.isCollapsed) actions.open(topicId);
      }}
      onKeyDown={(e) => {
        if (e.key === "Enter") actions.open(topicId);
      }}
    >
      {children}
    </mark>
  );
}
