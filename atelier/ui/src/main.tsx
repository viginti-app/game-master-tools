import '../../../design-system/index.css';
import './style.css';
import { StrictMode, useEffect } from 'react';
import { createRoot } from 'react-dom/client';
import { Redirect, Route, Switch } from 'wouter';
import { BooksPage } from './BooksPage';
import { CampaignPage } from './CampaignPage';
import { HomePage } from './HomePage';
import { flushAll, hasUnsavedWork, refreshAll } from './stores';
import { SettingsPage } from './SettingsPage';
import { TeamPage } from './TeamPage';
import { TeamsPage } from './TeamsPage';
import { isUploading } from './uploads';

function App() {
  useEffect(() => {
    refreshAll();
    const beforeLeaving = (event: BeforeUnloadEvent) => {
      void flushAll();
      if (hasUnsavedWork() || isUploading()) event.preventDefault();
    };
    window.addEventListener('focus', refreshAll);
    window.addEventListener('beforeunload', beforeLeaving);
    return () => {
      window.removeEventListener('focus', refreshAll);
      window.removeEventListener('beforeunload', beforeLeaving);
    };
  }, []);

  return (
    <Switch>
      <Route path="/">
        <HomePage />
      </Route>
      <Route path="/teams">
        <TeamsPage />
      </Route>
      <Route path="/books">
        <BooksPage />
      </Route>
      <Route path="/settings">
        <SettingsPage />
      </Route>
      <Route path="/teams/:id">{({ id }) => <TeamPage key={id} id={id} />}</Route>
      <Route path="/campaigns/:id/:section">
        {({ id, section }) => <CampaignPage key={id} id={id} section={section} />}
      </Route>
      <Route path="/campaigns/:id">{({ id }) => <Redirect to={`/campaigns/${id}/lore`} replace />}</Route>
      <Route>
        <Redirect to="/" replace />
      </Route>
    </Switch>
  );
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
