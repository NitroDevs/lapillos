import { useContext, useEffect, useId, useRef, useState } from "react";
import { StoneActionsContext } from "./actions";
import { ConceptError, fetchDocumentText, type JourneyAsset } from "./ai";

/** The server answers from no more than this at a time. */
const MOST = 3;

interface Props {
  journeyId: string;
  conceptId: string;
  /** The journey's PDFs. */
  pdfs: JourneyAsset[];
  /** The ids of those chosen for the question. */
  chosen: string[];
  onChange: (chosen: string[]) => void;
  /** Folded away while the question is answered, to leave room to read. */
  open: boolean;
  onOpen: (open: boolean) => void;
  disabled: boolean;
}

/** What the server said of a PDF once it was chosen. */
type Checked = "checking" | { note: string; again?: boolean } | null;

/** Chooses PDFs kept with the journey to answer a question from, and says whether each can be cited. */
export function PdfChoice({
  journeyId,
  conceptId,
  pdfs,
  chosen,
  onChange,
  open,
  onOpen,
  disabled,
}: Props) {
  const { hasPublicLink } = useContext(StoneActionsContext);
  const [checks, setChecks] = useState<Record<string, Checked>>({});
  const id = useId();
  // The answers come later, when others may have been chosen or let go.
  const now = useRef({ chosen, onChange });
  useEffect(() => {
    now.current = { chosen, onChange };
  });
  if (pdfs.length === 0) return null;

  const here = (a: JourneyAsset) => a.concepts.some((c) => c.id === conceptId);
  const listed = pdfs.toSorted((a, b) => Number(here(b)) - Number(here(a)));
  const say = (pdf: string, check: Checked) =>
    setChecks((c) => ({ ...c, [pdf]: check }));
  const drop = (pdf: string) =>
    now.current.onChange(now.current.chosen.filter((c) => c !== pdf));

  const choose = async (pdf: string) => {
    if (!chosen.includes(pdf) && chosen.length >= MOST) return;
    onChange([...chosen.filter((c) => c !== pdf), pdf]);
    say(pdf, "checking");
    try {
      const text = await fetchDocumentText(journeyId, pdf);
      if (!text.citable) {
        drop(pdf);
        say(pdf, { note: text.message ?? "This PDF can’t be cited." });
      } else if (text.pagesRead < text.pages)
        say(pdf, {
          note: `The first ${text.pagesRead} of ${text.pages} pages can be cited.`,
        });
      else say(pdf, null);
    } catch (e) {
      drop(pdf);
      say(pdf, {
        note: e instanceof ConceptError ? e.message : "Something went wrong.",
        again: true,
      });
    }
  };

  return (
    <>
      {open && (
        <fieldset className="pdf-choice" id={id} disabled={disabled}>
          <legend>Answer from up to {MOST} of this journey’s PDFs</legend>
          <ul>
            {listed.map((a) => {
              const check = checks[a.id];
              const on = chosen.includes(a.id);
              return (
                <li key={a.id}>
                  <label>
                    <input
                      type="checkbox"
                      checked={on}
                      disabled={a.fileMissing || (!on && chosen.length >= MOST)}
                      onChange={(e) => {
                        if (e.target.checked) void choose(a.id);
                        else {
                          drop(a.id);
                          say(a.id, null);
                        }
                      }}
                    />
                    <span>{a.title}</span>
                  </label>
                  {a.fileMissing && (
                    <small>Its file is missing from the server.</small>
                  )}
                  {check === "checking" ? (
                    <small role="status">Checking that it can be read…</small>
                  ) : (
                    check && (
                      <small role="status">
                        {check.note}{" "}
                        {check.again && (
                          <button
                            type="button"
                            className="button inline"
                            disabled={!on && chosen.length >= MOST}
                            onClick={() => void choose(a.id)}
                          >
                            Try again
                          </button>
                        )}
                      </small>
                    )
                  )}
                </li>
              );
            })}
          </ul>
          {hasPublicLink && (
            <small>
              This journey is public, so anyone with its link will see the
              answer, and can download the PDFs it quotes.
            </small>
          )}
        </fieldset>
      )}
      <button
        type="button"
        className="from-pdfs"
        aria-expanded={open}
        aria-controls={id}
        disabled={disabled}
        onClick={() => onOpen(!open)}
      >
        {chosen.length === 0
          ? "Answer from a PDF"
          : chosen.length === 1
            ? "From 1 PDF"
            : `From ${chosen.length} PDFs`}
      </button>
    </>
  );
}
