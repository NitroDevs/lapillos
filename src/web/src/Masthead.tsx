import { PersonOverview } from "./PersonOverview";
import { releaseLink } from "./release";
import { useEffect, useId, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { DatabaseBackup } from "./DatabaseBackup";
import { Logo } from "./Logo";
import { People } from "./People";
import { signOutHere, useIsAdmin, useSignedIn, You } from "./SignIn";

/** One choice in the Menu: an action, or a file to download. */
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
  /** Offered to admins only, as the server refuses it to readers. */
  adminOnly?: boolean;
}

interface Props {
  /** Goes to All journeys, keeping the library's last place where the page knows it. */
  onHome: () => void;
  items: MenuItem[];
  /** Called as the Menu opens, to look up what its items' notes say. */
  onMenu?: () => void;
  /** A line below the Menu, such as whose journey this is. */
  note?: string | null;
  /** More lines below it, such as the journey's goal. */
  children?: React.ReactNode;
}

/**
 * The same on every page: the mark and the name, which lead to All journeys, as on most sites, and a Menu of what can
 * be done from here.
 */
export function Masthead({ onHome, items, onMenu, note, children }: Props) {
  const signedIn = useSignedIn();
  const isAdmin = useIsAdmin();
  const [personOverview, setPersonOverview] = useState(false);
  const [showingYou, setShowingYou] = useState(false);
  const [showingPeople, setShowingPeople] = useState(false);
  const [showingBackup, setShowingBackup] = useState(false);
  // With no sign-in, everyone is the owner: there is nobody to invite.
  const people = isAdmin && signedIn && signedIn.status.mode !== "none";
  const all: MenuItem[] = [
    ...items.filter((item) => isAdmin || !item.adminOnly),
    ...(signedIn
      ? [{ label: "Overview", onSelect: () => setPersonOverview(true) }]
      : []),
    ...(people
      ? [{ label: "People", onSelect: () => setShowingPeople(true) }]
      : []),
    // With no sign-in, the one owner is the admin, and has the database to keep too.
    ...(isAdmin && signedIn
      ? [
          {
            label: "Database backup",
            onSelect: () => setShowingBackup(true),
          },
        ]
      : []),
    ...(signedIn
      ? [{ label: "You", onSelect: () => setShowingYou(true) }]
      : []),
    ...(signedIn?.status.mode === "links"
      ? [{ label: "Sign out", onSelect: () => void signOutHere() }]
      : []),
    releaseLink(import.meta.env.RELEASE),
  ];
  return (
    // A div, so that styles for the library's list of subjects, a nav, leave it alone.
    <div className="masthead" role="navigation" aria-label="Lapillos">
      {/* The words say where it goes, for those who don't know that, and for screen readers. */}
      <a
        className="brand"
        href="/journeys"
        onClick={(e) => {
          // A click with a key held opens it elsewhere, as the browser does.
          if (e.ctrlKey || e.metaKey || e.shiftKey) return;
          e.preventDefault();
          onHome();
        }}
        aria-label="Lapillos: all journeys"
        title="All journeys"
      >
        <Logo />
        <strong>Lapillos</strong>
      </a>
      <Menu items={all} onOpen={onMenu} />
      {note && <p className="whose-journey">{note}</p>}
      {children}
      {/* Outside the masthead, whose styles aren't meant for a dialog. */}
      {personOverview &&
        createPortal(
          <PersonOverview onClose={() => setPersonOverview(false)} />,
          document.body,
        )}
      {showingYou &&
        createPortal(
          <You onClose={() => setShowingYou(false)} />,
          document.body,
        )}
      {showingPeople &&
        createPortal(
          <People onClose={() => setShowingPeople(false)} />,
          document.body,
        )}
      {showingBackup &&
        createPortal(
          <DatabaseBackup onClose={() => setShowingBackup(false)} />,
          document.body,
        )}
    </div>
  );
}

/** Opens below its button, and closes on a choice, on Escape, or on a press anywhere else. */
function Menu({ items, onOpen }: { items: MenuItem[]; onOpen?: () => void }) {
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
    <div className="site-menu" ref={menu}>
      <button
        ref={button}
        aria-expanded={open}
        aria-controls={id}
        onClick={() => {
          if (!open) onOpen?.();
          setOpen(!open);
        }}
      >
        Menu
      </button>
      <ul id={id} hidden={!open} aria-label="Menu">
        {items.map((item) => (
          <li key={item.label}>
            {item.href ? (
              <a
                href={item.href}
                target="_blank"
                rel="noopener noreferrer"
                title={item.title}
                onClick={() => setOpen(false)}
              >
                {item.label}
              </a>
            ) : item.download ? (
              <a
                href={item.download}
                download
                title={item.title}
                onClick={() => setOpen(false)}
              >
                {item.label}
              </a>
            ) : (
              <button
                className={item.danger ? "danger" : undefined}
                title={item.title}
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
