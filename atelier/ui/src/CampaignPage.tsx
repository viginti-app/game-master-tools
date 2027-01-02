import type { ReactNode } from 'react';
import { Link, Redirect, useLocation, useSearchParams } from 'wouter';
import type { Versioned } from './api';
import { AssistantChanges } from './AssistantChanges';
import { AmbianceView } from './AmbianceView';
import { CampaignMediaView } from './CampaignMediaView';
import { CampaignSettings } from './CampaignSettings';
import { useStore, type Entry } from './documentStore';
import { SaveStatusLine, UndoRemoval } from './feedback';
import { GamesView } from './GamesView';
import { GenericStepsView } from './GenericStepsView';
import { LORE_SLUGS, LORE_TYPES, loreTypes } from './labels';
import { LibraryView } from './LibraryView';
import { LoreView } from './LoreView';
import { MapView } from './MapView';
import { SessionRail } from './SessionRail';
import { SessionView } from './SessionView';
import { campaigns, medias as mediaStore } from './stores';
import { TopBar } from './TopBar';
import { assistant } from './assistant';
import { useCampaignContent } from './useCampaignContent';
import { useReading } from './useTeams';
import { t } from './i18n';

export function CampaignPage({ id, section }: { id: string; section: string }) {
  const [, navigate] = useLocation();
  const [search] = useSearchParams();
  const campaignList = useStore(campaigns);
  const seenMedias = useStore(mediaStore);
  const content = useCampaignContent(id);
  const changes = useReading(() => assistant.changes(id), id);
  const { lore, ambiances, maps, mapItems, sessions, scenes, medias } = content;

  const campaign = campaignList.entries.find((entry) => entry.document.id === id);
  if (campaignList.loading === 'ready' && !campaign) return <Redirect to="/" replace />;

  const requested = search.get('type');
  const type = loreTypes.find((key) => LORE_SLUGS[key] === requested) ?? null;
  const root = `/campaigns/${id}`;
  const inLore = section === 'lore';
  const states = [campaignList.loading, ...content.states];

  const rail = (href: string, label: string, on: boolean, count?: number) => (
    <Link key={label} href={href} aria-current={on ? 'page' : undefined}>
      <span>{label}</span>
      {count !== undefined && <span className="quiet">{count}</span>}
    </Link>
  );

  const views: Record<string, () => ReactNode> = {
    overview: () =>
      campaign && <CampaignSettings key={campaign.epoch} campaign={campaign} lore={lore.documents} medias={medias} root={root} />,
    lore: () => <LoreView key={type} root={root} store={lore.store} scenes={scenes.documents} medias={medias} type={type} />,
    media: () => (
      <CampaignMediaView
        root={root}
        campaign={campaign?.document}
        medias={medias}
        ambiances={ambiances.documents}
        scenes={scenes.documents}
        lore={lore.documents}
        maps={maps.documents}
        mapItems={mapItems.documents}
      />
    ),
    ambiances: () => (
      <AmbianceView root={root} store={ambiances.store} medias={medias} scenes={scenes.documents} />
    ),
    maps: () => <MapView campaignId={id} root={root} content={content} />,
    library: () => campaign && <LibraryView key={campaign.document.game} campaign={medias} game={campaign.document.game} />,
    session: () => <SessionView root={root} content={content} />,
    games: () => <GamesView id={id} root={root} content={content} />,
    assistant: () => <AssistantChanges campaignId={id} root={root} content={content} reading={changes} />,
    steps: () => <GenericStepsView root={root} content={content} />,
  };
  if (!(section in views)) return <Redirect to={`${root}/lore`} replace />;

  return (
    <>
      <TopBar place="campaigns">
        <SaveStatusLine
          entries={[campaignList, lore, ambiances, maps, mapItems, sessions, scenes, seenMedias].flatMap(({ entries }) => entries as Entry<Versioned>[])}
        />
      </TopBar>
      <div className="workshop">
        <nav className="rail" aria-label={t`Contenu de la campagne`}>
          <label>
            {t`Campagne`}
            <select value={id} onChange={(event) => navigate(`/campaigns/${event.target.value}/lore`)}>
              {campaignList.entries.map(({ document }) => (
                <option key={document.id} value={document.id}>
                  {document.name}
                </option>
              ))}
            </select>
          </label>
          {rail(`${root}/overview`, t`Présentation`, section === 'overview')}
          {rail(`${root}/games`, t`Parties jouées`, section === 'games')}
          {((changes.value?.length ?? 0) > 0 || section === 'assistant') &&
            rail(`${root}/assistant`, t`Changements de l’IA`, section === 'assistant')}
          <h2>{t`Univers`}</h2>
          {rail(`${root}/lore`, t`Toutes les fiches`, inLore && !type, lore.documents.length)}
          {loreTypes.map((key) =>
            rail(
              `${root}/lore?type=${LORE_SLUGS[key]}`,
              LORE_TYPES[key].many,
              inLore && type === key,
              lore.documents.filter((entry) => entry.type === key).length,
            ),
          )}
          <h2>{t`Médias`}</h2>
          {rail(`${root}/media`, t`Images et sons`, section === 'media', medias.entries.length)}
          {rail(`${root}/ambiances`, t`Ambiances`, section === 'ambiances', ambiances.documents.length)}
          {rail(`${root}/maps`, t`Cartes`, section === 'maps', maps.documents.length)}
          {rail(`${root}/library`, t`Bibliothèque commune`, section === 'library')}
          <SessionRail root={root} content={content} openedId={section === 'session' ? search.get('session') : null} />
          {rail(`${root}/steps`, t`Étapes génériques`, section === 'steps', scenes.documents.filter((scene) => !scene.sessionId).length)}
        </nav>
        {states.includes('failed') && (
          <main className="message" role="alert">
            <p>{t`Le serveur ne répond pas.`}</p>
            <button
              onClick={() => {
                void campaigns.refresh();
                content.refresh();
              }}
            >
              {t`Réessayer`}
            </button>
          </main>
        )}
        {states.every((state) => state === 'ready') && views[section]()}
      </div>
      <div className="toasts">
        <UndoRemoval store={lore.store} />
        <UndoRemoval store={ambiances.store} />
        <UndoRemoval store={maps.store} />
        <UndoRemoval store={mapItems.store} />
        <UndoRemoval store={sessions.store} />
        <UndoRemoval store={scenes.store} />
      </div>
    </>
  );
}
