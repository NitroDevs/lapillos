import { useEffect, useState } from "react";
import { ConceptError, fetchPublicJourney, type JourneyView } from "./ai";
import { Canvas } from "./Canvas";
import { StillGround } from "./Ground";
import { Logo } from "./Logo";
import { cameFromList, PUBLIC_LIST } from "./PublicList";

/** The token in a public link's address, `/p/{token}`, or null on any other page. */
export const publicTokenIn = (where: { pathname: string }) =>
  /^\/p\/([\w-]+)\/?$/.exec(where.pathname)?.[1] ?? null;

/**
 * A journey anyone can read through its public link, with no sign-in: the map and the text, read only, from the public
 * routes. Nothing here can explore, ask, or write, and nothing of the People who read it is shown or kept.
 */
export function PublicPage({ token }: { token: string }) {
  const [journey, setJourney] = useState<JourneyView | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [fromList] = useState(cameFromList);

  useEffect(() => {
    fetchPublicJourney(token).then(
      (view) => {
        document.title = `${view.name} · Lapillos`;
        setJourney({
          id: token,
          rootId: view.rootId,
          lastReadId: null,
          useWikipedia: view.sources.includes("wikipedia"),
          // Nothing is new to someone reading through a link, so nothing is marked as ready to read.
          concepts: view.concepts.map((c) => ({ ...c, opened: true })),
          crossLinks: view.crossLinks,
          access: "read",
          publicToken: token,
          goal: view.goal ?? null,
        });
      },
      (e) => {
        document.title = "Lapillos";
        setProblem(
          e instanceof ConceptError ? e.message : "Something went wrong.",
        );
      },
    );
  }, [token]);

  if (journey)
    return (
      <Canvas
        saved={journey}
        fromList={fromList}
        onLeave={none}
        onDeleted={none}
      />
    );
  return (
    <main className="start public-problem">
      <StillGround />
      {problem && (
        <section role="alert">
          <Logo size={40} />
          <h1>This journey can’t be shown</h1>
          {/* In the server's words, which say whether the link is unknown or to wait a moment. */}
          <p>{problem}</p>
          {fromList && (
            <a className="link" href={PUBLIC_LIST}>
              Public journeys
            </a>
          )}
        </section>
      )}
    </main>
  );
}

const none = () => {};
