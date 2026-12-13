import {
  ConceptError,
  passkeyOptionsToAdd,
  passkeyOptionsToSignIn,
  savePasskey,
  signInWithPasskeyCredential,
  type PasskeyView,
  type Person,
} from "./ai";

// The browser's side of passkeys: the server starts each ceremony with options in WebAuthn's JSON form, the browser
// asks the person, and its answer goes back as JSON. See "Passkeys" in docs/sign-in-and-sharing.md.

/** The person closed the browser's prompt, or it timed out: nothing went to the server, and nothing needs saying. */
export class PasskeyCancelled extends Error {}

/** Whether this browser can make and use passkeys from the server's JSON options. */
export const browserHasPasskeys = () =>
  typeof PublicKeyCredential !== "undefined" &&
  typeof PublicKeyCredential.parseCreationOptionsFromJSON === "function" &&
  typeof PublicKeyCredential.parseRequestOptionsFromJSON === "function";

const NO_PASSKEYS =
  "This browser can't use passkeys. Try a recent Chrome, Edge, Safari or Firefox.";

/** Asks the browser, turning its refusal when the person backs out into PasskeyCancelled. */
async function ask(
  prompt: () => Promise<Credential | null>,
): Promise<PublicKeyCredential> {
  let credential: Credential | null;
  try {
    credential = await prompt();
  } catch (error) {
    // Closing the prompt, or letting it time out, is NotAllowedError in every browser.
    if (error instanceof DOMException && error.name === "NotAllowedError")
      throw new PasskeyCancelled();
    throw new ConceptError(
      error instanceof DOMException && error.name === "InvalidStateError"
        ? "This device already has a passkey for you here."
        : "The browser couldn't make or use the passkey.",
    );
  }
  if (!(credential instanceof PublicKeyCredential))
    throw new PasskeyCancelled();
  return credential;
}

/** Makes a passkey on this device for whoever is signed in, and saves it. */
export async function addPasskey(): Promise<PasskeyView> {
  if (!browserHasPasskeys()) throw new ConceptError(NO_PASSKEYS);
  const { ceremony, options } = await passkeyOptionsToAdd();
  const credential = await ask(() =>
    navigator.credentials.create({
      publicKey: PublicKeyCredential.parseCreationOptionsFromJSON(
        options as PublicKeyCredentialCreationOptionsJSON,
      ),
    }),
  );
  return savePasskey(ceremony, credential.toJSON());
}

/** Signs in with any passkey of this site's that the browser offers. */
export async function signInWithPasskey(): Promise<Person> {
  if (!browserHasPasskeys()) throw new ConceptError(NO_PASSKEYS);
  const { ceremony, options } = await passkeyOptionsToSignIn();
  const credential = await ask(() =>
    navigator.credentials.get({
      publicKey: PublicKeyCredential.parseRequestOptionsFromJSON(
        options as PublicKeyCredentialRequestOptionsJSON,
      ),
    }),
  );
  return signInWithPasskeyCredential(ceremony, credential.toJSON());
}
