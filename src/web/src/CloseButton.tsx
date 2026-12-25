export function CloseButton({
  onClose,
  label = "Close dialog",
  autoFocus,
}: {
  onClose: () => void;
  label?: string;
  autoFocus?: boolean;
}) {
  return (
    <button
      type="button"
      className="close"
      onClick={onClose}
      aria-label={label}
      data-tip={label}
      data-key="Esc"
      autoFocus={autoFocus}
    >
      <svg viewBox="0 0 16 16" aria-hidden="true">
        <path d="M3.5 3.5l9 9m0-9l-9 9" />
      </svg>
    </button>
  );
}
