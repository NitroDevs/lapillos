import { useEffect, useId, useRef, useState } from "react";

interface Props {
  /** What is drawn differently on the map by choice, which its button says and marks. */
  on: string[];
  /** Called once a checkbox in it changes, as what it changes is on the map. */
  onSwitch: () => void;
  /** The toolbar's buttons and checkboxes. */
  children: React.ReactNode;
}

/**
 * What a small screen's toolbar has no room for, behind one button. It opens above the toolbar, and closes with a
 * choice, Escape, or a press or the focus going anywhere else.
 */
export function MapOptions({ on, onSwitch, children }: Props) {
  const [open, setOpen] = useState(false);
  const all = useRef<HTMLDivElement>(null);
  const button = useRef<HTMLButtonElement>(null);
  const id = useId();

  useEffect(() => {
    if (!open) return;
    const onPress = (e: PointerEvent) => {
      if (!all.current?.contains(e.target as Node)) setOpen(false);
    };
    // Before the map hears it: Escape here closes the options, and goes no further.
    const onKey = (e: KeyboardEvent) => {
      // Nor do the arrows point at another stone from here.
      if (e.key.startsWith("Arrow") && all.current?.contains(e.target as Node))
        e.stopPropagation();
      if (e.key !== "Escape") return;
      e.stopPropagation();
      setOpen(false);
      button.current?.focus();
    };
    document.addEventListener("pointerdown", onPress, true);
    document.addEventListener("keydown", onKey, true);
    return () => {
      document.removeEventListener("pointerdown", onPress, true);
      document.removeEventListener("keydown", onKey, true);
    };
  }, [open]);

  /** What was chosen is hidden with the rest, and would drop the focus. What it opens may take it from there. */
  const close = () => {
    setOpen(false);
    button.current?.focus();
  };
  return (
    <div
      className="map-options"
      ref={all}
      onBlur={(e) => {
        const to = e.relatedTarget;
        if (to && !e.currentTarget.contains(to)) setOpen(false);
      }}
    >
      <button
        ref={button}
        aria-label={
          on.length ? `Map options, with ${on.join(" and ")} on` : "Map options"
        }
        aria-expanded={open}
        aria-controls={id}
        data-on={on.length > 0 || undefined}
        onClick={() => setOpen(!open)}
      >
        <svg viewBox="0 0 20 20" aria-hidden="true">
          <path d="M2 6h8M16 6h2M2 14h2M10 14h8" />
          <circle cx="13" cy="6" r="2.6" />
          <circle cx="7" cy="14" r="2.6" />
        </svg>
      </button>
      <div
        id={id}
        role="group"
        aria-label="Map options"
        hidden={!open}
        onClick={(e) => {
          if ((e.target as Element).closest("button")) close();
        }}
        onChange={() => {
          close();
          onSwitch();
        }}
      >
        {children}
      </div>
    </div>
  );
}
