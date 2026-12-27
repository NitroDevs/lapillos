// Where the end-to-end tests' servers listen. LAPILLOS_E2E_PORTS moves all of them up by that many, so that parts of the
// tests can run side by side on one computer: see parts.mjs.
const up = Number(process.env.LAPILLOS_E2E_PORTS ?? 0);
const at = (port: number) => `http://localhost:${port + up}`;

/** The server, which also serves the web app as built, where there is one. */
export const serverUrl = at(5180);
/** The second server, which signs people in with links. */
export const linksUrl = at(5181);
/** Vite's dev server, which the tests open unless they say otherwise. */
export const webUrl = at(5183);
