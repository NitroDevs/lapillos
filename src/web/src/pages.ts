import type { PageName } from "./address";
import { useIsAdmin, useSignedIn } from "./SignIn";

export interface PageGroup {
  heading: string;
  pages: { page: PageName; label: string }[];
}

/** The app’s pages this Person may open, as the Menu and the list beside each page show them. */
export function usePages(): PageGroup[] {
  const signedIn = useSignedIn();
  const isAdmin = useIsAdmin();
  const groups: PageGroup[] = [
    {
      heading: "Yours",
      pages: [
        ...(signedIn
          ? ([
              { page: "you", label: "You" },
              { page: "overview", label: "Overview" },
            ] as const)
          : []),
        { page: "costs", label: "Costs" },
      ],
    },
    {
      heading: "This Lapillos",
      pages: isAdmin
        ? [
            // With no sign-in, everyone is the owner: there is nobody to invite.
            ...(signedIn && signedIn.status.mode !== "none"
              ? ([{ page: "people", label: "People" }] as const)
              : []),
            { page: "settings", label: "Settings" },
            { page: "models", label: "AI models" },
            ...(signedIn
              ? ([{ page: "backup", label: "Database backup" }] as const)
              : []),
          ]
        : [],
    },
  ];
  return groups.filter((g) => g.pages.length > 0);
}
