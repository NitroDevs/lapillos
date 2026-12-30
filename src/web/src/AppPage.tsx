import { cameFrom, type PageName } from "./address";
import { CostsPage } from "./Costs";
import { DatabaseBackup } from "./DatabaseBackup";
import { ModelsPage } from "./Models";
import { PageFrame } from "./PageFrame";
import { PageHead } from "./PageHead";
import { usePages } from "./pages";
import { Settings } from "./Settings";
import { People } from "./People";
import { PersonOverview } from "./PersonOverview";
import { useSignedIn, You } from "./SignIn";

const PAGE: Record<PageName, { title: string; content: React.ReactNode }> = {
  you: { title: "You", content: <You /> },
  overview: { title: "Overview", content: <PersonOverview /> },
  costs: { title: "Costs", content: <CostsPage /> },
  people: { title: "People", content: <People /> },
  settings: { title: "Settings", content: <Settings /> },
  models: { title: "AI models", content: <ModelsPage /> },
  backup: { title: "Database backup", content: <DatabaseBackup /> },
};

/** What isn’t about one journey: the reader’s own settings, and for an admin, this Lapillos. Each has an address. */
export function AppPage({
  page,
  onHome,
}: {
  page: PageName;
  onHome: () => void;
}) {
  const groups = usePages();
  const noSignIn = useSignedIn()?.status.mode === "none";
  const { title, content } = PAGE[page];
  const mayOpen = groups.some((g) => g.pages.some((p) => p.page === page));
  const came = cameFrom();
  return (
    <PageFrame
      title={title}
      page={page}
      className={`${page}-page`}
      onHome={onHome}
    >
      {came && (
        <button
          className="button plain small page-back"
          onClick={() => history.go(-came.steps)}
        >
          <svg className="icon" viewBox="0 0 16 16" aria-hidden="true">
            <path d="M9.5 3.5L5 8l4.5 4.5" />
          </svg>
          Back to {came.from}
        </button>
      )}
      {mayOpen ? (
        content
      ) : (
        <PageHead title={title}>
          {page === "people" && noSignIn
            ? "This Lapillos has no sign-in, so there is nobody to invite."
            : "Only an admin can open this."}
        </PageHead>
      )}
    </PageFrame>
  );
}
