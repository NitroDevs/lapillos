import '@fontsource-variable/literata/opsz.css';
import '@fontsource-variable/literata/opsz-italic.css';
import '@fontsource-variable/schibsted-grotesk/wght.css';
import '@xyflow/react/dist/base.css';
import './styles.css';
import { createRoot } from 'react-dom/client';
import { App } from './App';
import { DatabaseGate } from './DatabaseHeld';
import { SignInGate } from './SignIn';

createRoot(document.getElementById('root')!).render(
  <DatabaseGate>
    <SignInGate>
      <App />
    </SignInGate>
  </DatabaseGate>,
);
