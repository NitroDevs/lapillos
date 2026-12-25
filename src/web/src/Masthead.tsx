import { PersonOverview } from "./PersonOverview";
import { releaseLink } from "./release";
import { useState } from "react";
import { createPortal } from "react-dom";
import { DatabaseBackup } from "./DatabaseBackup";
import { Logo } from "./Logo";
import { Menu, type MenuItem } from "./Menu";
import { People } from "./People";
import { signOutHere, useIsAdmin, useSignedIn, You } from "./SignIn";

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
        data-tip="All journeys"
      >
        <Logo />
        <strong>Lapillos</strong>
      </a>
      <Menu label="Menu" className="site-menu" items={all} onOpen={onMenu} />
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
