import { useCallback, useEffect, useMemo, useState } from "react";
import { journeyAssets, type JourneyAsset } from "./ai";

const NONE: JourneyAsset[] = [];

/** A journey's PDFs, to ask from, and the Assets whose files are gone from the server, which an export can't hold. */
export function useJourneyFiles(journeyId: string, isPublic: boolean) {
  const [assets, setAssets] = useState(NONE);
  /** Looks again, as when an Asset may have been added. Never through a public link, which has neither use for them. */
  const look = useCallback(() => {
    if (isPublic) return;
    journeyAssets(journeyId)
      .list(AbortSignal.timeout(10_000))
      .then(setAssets)
      .catch(console.warn);
  }, [journeyId, isPublic]);
  useEffect(look, [look]);
  return useMemo(
    () => ({
      pdfs: assets.filter((a) => a.kind === "Document"),
      missing: assets.filter((a) => a.fileMissing),
      look,
    }),
    [assets, look],
  );
}
