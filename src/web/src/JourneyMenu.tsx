import { useEffect, useId, useRef, useState } from 'react';

interface Props {
  exportUrl: string;
  onModels: () => void;
  onDelete: () => void;
}

/**
 * What can be done with the whole journey, out of the way of the map until it's wanted. Opens below its button, and
 * closes on a choice, on Escape, or on a press anywhere else.
 */
export function JourneyMenu({ exportUrl, onModels, onDelete }: Props) {
  const [open, setOpen] = useState(false);
  const menu = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const id = useId();

  useEffect(() => {
    if (!open) return;
    const onPress = (e: PointerEvent) => {
      if (!menu.current?.contains(e.target as Node)) setOpen(false);
    };
    // Before the map hears it: Escape here closes the menu, and goes no further.
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      e.stopPropagation();
      setOpen(false);
      button.current?.focus();
    };
    document.addEventListener('pointerdown', onPress, true);
    document.addEventListener('keydown', onKey, true);
    return () => {
      document.removeEventListener('pointerdown', onPress, true);
      document.removeEventListener('keydown', onKey, true);
    };
  }, [open]);

  const choose = (action: () => void) => () => {
    setOpen(false);
    action();
  };

  return (
    <div className="journey-menu" ref={menu}>
      <button ref={button} aria-expanded={open} aria-controls={id} onClick={() => setOpen((o) => !o)}>
        Menu
      </button>
      <ul id={id} hidden={!open} aria-label="Journey">
        <li>
          <a
            href={exportUrl}
            download
            title="Download it all, text and sources included, as one JSON file"
            onClick={() => setOpen(false)}
          >
            Export journey
          </a>
        </li>
        <li>
          <button onClick={choose(onModels)}>AI models</button>
        </li>
        <li>
          <button className="danger" onClick={choose(onDelete)}>
            Delete journey
          </button>
        </li>
      </ul>
    </div>
  );
}
