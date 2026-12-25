const RELEASES = "https://github.com/NitroDevs/lapillos/releases";

/** What the Menu says of the release the app was built from, and where its notes are. */
export function releaseLink(described: string) {
  const [, tag, since] =
    /^(v\d{4}\.\d{1,2}\.\d{1,2}(?:\.\d+)?)(?:-(\d+)-g[0-9a-f]+)?$/.exec(
      described,
    ) ?? [];
  if (!tag) return { label: "Releases", href: RELEASES };
  return {
    label: `${tag}: what’s new`,
    href: `${RELEASES}/tag/${tag}`,
    // Built from a working copy, it has changes that no release names yet.
    note: since
      ? `With ${since} ${since === "1" ? "change" : "changes"} made since`
      : undefined,
  };
}
