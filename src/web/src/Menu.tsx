import { useEffect, useId, useRef, useState } from "react";
import { follow } from "./address";

/** One choice in a menu: an action, or a file to download. */
export interface MenuItem {
  label: string;
  onSelect?: () => void;
  /** The address of what onSelect goes to in the app, so that it can be opened in a new tab too. */
  to?: string;
  /** A download, in place of an action. */
  download?: string;
  /** A page elsewhere, opened in a new tab, in place of an action. */
  href?: string;
  title?: string;
  /** What to know before choosing it, shown under it. */
  note?: string;
  /** Starts a new group, with a line above it. */
  apart?: boolean;
  /** What that group is called. */
  heading?: string;
  danger?: boolean;
  disabled?: boolean;
}

interface Props {
  /** What its button and its list are called. */
  label: string;
  className: string;
  items: MenuItem[];
  onOpen?: () => void;
  /** What its button shows, when not its label. */
  children?: React.ReactNode;
}

/**
 * Opens below its button. Up, Down, Home and End go between its choices. A choice, Escape, or a press or the focus going
 * anywhere else closes it.
 */
export function Menu({ label, className, items, onOpen, children }: Props) {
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
      if (e.key === "Escape") {
        e.stopPropagation();
        setOpen(false);
        button.current?.focus();
        return;
      }
      if (!menu.current?.contains(e.target as Node)) return;
      const choices = [
        ...menu.current.querySelectorAll<HTMLElement>(
          "ul :is(a, button:not(:disabled))",
        ),
      ];
      const at = choices.indexOf(e.target as HTMLElement);
      const to = {
        ArrowDown: at + 1,
        ArrowUp: at < 0 ? choices.length - 1 : at - 1,
        Home: 0,
        End: choices.length - 1,
      }[e.key];
      if (to === undefined || !choices.length) return;
      e.stopPropagation();
      e.preventDefault();
      choices[(to + choices.length) % choices.length].focus();
    };
    document.addEventListener("pointerdown", onPress, true);
    document.addEventListener("keydown", onKey, true);
    return () => {
      document.removeEventListener("pointerdown", onPress, true);
      document.removeEventListener("keydown", onKey, true);
    };
  }, [open]);

  return (
    <div
      className={className}
      ref={menu}
      onBlur={(e) => {
        const to = e.relatedTarget;
        if (to && !e.currentTarget.contains(to)) setOpen(false);
      }}
    >
      <button
        ref={button}
        className={children ? "icon-button" : undefined}
        aria-expanded={open}
        aria-controls={id}
        aria-label={children ? label : undefined}
        data-tip={children ? label : undefined}
        onClick={() => {
          if (!open) onOpen?.();
          setOpen(!open);
        }}
      >
        {children ?? label}
      </button>
      <ul id={id} className="menu-list" hidden={!open} aria-label={label}>
        {items.map((item) => (
          <li key={item.label} className={item.apart ? "apart" : undefined}>
            {item.heading && <h2>{item.heading}</h2>}
            {item.to ? (
              <a
                href={item.to}
                onClick={(e) => {
                  setOpen(false);
                  follow(e, () => item.onSelect?.());
                }}
              >
                {item.label}
              </a>
            ) : item.href ? (
              <a
                href={item.href}
                target="_blank"
                rel="noopener noreferrer"
                data-tip={item.title}
                onClick={() => setOpen(false)}
              >
                {item.label}
              </a>
            ) : item.download ? (
              <a
                href={item.download}
                download
                data-tip={item.title}
                onClick={() => setOpen(false)}
              >
                {item.label}
              </a>
            ) : (
              <button
                className={item.danger ? "danger" : undefined}
                data-tip={item.title}
                disabled={item.disabled}
                onClick={() => {
                  setOpen(false);
                  // Hidden with the menu, it would drop the focus. What it opens may take it from there.
                  button.current?.focus();
                  item.onSelect?.();
                }}
              >
                {item.label}
              </button>
            )}
            {item.note && <small>{item.note}</small>}
          </li>
        ))}
      </ul>
    </div>
  );
}

/** Three dots, for a menu of what else can be done with one thing. */
export const Dots = () => (
  <svg viewBox="0 0 16 16" aria-hidden="true">
    <circle cx="3" cy="8" r="1.5" />
    <circle cx="8" cy="8" r="1.5" />
    <circle cx="13" cy="8" r="1.5" />
  </svg>
);
