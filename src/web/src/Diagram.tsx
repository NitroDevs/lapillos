import { CloseButton } from "./CloseButton";
import {
  createContext,
  useContext,
  useEffect,
  useRef,
  useState,
  type ComponentProps,
} from "react";
import type { ExtraProps } from "react-markdown";
import { diagramPreview } from "./ai";

export const CompletedSection = createContext("");

export function SectionCode({
  node,
  children,
  ...props
}: ComponentProps<"pre"> & ExtraProps) {
  const text = useContext(CompletedSection);
  const block = text.slice(
    node?.position?.start.offset,
    node?.position?.end.offset,
  );
  const match =
    /^(`{3,}|~{3,})mermaid[ \t]*\r?\n([\s\S]*?)\r?\n *\1[ \t]*$/.exec(block);
  const source = <pre {...props}>{children}</pre>;
  if (!match) return source;
  return (
    <Diagram key={block} text={match[2]}>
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
  const label = text.startsWith("timeline")
    ? "Timeline"
    : text.startsWith("sequenceDiagram")
      ? "Sequence diagram"
      : "Flowchart";
  return (
    <figure className="inline-diagram nodrag nopan nowheel">
      <button
        type="button"
        aria-label="Expand diagram"
        onClick={() => dialog.current?.showModal()}
      >
        <img src={image} alt={label} />
        <span>
          <strong>{label}</strong> Expand ↗
        </span>
      </button>
      <details>
        <summary>Diagram source</summary>
        {children}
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
          <img src={image} alt={label} />
        </div>
      </dialog>
    </figure>
  );
}
