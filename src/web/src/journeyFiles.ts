import { useCallback, useEffect, useMemo, useState } from "react";
import { journeyAssets, type JourneyAsset } from "./ai";

const NONE: JourneyAsset[] = [];

/** A journey's PDFs, to ask from, and the Assets whose files are gone from the server, which an export can't hold. */
export function useJourneyFiles(journeyId: string, isPublic: boolean) {
  const [assets, setAssets] = useState(NONE);
  const [failed, setFailed] = useState(false);
  /** Looks again, as when an Asset may have been added. Never through a public link, which has neither use for them. */
  const look = useCallback(() => {
    if (isPublic) return;
    journeyAssets(journeyId)
      .list(AbortSignal.timeout(10_000))
      .then((found) => {
        setAssets(found);
        setFailed(false);
      })
      .catch((e: unknown) => {
        console.warn(e);
        setFailed(true);
      });
  }, [journeyId, isPublic]);
  useEffect(look, [look]);
  return useMemo(
    () => ({
      pdfs: assets.filter((a) => a.kind === "Document"),
      /** Null when it couldn't be found out. */
      missing: failed ? null : assets.filter((a) => a.fileMissing),
      look,
    }),
    [assets, failed, look],
  );
}
