import { useCallback, useEffect, useMemo, useState } from "react";
import { journeyAssets, type JourneyAsset } from "./ai";

const NONE: JourneyAsset[] = [];

/** A journey's Assets, and those whose files are gone from the server, which an export can't hold. */
export function useJourneyFiles(journeyId: string, publicToken?: string) {
  const [assets, setAssets] = useState(NONE);
  const [failed, setFailed] = useState(false);
  /** Looks again, as when an Asset may have been added. */
  const look = useCallback(() => {
    journeyAssets(journeyId, publicToken)
      .list(AbortSignal.timeout(10_000))
      .then((found) => {
        setAssets(found);
        setFailed(false);
      })
      .catch((e: unknown) => {
        console.warn(e);
        setFailed(true);
      });
  }, [journeyId, publicToken]);
  useEffect(look, [look]);
  return useMemo(
    () => ({
      assets,
      /** Null when it couldn't be found out. */
      missing: failed ? null : assets.filter((a) => a.fileMissing),
      look,
    }),
    [assets, failed, look],
  );
}
