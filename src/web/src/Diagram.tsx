import { CloseButton } from "./CloseButton";
import {
  createContext,
  useContext,
  useEffect,
  useId,
  useRef,
  useState,
  type ComponentProps,
} from "react";
import type { ExtraProps } from "react-markdown";
import { StoneActionsContext } from "./actions";
import { ConceptError, diagramPreview } from "./ai";
import { completedMermaid } from "./mermaidFence";

export const CompletedSection = createContext<{
  markdown: string;
  conceptId: string;
  sectionId?: number;
} | null>(null);

export function SectionCode(props: ComponentProps<"pre"> & ExtraProps) {
  const section = useContext(CompletedSection);
  return (
    <Code
      {...props}
      markdown={section?.markdown}
      within={section?.sectionId}
      renderControls={(at, text) => <SaveDiagram at={at} text={text} />}
    />
  );
}

/** A whole reply in the reader's own Chat, whose Diagrams are drawn and can be kept with the Concept it is about. */
export const CompletedReply = createContext<{
  markdown: string;
  entry: string;
  conceptName: string;
  /** Keeps the Diagram, and gives its Asset's id. Null for a reader who can't change the journey. */
  save: ((at: number, text: string) => Promise<string>) | null;
  show: (assetId: string) => void;
} | null>(null);

export function ReplyCode(props: ComponentProps<"pre"> & ExtraProps) {
  const reply = useContext(CompletedReply);
  return (
    <Code
      {...props}
      markdown={reply?.markdown}
      within={reply?.entry}
      renderControls={(at, text) => <KeepDiagram at={at} text={text} />}
    />
  );
}

/** A code block, drawn when it is a completed Mermaid fence. */
function Code({
  node,
  children,
  markdown,
  within,
  renderControls,
  ...props
}: ComponentProps<"pre"> &
  ExtraProps & {
    markdown?: string;
    /** What the text belongs to, so that the same Diagram elsewhere is another. */
    within?: string | number;
    renderControls: (at: number, text: string) => React.ReactNode;
  }) {
  const text = node && markdown ? completedMermaid(markdown, node) : null;
  const source = <pre {...props}>{children}</pre>;
  if (text === null) return source;
  const at = node?.position?.start.offset;
  return (
    <Diagram
      key={`${within}:${at}:${text}`}
      text={text}
      controls={at !== undefined && renderControls(at, text)}
    >
      {source}
    </Diagram>
  );
}

export function Diagram({
  text,
  controls,
  children,
}: {
  text: string;
  /** What can be done with it, shown beside its source. */
  controls?: React.ReactNode;
  children: React.ReactNode;
}) {
  const [image, setImage] = useState("");
  const dialog = useRef<HTMLDialogElement>(null);
  const sourceId = useId();
  useEffect(() => {
    const controller = new AbortController();
    let url = "";
    void diagramPreview(text, controller.signal)
      .then((svg) => {
        if (!svg || controller.signal.aborted) return;
        url = URL.createObjectURL(new Blob([svg], { type: "image/svg+xml" }));
        setImage(url);
      })
      .catch(() => {
        /* The original Markdown stays readable when offline. */
      });
    return () => {
      controller.abort();
      if (url) URL.revokeObjectURL(url);
    };
  }, [text]);
  if (!image) return children;
  // The server ignores blank lines and indentation, so the first line may not be the type.
  const type = text.trimStart();
  const label = type.startsWith("timeline")
    ? "Timeline"
    : type.startsWith("sequenceDiagram")
      ? "Sequence diagram"
      : "Flowchart";
  // Both views describe the diagram by its source, which holds every label and relationship.
  const picture = <img src={image} alt={label} aria-describedby={sourceId} />;
  return (
    <figure className="inline-diagram nodrag nopan nowheel">
      <button
        type="button"
        aria-label="Expand diagram"
        onClick={() => dialog.current?.showModal()}
      >
        {picture}
        <span>
          <strong>{label}</strong> Expand ↗
        </span>
      </button>
      {/* Highlights count only the text of the Markdown, so the controls' own words are left out of selections. */}
      {controls}
      <details>
        <summary>Diagram source</summary>
        <div id={sourceId}>{children}</div>
      </details>
      <dialog
        ref={dialog}
        aria-label={label}
        onCancel={(event) => event.stopPropagation()}
        onKeyDown={(event) => event.stopPropagation()}
      >
        <header>
          <strong>{label}</strong>
          <CloseButton label="Close" onClose={() => dialog.current?.close()} />
        </header>
        <div tabIndex={0} role="region" aria-label="Scrollable diagram">
          {picture}
        </div>
      </dialog>
    </figure>
  );
}

function SaveDiagram({ at, text }: { at: number; text: string }) {
  const section = useContext(CompletedSection);
  const actions = useContext(StoneActionsContext);
  if (section?.sectionId === undefined) return null;
  const { conceptId, sectionId } = section;
  return (
    <SaveButton
      save={() => actions.saveDiagram(conceptId, { sectionId, at, text })}
    />
  );
}

/** Saves a Chat's Diagram without leaving the Chat, so that the reader can go on with it. */
function KeepDiagram({ at, text }: { at: number; text: string }) {
  const { hasPublicLink } = useContext(StoneActionsContext);
  const reply = useContext(CompletedReply);
  const [saved, setSaved] = useState<string | null>(null);
  if (!reply?.save) return null;
  const { save, show, conceptName } = reply;
  // Saving stays possible, as the Asset may since have been deleted or unlinked. Saving it again finds it if not.
  return (
    <>
      <SaveButton
        save={async () => setSaved(await save(at, text))}
        note={
          hasPublicLink
            ? "This journey is public, so anyone with its link will see what you save."
            : undefined
        }
      />
      {saved && (
        <p className="save-diagram saved" role="status">
          Saved to {conceptName}.{" "}
          <button className="button inline" onClick={() => show(saved)}>
            Open it
          </button>
        </p>
      )}
    </>
  );
}

function SaveButton({
  save: keep,
  note,
}: {
  save: () => Promise<void>;
  note?: string;
}) {
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState("");
  const save = async () => {
    setSaving(true);
    setProblem("");
    try {
      await keep();
    } catch (e) {
      setProblem(
        e instanceof ConceptError
          ? e.message
          : "Couldn’t save this Diagram. Try again.",
      );
    } finally {
      setSaving(false);
    }
  };
  return (
    <div className="save-diagram">
      <button className="button small" disabled={saving} onClick={save}>
        {saving ? "Saving…" : "Save as Asset"}
      </button>
      {note && <small>{note}</small>}
      {problem && <p role="alert">{problem}</p>}
    </div>
  );
}
