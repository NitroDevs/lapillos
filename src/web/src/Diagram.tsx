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
import { diagramPreview } from "./ai";
import { completedMermaid } from "./mermaidFence";

export const CompletedSection = createContext("");

export function SectionCode({
  node,
  children,
  ...props
}: ComponentProps<"pre"> & ExtraProps) {
  const markdown = useContext(CompletedSection);
  const text = node && markdown ? completedMermaid(markdown, node) : null;
  const source = <pre {...props}>{children}</pre>;
  if (text === null) return source;
  return (
    <Diagram key={text} text={text}>
      {source}
    </Diagram>
  );
}

function Diagram({
  text,
  children,
}: {
  text: string;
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
      <details>
        <summary>Diagram source</summary>
        <div id={sourceId}>{children}</div>
      </details>
      <dialog
        ref={dialog}
        aria-label={label}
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
