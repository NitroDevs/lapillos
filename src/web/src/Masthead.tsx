import { follow, goTo } from "./address";
import { releaseLink } from "./release";
import { Logo } from "./Logo";
import { Menu, type MenuItem } from "./Menu";
import { usePages } from "./pages";
import { signOutHere, useSignedIn } from "./SignIn";

interface Props {
  /** Goes to All journeys, keeping the library's last place where the page knows it. */
  onHome: () => void;
  /** The open journey: its name, to come back to from one of the app's pages, and what can be done with it. */
  journey?: { name: string; items: MenuItem[] };
  /** Called as the journey's menu opens, to look up what its items' notes say. */
  onMenu?: () => void;
  /** Lists the map's keyboard shortcuts, where there is a map. */
  onShortcuts?: () => void;
  /** A line below the menus, such as whose journey this is. */
  note?: string | null;
  /** More lines below it, such as the journey's goal. */
  children?: React.ReactNode;
}

/**
 * The same on every page: the mark and the name, which lead to All journeys, as on most sites, and a Menu of the app's
 * own pages. On a map, what can be done with that journey is in a menu of its own beside it.
 */
export function Masthead({
  onHome,
  journey,
  onMenu,
  onShortcuts,
  note,
  children,
}: Props) {
  const signedIn = useSignedIn();
  const groups = usePages();
  const all: MenuItem[] = [
    { label: "New journey", to: "/", onSelect: () => goTo("/") },
    ...groups.flatMap((g) =>
      g.pages.map(({ page, label }, i) => ({
        label,
        to: `/${page}`,
        onSelect: () => goTo(`/${page}`, journey?.name),
        ...(i === 0 && { heading: g.heading, apart: true }),
      })),
    ),
    ...(onShortcuts
      ? [{ label: "Keyboard shortcuts", onSelect: onShortcuts, apart: true }]
      : []),
    { ...releaseLink(import.meta.env.RELEASE), apart: !onShortcuts },
    ...(signedIn?.status.mode === "links"
      ? [{ label: "Sign out", onSelect: () => void signOutHere() }]
      : []),
  ];
  return (
    // A div, so that styles for the library's list of subjects, a nav, leave it alone.
    <div className="masthead" role="navigation" aria-label="Lapillos">
      {/* The words say where it goes, for those who don't know that, and for screen readers. */}
      <a
        className="brand"
        href="/journeys"
        // A click with a key held opens it elsewhere, as the browser does.
        onClick={(e) => follow(e, onHome)}
        aria-label="Lapillos: all journeys"
        data-tip="All journeys"
      >
        <Logo />
        <strong>Lapillos</strong>
      </a>
      <div className="site-menus">
        {journey && (
          <Menu
            label="Journey"
            className="site-menu"
            items={journey.items}
            onOpen={onMenu}
          />
        )}
        <Menu label="Menu" className="site-menu" items={all} />
      </div>
      {note && <p className="whose-journey">{note}</p>}
      {children}
    </div>
  );
}
