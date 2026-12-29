import {
  useContext,
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
} from "react";
import { StoneActionsContext } from "./actions";
import type { PassageView, Visibility } from "./ai";
import {
  closestPart,
  isFromPdf,
  isFromZotero,
  lastSentence,
  linkOf,
  openLabel,
  readableUrl,
  recordOf,
  safeLink,
  sourceIdOf,
  wordsFor,
  type CitedArticle,
} from "./citations";
import { prefersReducedMotion } from "./motion";

/** Which citation's note is open, and where it was pressed, in the Section's own pixels. */
export interface Noted {
  number: number;
  /** The sentence that cites the Passage. */
  citing: string;
  top: number;
  left: number;
  button: HTMLElement;
}

/** In place of the text of a Passage from the owner's own Sources, which a public link leaves out. */
const KEPT_BACK =
  "Its text is kept back, as it comes from the owner's own library.";

const keptBack = (passage: PassageView) =>
  isFromPdf(passage)
    ? "Its text is kept back, as it comes from a PDF kept with this journey."
    : KEPT_BACK;

const CloseIcon = () => (
  <svg viewBox="0 0 16 16" aria-hidden="true">
    <path d="M3.5 3.5l9 9m0-9l-9 9" />
  </svg>
);

/** Said of text that isn't the item's own words, so that nobody quotes it as such. */
const PARAPHRASED = "In an agent’s words, not an excerpt:";

const isRecord = (passage: PassageView) => passage.presentation === "Record";

