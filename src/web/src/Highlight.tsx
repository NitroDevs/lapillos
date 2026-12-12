import { useContext, useEffect, useRef, useState, type RefObject } from 'react';
import { StoneActionsContext } from './actions';

/** The server takes no longer highlight than this. */
const LONGEST_HIGHLIGHT = 1000;

/** Words the reader selected in the text, and where in it to offer what can be done with them. */
interface Highlighted {
  words: string;
  left: number;
  top: number;
  /** There is no room below them. */
  above: boolean;
}
/** What the button needs below the words, the fade at the bottom of the text included. */
const ROOM = 100;

/** What is selected within one Section of the text, if anything is. */
function highlightIn(body: HTMLElement): Highlighted | null {
  const selection = getSelection();
  if (!selection || selection.isCollapsed || !selection.rangeCount) return null;
  const range = selection.getRangeAt(0).cloneRange();
  const start = range.startContainer instanceof Element ? range.startContainer : range.startContainer.parentElement;
  const section = start?.closest('.text > section');
  if (!section || !body.contains(section) || start!.closest('.note, button')) return null;
  // Selecting a whole paragraph often ends at the start of whatever comes after it.
  if (!section.contains(range.endContainer)) range.setEnd(section, section.childNodes.length);

  const text = range.cloneContents();
  text.querySelectorAll('.cite, .note, button').forEach((e) => e.remove());
  text.querySelectorAll('p, h1, h2, h3, h4, li, td, th').forEach((e) => e.append(' '));
  const words = text.textContent!.replace(/\s+/g, ' ').trim().slice(0, LONGEST_HIGHLIGHT);
  const last = [...range.getClientRects()].findLast((r) => r.width > 1);
  if (!/[\p{L}\p{N}]/u.test(words) || !last) return null;
  const frame = body.getBoundingClientRect();
  const above = last.bottom + ROOM > frame.bottom;
  return { words, left: last.left - frame.left, top: (above ? last.top : last.bottom) - frame.top + body.scrollTop, above };
}

interface HighlightButtonProps {
  conceptId: string;
  body: RefObject<HTMLDivElement | null>;
  /** Something about this Concept is being written already. */
  busy: boolean;
}

/** Appears below text the reader selects, and makes a topic of it. */
export function HighlightButton({ conceptId, body, busy }: HighlightButtonProps) {
  const actions = useContext(StoneActionsContext);
  const [highlighted, setHighlighted] = useState<Highlighted | null>(null);
  const [state, setState] = useState<'offered' | 'naming' | 'failed'>('offered');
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
        setState('offered');
        setHighlighted(highlightIn(body.current!));
      }, 150);
    };
    // Only a mouse: a finger selects by holding and by handles, which tell the page nothing of when they let go.
    const press = (e: PointerEvent) => (pressed = e.pointerType === 'mouse');
    const release = () => {
      pressed = false;
      look();
    };
    const listening = new AbortController();
    const options = { signal: listening.signal, capture: true };
    document.addEventListener('selectionchange', look, options);
    document.addEventListener('pointerdown', press, options);
    document.addEventListener('pointerup', release, options);
    document.addEventListener('pointercancel', release, options);
    return () => {
      clearTimeout(timer);
      listening.abort();
    };
  }, [body]);

  if (!highlighted) return null;

  const explore = async (inBackground: boolean) => {
    naming.current = true;
    setState('naming');
    const made = await actions.openHighlight(conceptId, highlighted.words, inBackground);
    naming.current = false;
    if (!made) return setState('failed');
    getSelection()?.removeAllRanges();
    setHighlighted(null);
  };

  return (
    <button
      className="highlight"
      data-above={highlighted.above || undefined}
      style={{ top: highlighted.top, '--at': `${highlighted.left}px` } as React.CSSProperties}
      disabled={busy || state === 'naming'}
      aria-label={state === 'offered' ? `Explore “${highlighted.words}” as its own topic` : undefined}
      // Pressing a button would otherwise clear the selection.
      onPointerDown={(e) => e.preventDefault()}
      onMouseDown={(e) => e.preventDefault()}
      onClick={(e) => void explore(e.ctrlKey || e.metaKey)}
    >
      {state === 'naming' ? 'Finding its name…' : state === 'failed' ? "That didn't work. Try again" : (
        <>
          Explore <span>“{highlighted.words}”</span>
        </>
      )}
    </button>
  );
}
