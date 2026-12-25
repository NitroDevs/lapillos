import { useEffect, useId, useRef, useState } from "react";

/** One choice in a menu: an action, or a file to download. */
export interface MenuItem {
  label: string;
  onSelect?: () => void;
  /** A download, in place of an action. */
  download?: string;
  /** A page elsewhere, opened in a new tab, in place of an action. */
  href?: string;
  title?: string;
  /** What to know before choosing it, shown under it. */
  note?: string;
  danger?: boolean;
  disabled?: boolean;
  /** Offered to admins only, as the server refuses it to readers. */
  adminOnly?: boolean;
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

/** Opens below its button, and closes on a choice, on Escape, or on a press anywhere else. */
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

  return (
    <div className={className} ref={menu}>
      <button
        ref={button}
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
          <li key={item.label}>
            {item.href ? (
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
