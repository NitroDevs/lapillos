import "@fontsource-variable/literata/opsz.css";
import "@fontsource-variable/literata/opsz-italic.css";
import "@fontsource-variable/schibsted-grotesk/wght.css";
import "@xyflow/react/dist/base.css";
import "./styles.css";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import { DatabaseGate } from "./DatabaseHeld";
import { PublicPage, publicTokenIn } from "./PublicPage";
import { SignInGate } from "./SignIn";
import { Tooltips } from "./Tooltips";

// A public link is open to anyone: it asks nothing about sign-in or the database, whose routes need a sign-in.
const publicToken = publicTokenIn(location);

createRoot(document.getElementById("root")!).render(
  <>
    {publicToken ? (
      <PublicPage token={publicToken} />
    ) : (
      <DatabaseGate>
        <SignInGate>
          <App />
        </SignInGate>
      </DatabaseGate>
    )}
    <Tooltips />
  </>,
);
