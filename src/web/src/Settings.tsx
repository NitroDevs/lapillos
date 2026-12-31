import { useEffect, useState } from "react";
import {
  fetchSettings,
  saveSettings,
  type FeatureAvailability,
  type RuntimeSettings,
} from "./ai";
import { PageHead } from "./PageHead";

const choices = [
  ["disabled", "Disabled", "Nobody can start a paid check."],
  [
    "adminsOnly",
    "Admins only",
    "Try checks on Bridges you and other admins build.",
  ],
  ["everyone", "Everyone", "Include readers who can edit a journey."],
] as const;

export function Settings() {
  const [current, setCurrent] = useState<RuntimeSettings | null>(null);
  const [choice, setChoice] = useState<FeatureAvailability>("disabled");
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState("");
  const [saved, setSaved] = useState(false);
  useEffect(() => {
    let active = true;
    void fetchSettings().then(
      (value) => {
        if (active) {
          setCurrent(value);
          setChoice(value.bridgeChecks);
        }
      },
      () => {
        if (active)
          setError("Couldn’t load settings. Reload the page to try again.");
      },
    );
    return () => {
      active = false;
    };
  }, []);
  async function save() {
    setSaving(true);
    setError("");
    try {
      const value = await saveSettings(choice);
      setCurrent(value);
      setChoice(value.bridgeChecks);
      setSaved(true);
    } catch {
      setError("Couldn’t save settings. Try again.");
    } finally {
      setSaving(false);
    }
  }
  return (
    <>
      <PageHead title="Settings">
        Changes apply to new requests across this Lapillos as soon as you save.
      </PageHead>
      {error && (
        <p role="alert" className="notice problem">
          {error}
        </p>
      )}
      {!current && !error && <p role="status">Loading settings…</p>}
      {current && (
        <section className="sheet" aria-labelledby="settings-bridges">
          <h2 id="settings-bridges">Bridges</h2>
          <fieldset className="bridge-checks" disabled={saving}>
            <legend>Check Hops against Sources</legend>
            <p>
              Look for a supporting quote for each Hop using the journey’s
              Sources. If a check finds no support, the AI can try once to
              repair those Hops and check them again. This can increase AI costs
              and take longer. Wikipedia article links are checked separately at
              no AI cost.
            </p>
            {choices.map(([id, label, hint]) => (
              <label key={id}>
                <input
                  type="radio"
                  name="bridgeChecks"
                  value={id}
                  checked={choice === id}
                  onChange={() => {
                    setChoice(id);
                    setSaved(false);
                    setError("");
                  }}
                />
                <span>
                  <strong>{label}</strong>
                  <small>{hint}</small>
                </span>
              </label>
            ))}
          </fieldset>
          <button
            className="button primary"
            disabled={saving || choice === current.bridgeChecks}
            onClick={() => void save()}
          >
            {saving ? "Saving…" : "Save changes"}
          </button>
          <p role="status">
            {saved && "Settings saved. "}
            {current.changedAt && (
              <>
                Last changed {current.changedBy && <>by {current.changedBy} </>}
                on {new Date(current.changedAt).toLocaleString()}.
              </>
            )}
          </p>
        </section>
      )}
    </>
  );
}
