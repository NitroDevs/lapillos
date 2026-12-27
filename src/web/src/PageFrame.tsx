import { useEffect, useRef } from "react";
import { follow, goTo, type PageName } from "./address";
import { Masthead } from "./Masthead";
import { usePages } from "./pages";

/** What is round every page but the map, the library and the start page: the masthead, and the app's pages beside it. */
export function PageFrame({
  title,
  page,
  className,
  onHome,
  children,
}: {
  /** What the browser's tab says. */
  title: string;
  /** Which of the app's pages this is, if one. */
  page?: PageName;
  className: string;
  onHome: () => void;
  children: React.ReactNode;
}) {
  const groups = usePages();
  const all = useRef<HTMLDivElement>(null);
  useEffect(() => {
    document.title = `${title} · Lapillos`;
  }, [title]);
  useEffect(() => {
    all.current?.scrollTo(0, 0);
    all.current?.querySelector("h1")?.focus({ preventScroll: true });
  }, []);

  return (
    <div className="app-page" ref={all}>
      <Masthead onHome={onHome} />
      <nav className="page-list" aria-label="Pages">
        {groups.map((g) => (
          <section key={g.heading}>
            <h2>{g.heading}</h2>
            <ul>
              {g.pages.map((p) => (
                <li key={p.page}>
                  <a
                    href={`/${p.page}`}
                    aria-current={p.page === page ? "page" : undefined}
                    onClick={(e) => follow(e, () => goTo(`/${p.page}`))}
                  >
                    {p.label}
                  </a>
                </li>
              ))}
            </ul>
          </section>
        ))}
      </nav>
      <main className={`page-body ${className}`}>{children}</main>
    </div>
  );
}
