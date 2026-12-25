import { useContext, useState } from "react";
import { StoneActionsContext } from "./actions";
import { ConceptError, type LinkedPage } from "./ai";
import { pageLink } from "./citations";

/** The web pages readers added to a Concept, which whatever is written here draws on. */
export function LinkedPages({
  conceptId,
  pages,
}: {
  conceptId: string;
  pages: LinkedPage[];
}) {
  const { canEdit, removePage } = useContext(StoneActionsContext);
  const [removing, setRemoving] = useState<number | null>(null);
  const [problem, setProblem] = useState("");
  const remove = async (id: number) => {
    setRemoving(id);
    setProblem("");
    try {
      await removePage(conceptId, id);
    } catch (e) {
      setProblem(
        e instanceof ConceptError ? e.message : "That couldn't be removed.",
      );
    } finally {
      setRemoving(null);
    }
  };
  return (
    <section className="linked-pages" aria-label="Pages added">
      <h2>Pages added</h2>
      <ul>
        {pages.map((p) => {
          const link = pageLink(p.url);
          return (
            <li key={p.id}>
              {link ? (
                <a href={link} target="_blank" rel="noopener noreferrer">
                  <cite>{p.title}</cite>
                </a>
              ) : (
                <cite>{p.title}</cite>
              )}{" "}
              <span>{new URL(p.url).host}</span>
              {canEdit && (
                <button
                  className="button inline"
                  disabled={removing !== null}
                  aria-label={`Remove ${p.title}`}
                  onClick={() => void remove(p.id)}
                >
                  Remove
                </button>
              )}
            </li>
          );
        })}
      </ul>
      <small>
        Questions, Tell me more and Write afresh read these. The text there now
        doesn’t change.
      </small>
      {problem && <p role="alert">{problem}</p>}
    </section>
  );
}
