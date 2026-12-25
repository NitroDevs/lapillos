/** The top of one of the app’s pages: its title, the one thing most often done there, and a line of what it is for. */
export function PageHead({
  title,
  action,
  children,
}: {
  title: string;
  action?: React.ReactNode;
  children?: React.ReactNode;
}) {
  return (
    <header className="page-head">
      {/* Focused as the page opens, so that a screen reader says where the reader is now. */}
      <h1 tabIndex={-1}>{title}</h1>
      {action}
      {children && <p>{children}</p>}
    </header>
  );
}