/** A Record's lines as a small table, its Summary as text below, as a Plex film or album is drawn. */
function RecordBody({ text }: { text: string }) {
  const { rows, summary } = recordOf(text);
  return (
    <div className="record">
      {rows.length > 0 && (
        <table>
          <tbody>
            {rows.map(([label, value], i) => (
              <tr key={i}>
                <th scope="row">{label}</th>
                <td>{value}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {summary && <p>{summary}</p>}
    </div>
  );
}

const partOf = (passage: PassageView) =>
  isRecord(passage) || isFromPdf(passage)
    ? (passage.heading ?? "")
    : isFromZotero(passage)
      ? (passage.heading ?? "Abstract")
      : passage.heading
        ? `“${passage.heading}”`
        : "Introduction";

/** How a citation's button is read aloud. */
export const passageLabel = (passage: PassageView | undefined, shown: number) =>
  `${!passage ? "Wikipedia" : isFromZotero(passage) ? "Zotero" : wordsFor(sourceIdOf(passage)).subject} passage ${shown}`;

interface NoteProps {
  id: string;
  noted: Noted;
  shownNumber: number;
  passage: PassageView;
  onClose: () => void;
  onReadWhole: (number: number) => void;
  /** Marks the Passage personal or public, for the journey's owner. Answers what went wrong, or null. */
  onVisibility?: (visibility: Visibility) => Promise<string | null>;
}

/** A short look at what a sentence rests on, right below it, so that the sentence stays in view. */
export function CitationNote({
  id,
  noted,
  shownNumber,
  passage,
  onClose,
  onReadWhole,
  onVisibility,
}: NoteProps) {
  const { journeyId } = useContext(StoneActionsContext);
  const note = useRef<HTMLElement>(null);
  const [marking, setMarking] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  const personal = passage.visibility === "personal";
  // A Passage from the owner's own library is personal whatever it is marked.
  const ownLibrary = isFromZotero(passage);
  const excerpt = closestPart(passage.text, noted.citing);
  const link = linkOf(passage, journeyId);

  useLayoutEffect(() => {
    const body = note.current!.closest<HTMLElement>(".text")!;
    const below = within(body, note.current!).bottom + 34 - body.clientHeight;
    if (below > 0) body.scrollBy({ top: below, behavior: behavior() });
    // Only as it opens: finding its place again, once the text has changed, leaves the reader where they are.
  }, [noted.number, noted.citing]);

  useEffect(() => {
    const onPress = (e: PointerEvent) => {
      const at = e.target as Node;
      if (!note.current?.contains(at) && !noted.button.contains(at)) onClose();
    };
    // Before the map hears it: Escape there leaves the text.
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== "Escape") return;
      // Another tab of the card is showing, and Escape is for that.
      if (note.current?.closest("[hidden]")) return;
      e.stopPropagation();
      onClose();
      noted.button.focus({ preventScroll: true });
    };
    document.addEventListener("pointerdown", onPress, true);
    document.addEventListener("keydown", onKey, true);
    return () => {
      document.removeEventListener("pointerdown", onPress, true);
      document.removeEventListener("keydown", onKey, true);
    };
  }, [noted, onClose]);

  return (
    <aside
      ref={note}
      className="note"
      id={id}
      aria-label={passageLabel(passage, shownNumber)}
      style={
        { top: noted.top, "--at": `${noted.left}px` } as React.CSSProperties
      }
    >
      <div className="from">
        <cite>{passage.title}</cite>
        {isRecord(passage)
          ? (passage.reference ?? passage.byline) &&
            `, ${passage.reference ?? passage.byline}`
          : `${passage.reference ? `, ${passage.reference}` : ""}, ${partOf(passage)}`}
      </div>
      {passage.textKeptBack ? (
        <p className="kept-back">{keptBack(passage)}</p>
      ) : isRecord(passage) ? (
        <RecordBody text={passage.text} />
      ) : passage.paraphrased ? (
        <>
          <small>{PARAPHRASED}</small>
          <p className="paraphrase">
            {excerpt.cutBefore && "… "}
            {excerpt.text}
            {excerpt.cutAfter && " …"}
          </p>
        </>
      ) : (
        <q>
          {excerpt.cutBefore && "… "}
          {excerpt.text}
          {excerpt.cutAfter && " …"}
        </q>
      )}
      <div className="next">
        {(excerpt.cutBefore || excerpt.cutAfter) && (
          <button onClick={() => onReadWhole(shownNumber)}>
            Read the whole passage
          </button>
        )}
        {link && (
          <a href={link} target="_blank" rel="noopener noreferrer">
            {openLabel(sourceIdOf(passage), link)}
          </a>
        )}
      </div>
      {onVisibility && (
        <div className="note-visibility">
          {ownLibrary ? (
            <small>
              From your own library: a public link shows its title, not its
              text.
            </small>
          ) : isFromPdf(passage) ? (
            <small>
              From a PDF: a public link shows neither its title nor its words.
            </small>
          ) : (
            <>
              <small>
                {personal
                  ? "Personal: a public link shows its title, not its text."
                  : "A public link shows its text."}
              </small>
              <button
                disabled={marking}
                onClick={() => {
                  setMarking(true);
                  setProblem(null);
                  void onVisibility(personal ? "public" : "personal").then(
                    (said) => {
                      setMarking(false);
                      setProblem(said);
                    },
                  );
                }}
              >
                {personal ? "Make public" : "Make personal"}
              </button>
            </>
          )}
          {problem && <p role="alert">{problem}</p>}
        </div>
      )}
      <button className="close" onClick={onClose} aria-label="Close the note">
        <CloseIcon />
      </button>
    </aside>
  );
}

/** Every article and reference a Concept cites, with its address or citation key, and the Passages taken from it. */
export function SourceList({
  articles,
  onShowInText,
}: {
  articles: CitedArticle[];
  /** Goes back to the first sentence that cites a Passage. */
  onShowInText: (number: number) => void;
}) {
  const { journeyId } = useContext(StoneActionsContext);
  const licence = articles.find((a) => a.source === "Wikipedia")?.passages[0]
    .passage.licence;
  const fromZotero = articles.some((a) => a.source === "Zotero");
  const from = (id: string, linked?: boolean) =>
    articles.some((a) =>
      a.passages.some(
        ({ passage }) =>
          sourceIdOf(passage) === id &&
          (linked === undefined || !!safeLink(passage.articleUrl) === linked),
      ),
    );
  return (
    <section className="sources" aria-label="Sources">
      <ul>
        {articles.map((article) => (
          <li key={article.key}>
            {article.source === "Zotero" ? (
              <span className="reference">
                <cite>{article.title}</cite>
                <span>
                  {[article.reference, "your Zotero library"]
                    .filter(Boolean)
                    .join(", ")}
                  {article.citationKey && (
                    <>
                      {" · "}
                      <code>{article.citationKey}</code>
                    </>
                  )}
                </span>
              </span>
            ) : article.passages.some(({ passage }) => isRecord(passage)) ? (
              // A Record's link opens it in its own app, under each Passage: never the address itself as its label.
              <span className="reference">
                <cite>{article.title}</cite>
                <span>
                  {[
                    article.passages[0].passage.byline,
                    wordsFor(sourceIdOf(article.passages[0].passage)).name,
                  ]
                    .filter(Boolean)
                    .join(", ")}
                </span>
              </span>
            ) : article.url ? (
              <a href={article.url} target="_blank" rel="noopener noreferrer">
                <cite>{article.title}</cite>
                <span>
                  {bylineBeside(article.reference, article.url)}
                  {readableUrl(article.url)}
                </span>
              </a>
            ) : (
              <span className="reference">
                <cite>{article.title}</cite>
                {article.reference && <span>{article.reference}</span>}
              </span>
            )}
            {article.passages.map(({ numbers, passage }) => (
              // Not by its number, which may go down as an earlier citation goes: one being read stays open.
              <details
                key={passage.text || numbers[0]}
                data-passages={numbers.join(" ")}
              >
                <summary>
                  {numbers.map((n) => (
                    <b key={n}>{n}</b>
                  ))}
                  {partOf(passage)}{" "}
                  <span>
                    {passage.textKeptBack
                      ? keptBack(passage)
                      : isRecord(passage)
                        ? passage.text.replaceAll("\n", " · ")
                        : passage.text}
                  </span>
                </summary>
                {passage.textKeptBack ? (
                  <p className="kept-back">{keptBack(passage)}</p>
                ) : isRecord(passage) ? (
                  <RecordBody text={passage.text} />
                ) : (
                  <blockquote>
                    {passage.paraphrased && <small>{PARAPHRASED}</small>}
                    {passage.text.split(/\n{2,}/).map((paragraph, i) => (
                      <p key={i}>{paragraph}</p>
                    ))}
                  </blockquote>
                )}
                <div className="next">
                  <button onClick={() => onShowInText(numbers[0])}>
                    Show in the text
                  </button>
                  {safeLink(passage.revisionUrl) && (
                    <a
                      href={safeLink(passage.revisionUrl)!}
                      target="_blank"
                      rel="noopener noreferrer"
                    >
                      Open the article as it was read
                    </a>
                  )}
                  {isFromPdf(passage) && linkOf(passage, journeyId) && (
                    <a
                      href={linkOf(passage, journeyId)!}
                      target="_blank"
                      rel="noopener noreferrer"
                    >
                      {openLabel("documents")}
                    </a>
                  )}
                  {isRecord(passage) && safeLink(passage.articleUrl) && (
                    <a
                      href={safeLink(passage.articleUrl)!}
                      target="_blank"
                      rel="noopener noreferrer"
                    >
                      {openLabel(sourceIdOf(passage), passage.articleUrl)}
                    </a>
                  )}
                </div>
              </details>
            ))}
          </li>
        ))}
      </ul>
      <small>
        {licence && `Text from Wikipedia, ${licence}. `}
        {fromZotero && "Quoted from your Zotero library for your own reading. "}
        {from("kentico-docs") &&
          "Text from Kentico's documentation for Xperience by Kentico. "}
        {from("git", true) &&
          "Code and documentation from public GitHub repositories. "}
        {/* A folder on the server's disk has no page on the web, and its text is the reader's own. */}
        {from("git", false) &&
          "Quoted from folders on this computer for your own reading. "}
        {from("websites") && "Quoted from websites this server trusts. "}
        {from("mcp") && "Quoted from MCP servers this server trusts. "}
        {from("plex") && "Quoted from your Plex library for your own reading. "}
        {from("documents") && "Quoted from PDFs kept with this journey. "}
        {from("films-tv") &&
          "Data from Wikidata (CC0) and TVmaze (CC BY-SA 4.0). "}
        The card puts it in other words.
      </small>
    </section>
  );
}

/** Who or where an item is by, before its address, unless the address says so already, as a website's does. */
const bylineBeside = (byline: string | null, url: string) =>
  byline && !readableUrl(url).toLowerCase().includes(byline.toLowerCase())
    ? `${byline} · `
    : "";

/** Opens a Passage in the list of Sources, and goes there. */
export function showInSources(body: HTMLElement, number: number) {
  const entry = body.querySelector<HTMLDetailsElement>(
    `[data-passages~="${number}"]`,
  );
  if (!entry) return;
  entry.open = true;
  goTo(body, entry);
  entry.querySelector("summary")!.focus({ preventScroll: true });
}

/** Goes back from the list of Sources to the first sentence that cites a Passage. */
export function showInText(body: HTMLElement, number: number) {
  const citation = body.querySelector<HTMLElement>(
    `[data-citation="${number}"]`,
  );
  if (!citation) return;
  goTo(body, citation, body.clientHeight / 3);
  citation.focus({ preventScroll: true });
}

const behavior = () => (prefersReducedMotion() ? "auto" : "smooth");

// Only the text scrolls: scrollIntoView would move the map as well.
const goTo = (body: HTMLElement, to: HTMLElement, gap = 24) =>
  body.scrollBy({ top: within(body, to).top - gap, behavior: behavior() });

/** Where something is in the visible part of the text, in the card's own pixels whatever the map's zoom. */
function within(body: HTMLElement, what: HTMLElement) {
  const frame = body.getBoundingClientRect();
  const box = what.getBoundingClientRect();
  const zoom = frame.height / body.offsetHeight;
  return {
    top: (box.top - frame.top) / zoom,
    bottom: (box.bottom - frame.top) / zoom,
  };
}

/** Notes which citation was pressed, and the sentence it ends. */
export function noteAt(button: HTMLElement, number: number): Noted {
  const section = button.closest<HTMLElement>("section")!;
  const zoom = section.getBoundingClientRect().width / section.offsetWidth;
  const origin = section.getBoundingClientRect();
  const box = button.getBoundingClientRect();
  return {
    number,
    button,
    citing: citingSentence(button),
    top: (box.bottom - origin.top) / zoom + 14,
    left: (box.left + box.width / 2 - origin.left) / zoom,
  };
}

/**
 * The button that cites the same Passage for the same sentence, once the text was drawn again: the page may use another
 * for it, or its own for another number. Undefined when that citation has gone.
 */
export function sameCitation(
  section: HTMLElement,
  shown: number,
  was: { citing: string; button: HTMLElement },
) {
  // A citation that went from within the sentence left its space.
  const words = (text: string) => text.replace(/\s+/g, "");
  const same = [
    ...section.querySelectorAll<HTMLElement>(`[data-citation="${shown}"]`),
  ].filter((b) => words(citingSentence(b)) === words(was.citing));
  return same.find((b) => b === was.button) ?? same[0];
}

export function citingSentence(button: HTMLElement) {
  const before = document.createRange();
  before.setStart(
    button.closest("p, li, td, th, h3") ?? button.parentElement!,
    0,
  );
  before.setEndBefore(button.closest("sup")!);
  const copy = before.cloneContents();
  copy.querySelectorAll(".cite").forEach((c) => c.replaceWith(" "));
  return lastSentence(copy.textContent ?? "");
}
